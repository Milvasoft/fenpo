using System.Collections.Concurrent;
using System.Diagnostics;
using Fenpo.App.ViewModels;
using Fenpo.Core.Channel;
using Fenpo.Core.Settings;
using Fenpo.Core.Transfers;
using Fenpo.Protocol.V1;
using Fenpo.Transport;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Windows.AppNotifications;
using Microsoft.Windows.AppNotifications.Builder;
using TransferFile = Fenpo.Protocol.V1.FileInfo;

namespace Fenpo.App.Services;

/// <summary>
/// Why sending files did not start.
/// </summary>
public enum SendFilesResult
{
    /// <summary>The offer went out.</summary>
    Started,

    /// <summary>Nothing to send (no files, or folders only).</summary>
    NothingToSend,

    /// <summary>Fenpo on the phone is not connected.</summary>
    NotConnected,

    /// <summary>Fenpo on the phone does not take files.</summary>
    Unsupported,

    /// <summary>The phone is connected over Bluetooth only; files need Wi‑Fi.</summary>
    NeedsWifi,

    /// <summary>The phone is away; the files go out when it comes.</summary>
    Queued,
}

/// <summary>
/// Files between the PC and Fenpo on the phone (transfer.proto, protocol/README.md "File transfer"). Offers and
/// answers go on the control connection; the bytes on a data connection the phone opens to the control server port
/// in both directions. Files from the phone are accepted without asking (it is the user's own paired phone) and saved
/// to the incoming folder. A transfer that breaks goes on where it stopped once the phone is back, and files sent while
/// the phone is away wait for it.
/// </summary>
public sealed class FileTransferService(
    PhoneChannel channel,
    ControlServer server,
    WaitingFiles waiting,
    ISettingsStore settings,
    LocalizationService localization,
    ILogger<FileTransferService> logger) : IHostedService, ITransferDataConnections
{
    private static readonly TimeSpan _acceptTimeout = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan _connectWindow = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan _confirmTimeout = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan _progressInterval = TimeSpan.FromSeconds(1);

    // protocol/README.md, Resuming.
    private static readonly TimeSpan _senderGivesUpAfter = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan _receiverKeepsFor = TimeSpan.FromHours(1);
    private static readonly TimeSpan _pausedAtMost = TimeSpan.FromDays(1);
    private static readonly TimeSpan _retryPause = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan _firstRetryPause = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan _movesAtLeastEvery = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan _reportWait = TimeSpan.FromSeconds(3);
    private const int _historyLength = 30;

    private readonly PhoneChannel _channel = channel;
    private readonly ControlServer _server = server;
    private readonly WaitingFiles _waiting = waiting;
    private readonly ISettingsStore _settings = settings;
    private readonly LocalizationService _localization = localization;
    private readonly ILogger<FileTransferService> _logger = logger;
    private readonly ConcurrentDictionary<string, FileTransfer> _active = new();
    private readonly ConcurrentDictionary<string, Expected> _expected = new();

    // From the phone and offered with can_resume: broken ones, and finished ones whose report may not have arrived.
    private readonly ConcurrentDictionary<string, FileTransfer> _kept = new();

    // Asked for by the PC and given up on: offered late, they must not end up in the incoming folder.
    private readonly ConcurrentDictionary<string, byte> _unwanted = new();
    private readonly SemaphoreSlim _sendingWaiting = new(1, 1);
    private readonly Lock _lock = new();
    private int _backedUp;
    private bool _on = settings.Current.IsOn(AppPart.Files);
    private readonly List<FileTransfer> _transfers = [];

    /// <summary>
    /// Raised from any thread when a transfer was added or one changed.
    /// </summary>
    public event EventHandler? Changed;

    /// <summary>
    /// Raised from any thread when files the user sent are on their way: photos thrown off the phone's screen, or files
    /// sent another way, which come without a preview.
    /// </summary>
    public event EventHandler<(FileTransfer Transfer, PhotoThrow Thrown)>? Thrown;

    /// <summary>
    /// Gets the transfers of this session, newest first.
    /// </summary>
    public IReadOnlyList<FileTransfer> Transfers
    {
        get
        {
            lock (_lock)
            {
                return [.. _transfers];
            }
        }
    }

    /// <summary>
    /// Gets a value indicating whether files are on their way in either direction, also those that show nowhere. Takes
    /// no lock.
    /// </summary>
    public bool IsMoving => _active.Any(t => t.Value.State is FileTransferState.Waiting or FileTransferState.InProgress);

    /// <summary>
    /// Gets the folder received files go to.
    /// </summary>
    public string IncomingFolder => _settings.Current.IncomingFolder ?? SettingsViewModel.DefaultIncomingFolder;

    /// <summary>
    /// Gets the folder the phone's photo backup goes to.
    /// </summary>
    public string BackupFolder => _settings.Current.PhotoBackupFolder ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Fenpo");

    /// <summary>
    /// Gets how many photos and videos the phone backed up since Fenpo started.
    /// </summary>
    public int BackedUpCount => Volatile.Read(ref _backedUp);

    /// <inheritdoc/>
    public Task StartAsync(CancellationToken cancellationToken)
    {
        _channel.MessageReceived += (sender, message) => _ = OnMessageAsync(message);
        _channel.HelloReceived += (sender, hello) =>
        {
            _ = SendWaitingAsync(hello.Device.DeviceId);
            _ = TellHoldsAsync(hello.Device.DeviceId);
        };
        _server.SessionResumed += (sender, device) => _ = CutStuckAsync(device.DeviceId);
        _settings.Changed += OnSettingsChanged;
        _server.UseTransfers(this);

        foreach (var entry in _waiting.All)
        {
            ShowWaiting(entry);
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task StopAsync(CancellationToken cancellationToken)
    {
        _settings.Changed -= OnSettingsChanged;

        foreach (var transfer in _active.Values.Concat(_kept.Values).Distinct())
        {
            Abandon(transfer);
        }

        return Task.CompletedTask;
    }

    /// <summary>
    /// Gets or sets how an upload's destination_path (a folder in the shared folders, files.proto) becomes a folder on
    /// the PC; null, or a null answer, declines the upload.
    /// </summary>
    public Func<string, string?>? ResolveDestination { get; set; }

    /// <summary>
    /// Offers one file to a phone under the transfer id it chose (files.proto FileFetch), without listing it.
    /// </summary>
    /// <param name="phone">The phone that asked.</param>
    /// <param name="path">File on the PC.</param>
    /// <param name="transferId">The phone's transfer id.</param>
    /// <returns>False when the offer could not go out.</returns>
    public async Task<bool> OfferRequestedAsync(string phone, string path, string transferId)
    {
        if (!_channel.IsOnWifi(phone) || !File.Exists(path) || _active.ContainsKey(transferId))
        {
            return false;
        }

        var file = Describe(path);
        var transfer = new FileTransfer(transferId, phone, incoming: false, [file], [path]) { Quiet = true };
        Track(transfer);
        var offer = new TransferOffer { TransferId = transferId, TotalBytes = file.Size };
        offer.Files.Add(file);

        if (!await _channel.SendOverWifiToAsync(phone, new Envelope { TransferOffer = offer }))
        {
            Finish(transfer, FileTransferState.Failed);
            return false;
        }

        _ = RunOutgoingAsync(transfer, offer);
        return true;
    }

    /// <summary>
    /// Expects the phone to offer files under <paramref name="transferId"/> (an answer to the PC's own request, such as
    /// photos.proto PhotoFetch): that offer is accepted without asking and saved to <paramref name="folder"/>.
    /// </summary>
    /// <param name="transferId">The PC's transfer id.</param>
    /// <param name="folder">Where the files go.</param>
    /// <param name="listed">Whether the transfer shows in the Files list.</param>
    /// <param name="offerWithin">How long the phone may take until it offers them; the transfer itself has its own limits.</param>
    /// <param name="offered">Called when the phone offered them.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The saved files once every byte arrived; throws when the transfer fails.</returns>
    public async Task<IReadOnlyList<string>> ExpectAsync(string transferId, string folder, bool listed, TimeSpan offerWithin, Action? offered = null, CancellationToken cancellationToken = default)
    {
        var expected = new Expected(folder, listed);
        _expected[transferId] = expected;

        try
        {
            await Task.WhenAny(expected.Offered.Task, expected.Done.Task).WaitAsync(offerWithin, cancellationToken);
            offered?.Invoke();
            return await expected.Done.Task.WaitAsync(cancellationToken);
        }
        finally
        {
            _expected.TryRemove(transferId, out _);

            if (!expected.Done.Task.IsCompletedSuccessfully)
            {
                _unwanted[transferId] = 0;

                // Given up on while the bytes were moving.
                if (_active.TryGetValue(transferId, out var running))
                {
                    _ = CancelAsync(running);
                }
            }
        }
    }

    /// <summary>
    /// Raised after every send attempt with its result, whoever started it (the Files page, a drop, File Explorer).
    /// </summary>
    public event EventHandler<SendFilesResult>? SendFinished;

    /// <summary>
    /// Offers files to the phone; the transfer continues in the background.
    /// </summary>
    /// <param name="paths">Files on the PC. Folders are skipped.</param>
    /// <param name="destination">Folder of the phone they go into (files.proto), or empty for the phone's own choice.</param>
    /// <returns>Whether the offer went out, or why not.</returns>
    public async Task<SendFilesResult> SendAsync(IReadOnlyList<string> paths, string destination = "")
    {
        var phone = _channel.ShownId;
        var result = await OfferAsync(phone, paths, destination);

        // Picked for a phone that is only away for now: it gets them when it comes. Not for a folder of the phone, which
        // the user has to see to choose.
        if (destination.Length == 0 && result is SendFilesResult.NotConnected or SendFilesResult.NeedsWifi && _channel.KnowsPhone && paths.Where(File.Exists).ToList() is { Count: > 0 } existing)
        {
            ShowWaiting(_waiting.Add(existing, DateTimeOffset.Now, phone));
            result = SendFilesResult.Queued;
        }

        SendFinished?.Invoke(this, result);
        return result;
    }

    /// <summary>
    /// Sends files into a folder of a phone without showing them in the list, and waits for the end.
    /// </summary>
    /// <param name="phone">The phone.</param>
    /// <param name="paths">Files on the PC.</param>
    /// <param name="destination">Folder of the phone.</param>
    /// <param name="cancellationToken">Cancels the transfer.</param>
    /// <returns>True when all of them arrived.</returns>
    public async Task<bool> SendQuietlyAsync(string phone, IReadOnlyList<string> paths, string destination, CancellationToken cancellationToken)
    {
        FileTransfer? transfer = null;

        if (await OfferAsync(phone, paths, destination, quiet => transfer = quiet) != SendFilesResult.Started || transfer is null)
        {
            return false;
        }

        var ended = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        void Look(object? sender, EventArgs e)
        {
            if (transfer.IsFinished)
            {
                ended.TrySetResult();
            }
        }

        transfer.Changed += Look;
        Look(null, EventArgs.Empty);

        try
        {
            await ended.Task.WaitAsync(cancellationToken);
            return transfer.State == FileTransferState.Completed;
        }
        catch (OperationCanceledException)
        {
            await CancelAsync(transfer);
            throw;
        }
        finally
        {
            transfer.Changed -= Look;
        }
    }

    // With quiet the transfer is not in the list; the caller gets it instead.
    private async Task<SendFilesResult> OfferAsync(string? phone, IReadOnlyList<string> paths, string destination = "", Action<FileTransfer>? quiet = null)
    {
        if (phone is null || !_channel.IsPresent(phone))
        {
            return SendFilesResult.NotConnected;
        }

        if (!_channel.Supports(phone, Capability.FileTransfer))
        {
            return SendFilesResult.Unsupported;
        }

        if (!await _channel.EnsureWifiAsync(phone, "file transfer"))
        {
            return SendFilesResult.NeedsWifi;
        }

        var existing = paths.Where(File.Exists).ToList();

        if (existing.Count == 0)
        {
            return SendFilesResult.NothingToSend;
        }

        var files = existing.Select(Describe).ToList();
        var transfer = new FileTransfer(Guid.NewGuid().ToString(), phone, incoming: false, files, existing) { Destination = destination, CanResume = true, Quiet = quiet is not null };
        quiet?.Invoke(transfer);
        Track(transfer);

        var offer = new TransferOffer { TransferId = transfer.Id, TotalBytes = transfer.TotalBytes, CanResume = true, DestinationPath = destination };
        offer.Files.AddRange(files);

        if (!await _channel.SendOverWifiToAsync(phone, new Envelope { TransferOffer = offer }))
        {
            // Never left the PC; the caller says so or keeps it for later.
            Untrack(transfer);
            return SendFilesResult.NeedsWifi;
        }

        _logger.LogInformation("Offered {Count} files ({Bytes} bytes) to {Phone}", files.Count, transfer.TotalBytes, _channel.NameOf(phone));
        _ = RunOutgoingAsync(transfer, offer);
        return SendFilesResult.Started;
    }

    // Off ends what is running; what waits for the phone stays and goes out once files are on again.
    private void OnSettingsChanged(object? sender, AppSettings current)
    {
        var on = current.IsOn(AppPart.Files);

        if (on == _on)
        {
            return;
        }

        _on = on;

        if (on)
        {
            foreach (var phone in _channel.Offering(Capability.FileTransfer))
            {
                _ = SendWaitingAsync(phone);
            }

            return;
        }

        foreach (var transfer in _active.Values.Where(t => t.State != FileTransferState.Queued))
        {
            if (transfer.Backup)
            {
                // Not cancelled for the phone: it offers the photo again, is declined and keeps it for later.
                Abandon(transfer);
            }
            else
            {
                _ = CancelAsync(transfer);
            }
        }

        // Asked for and not offered yet; for whoever waits it is as if the phone had said no.
        foreach (var expected in _expected.Values)
        {
            expected.Done.TrySetException(new TransferCancelledException());
        }
    }

    private static TransferFile Describe(string path) => new()
    {
        FileId = Guid.NewGuid().ToString(),
        Name = Path.GetFileName(path),
        Size = (ulong)new System.IO.FileInfo(path).Length,
        MimeType = MimeTypes.Of(path),
    };

    private void ShowWaiting(WaitingSend entry) => Track(new FileTransfer(entry.Id, string.Empty, incoming: false, [.. entry.Paths.Select(p => File.Exists(p) ? Describe(p) : new TransferFile { Name = Path.GetFileName(p) })], entry.Paths), FileTransferState.Queued);

    // A phone came: what waited for it goes out, oldest first. What is for a phone that was removed goes to the one shown.
    private async Task SendWaitingAsync(string phone)
    {
        await _sendingWaiting.WaitAsync();

        try
        {
            foreach (var entry in _waiting.All)
            {
                var wanted = entry.Phone is { } id && _channel.Phones.Any(p => p.Id == id) ? id : _channel.ShownId;

                if (wanted != phone || !_settings.Current.IsOn(AppPart.Files) || !_channel.Supports(phone, Capability.FileTransfer) || !await _channel.EnsureWifiAsync(phone, "waiting files") || _waiting.Take(entry.Id) is null)
                {
                    continue;
                }

                var row = _active.GetValueOrDefault(entry.Id);
                var result = await OfferAsync(phone, entry.Paths);
                _logger.LogInformation("Files that waited for the phone: {Result}", result);

                if (result == SendFilesResult.Started)
                {
                    Untrack(row);
                }
                else if (result == SendFilesResult.NothingToSend)
                {
                    // Deleted or moved in the meantime.
                    if (row is not null)
                    {
                        Finish(row, FileTransferState.Failed);
                    }
                }
                else
                {
                    Untrack(row);
                    ShowWaiting(_waiting.Add(entry.Paths, entry.At, phone));
                }
            }
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Sending the waiting files failed");
        }
        finally
        {
            _sendingWaiting.Release();
        }
    }

    /// <summary>
    /// Adds sample transfers to the list, for the screenshot checks (<c>--sample</c>).
    /// </summary>
    public void ShowSamples()
    {
        TransferFile File(string name, ulong size) => new() { Name = name, Size = size };

        var sending = new FileTransfer("sample-1", "sample", incoming: false, [File("Sözleşme_v3.pdf", 3_250_585)], []);
        sending.SetState(FileTransferState.InProgress);
        sending.SetProgress(2_516_582);
        var received = new FileTransfer("sample-2", "sample", incoming: true, [File("IMG_4830.MOV", 192_937_984)], []);
        received.SetState(FileTransferState.Completed);
        var failed = new FileTransfer("sample-3", "sample", incoming: false, [File("Bütçe_Ekim.xlsx", 48_128), File("Notlar.txt", 2_048)], []);
        failed.SetState(FileTransferState.Failed);
        var paused = new FileTransfer("sample-5", "sample", incoming: false, [File("Tatil_videosu.mp4", 892_937_984)], []);
        paused.SetProgress(412_516_582);
        paused.SetState(FileTransferState.Paused);
        var queued = new FileTransfer("sample-6", "sample", incoming: false, [File("Fatura.pdf", 148_128)], []);
        queued.SetState(FileTransferState.Queued);
        var sent = new FileTransfer("sample-4", "sample", incoming: false, [File("Sunum.pptx", 5_872_025)], []);
        sent.SetState(FileTransferState.Completed);

        lock (_lock)
        {
            _transfers.InsertRange(0, [queued, sending, paused, sent, received, failed]);
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Stops a transfer on both sides.
    /// </summary>
    /// <param name="transfer">Transfer.</param>
    /// <returns>A task that completes when the phone was told.</returns>
    public async Task CancelAsync(FileTransfer transfer)
    {
        if (transfer.IsFinished)
        {
            return;
        }

        var queued = transfer.State == FileTransferState.Queued;

        if (transfer.Incoming)
        {
            // The phone may be away and offer it once more when it is back.
            _unwanted[transfer.Id] = 0;
        }

        Abandon(transfer);

        if (queued)
        {
            _waiting.Take(transfer.Id);
            return;
        }

        await _channel.SendOverWifiToAsync(transfer.DeviceId, new Envelope { TransferCancel = new TransferCancel { TransferId = transfer.Id } });
    }

    /// <summary>
    /// Gets a value indicating whether the phone knows what a paused transfer is.
    /// </summary>
    public bool CanPause => _channel.IsConnected && _channel.Supports(Capability.TransferPause);

    /// <summary>
    /// Pauses a transfer or lets it go on; the phone follows.
    /// </summary>
    /// <param name="transfer">Transfer.</param>
    /// <param name="paused">Paused.</param>
    /// <returns>A task.</returns>
    public async Task PauseAsync(FileTransfer transfer, bool paused)
    {
        if (!transfer.CanResume || transfer.IsFinished || transfer.OnHold == paused)
        {
            return;
        }

        // Before the connection closes, so that the phone does not take it for a broken one.
        transfer.HoldUntold = true;
        await TellHoldsAsync(transfer.DeviceId, transfer, paused);
        await HoldAsync(transfer, paused);
    }

    /// <summary>
    /// Sends files that wait for the phone before the others that wait.
    /// </summary>
    /// <param name="transfer">What waits.</param>
    public void SendFirst(FileTransfer transfer)
    {
        if (!_waiting.MoveFirst(transfer.Id))
        {
            return;
        }

        lock (_lock)
        {
            // The list shows the newest on top; what goes out first stands lowest among those that wait.
            var last = _transfers.FindLastIndex(t => t.State == FileTransferState.Queued);
            _transfers.Remove(transfer);
            _transfers.Insert(last, transfer);
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    // The attempt that runs ends; both sides keep what they have.
    private static async Task HoldAsync(FileTransfer transfer, bool paused)
    {
        if (transfer.SetHold(paused) && paused)
        {
            var attempt = transfer.Attempt;
            attempt.Accepted.TrySetCanceled();
            await StopAttemptAsync(attempt);
        }
    }

    // What changed while the phone was away is said once it is back.
    private async Task TellHoldsAsync(string deviceId, FileTransfer? only = null, bool? paused = null)
    {
        foreach (var transfer in only is not null ? [only] : _active.Values.Concat(_kept.Values).Distinct().Where(t => t.HoldUntold && t.DeviceId == deviceId))
        {
            if (await _channel.SendOverWifiToAsync(deviceId, new Envelope { TransferPause = new TransferPause { TransferId = transfer.Id, Paused = paused ?? transfer.OnHold } }))
            {
                transfer.HoldUntold = false;
            }
        }
    }

    /// <summary>
    /// Shows a received file in File Explorer, or the incoming folder.
    /// </summary>
    /// <param name="path">File, or null for the folder.</param>
    public void Reveal(string? path)
    {
        if (path is not null && File.Exists(path))
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true });
            return;
        }

        Directory.CreateDirectory(IncomingFolder);
        Process.Start(new ProcessStartInfo(IncomingFolder) { UseShellExecute = true });
    }

    /// <inheritdoc/>
    public async Task HandleAsync(PairedAppDevice device, string transferId, ulong offset, Stream stream, CancellationToken cancellationToken)
    {
        if (!(_active.TryGetValue(transferId, out var transfer) || _kept.TryGetValue(transferId, out transfer)) || transfer.DeviceId != device.DeviceId)
        {
            _logger.LogInformation("Data connection for unknown transfer {Id} from {Phone} closed", transferId, device.Name);
            return;
        }

        var attempt = transfer.Attempt;
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, transfer.Cancellation.Token, attempt.Cancellation.Token);

        try
        {
            if (!transfer.Incoming)
            {
                // The accept comes on the other connection and may be a moment behind.
                attempt.Offset = (await attempt.Accepted.Task.WaitAsync(_reportWait, linked.Token)).ResumeFrom;
            }
        }
        catch (Exception exception) when (exception is TimeoutException or OperationCanceledException)
        {
            _logger.LogInformation("Data connection for transfer {Id} without an accept closed", transferId);
            return;
        }

        if (offset != attempt.Offset || !attempt.TryTake())
        {
            _logger.LogInformation("Data connection for transfer {Id} at {Offset} closed: expected {Expected}, taken {Taken}", transferId, offset, attempt.Offset, attempt.Taken);
            return;
        }

        transfer.SetState(FileTransferState.InProgress);

        try
        {
            if (transfer.Incoming)
            {
                await ReceiveAsync(transfer, stream, linked.Token);
            }
            else
            {
                await TransferStreams.SendAsync(stream, [.. transfer.SourcePaths.Zip(transfer.Files, (p, f) => (p, f.Size))], transfer.SetProgress, linked.Token, offset);
                _logger.LogInformation("Wrote {Bytes} bytes of transfer {Id}", transfer.TotalBytes - offset, transfer.Id);
            }

            attempt.DataDone.TrySetResult();
        }
        catch (Exception exception)
        {
            _logger.LogWarning("Transfer {Id} broke: {Reason}", transfer.Id, exception.Message);
            attempt.DataDone.TrySetException(exception);
        }
    }

    // What another try can help with. A file that is gone, changed or does not check out stays wrong.
    private static bool IsInterruption(Exception exception) => exception is IOException or ObjectDisposedException or OperationCanceledException;

    private async Task RunOutgoingAsync(FileTransfer transfer, TransferOffer offer)
    {
        var token = transfer.Cancellation.Token;
        var stamps = Stamps(transfer);
        FileTransferState? end = null;

        try
        {
            for (var first = true; end is null; first = false)
            {
                end = await SendOnceAsync(transfer, offer, offered: first, token);

                if (end is not null)
                {
                    break;
                }

                if (!offer.CanResume || !stamps.SequenceEqual(Stamps(transfer)))
                {
                    end = FileTransferState.Failed;
                    break;
                }

                transfer.SetState(FileTransferState.Paused);
                _logger.LogInformation("Transfer {Id} waits for the phone at {Bytes} bytes", transfer.Id, transfer.BytesDone);

                if (!await transfer.WaitForHoldAsync(_pausedAtMost, token))
                {
                    _ = CancelAsync(transfer);
                    end = FileTransferState.Cancelled;
                    break;
                }

                if (!await WaitForPhoneAsync(transfer, token))
                {
                    end = FileTransferState.Failed;
                    break;
                }

                transfer.Attempt = new TransferAttempt();
                transfer.SetState(FileTransferState.Waiting);
            }
        }
        catch (OperationCanceledException)
        {
            end = FileTransferState.Cancelled;
        }
        catch (Exception exception)
        {
            _logger.LogWarning("Sending transfer {Id} failed: {Reason}", transfer.Id, exception.Message);
            end = FileTransferState.Failed;
        }

        Finish(transfer, end.Value);

        if (transfer.State == FileTransferState.Failed)
        {
            // The phone need not keep what it has.
            await _channel.SendOverWifiToAsync(transfer.DeviceId, new Envelope { TransferCancel = new TransferCancel { TransferId = transfer.Id } });
        }
    }

    private static List<(long Size, DateTime Changed)?> Stamps(FileTransfer transfer) => [.. transfer.SourcePaths.Select(p => new System.IO.FileInfo(p) is { Exists: true } file ? (file.Length, file.LastWriteTimeUtc) : ((long, DateTime)?)null)];

    // Null: the connection broke and the transfer can be offered again.
    private async Task<FileTransferState?> SendOnceAsync(FileTransfer transfer, TransferOffer offer, bool offered, CancellationToken cancellationToken)
    {
        var attempt = transfer.Attempt;
        using var watch = new WifiWatch(_channel, transfer.DeviceId);

        try
        {
            if (!offered && !await _channel.SendOverWifiToAsync(transfer.DeviceId, new Envelope { TransferOffer = offer }, cancellationToken))
            {
                return null;
            }

            var accept = await watch.WaitAsync(attempt.Accepted.Task, _acceptTimeout, cancellationToken);

            if (!accept.Accepted)
            {
                return FileTransferState.Declined;
            }

            if (accept.ResumeFrom > transfer.TotalBytes)
            {
                throw new InvalidDataException($"The phone wants to go on at {accept.ResumeFrom} of {transfer.TotalBytes} bytes");
            }

            await WaitForDataAsync(attempt, cancellationToken);

            // The receiver reports when every byte arrived and checked out.
            return Ended(await watch.WaitAsync(attempt.Confirmed.Task, _confirmTimeout, cancellationToken));
        }
        catch (Exception exception) when (IsInterruption(exception) && !cancellationToken.IsCancellationRequested)
        {
            // The phone may have ended the transfer itself; one from before resuming says "failed" and forgets it.
            await Task.WhenAny(attempt.Confirmed.Task, Task.Delay(_reportWait, cancellationToken));
            cancellationToken.ThrowIfCancellationRequested();
            return attempt.Confirmed.Task.IsCompletedSuccessfully ? Ended(await attempt.Confirmed.Task) : null;
        }
    }

    private static FileTransferState Ended(TransferState reported) => reported switch
    {
        TransferState.Completed => FileTransferState.Completed,
        TransferState.Cancelled => FileTransferState.Cancelled,
        _ => FileTransferState.Failed,
    };

    // The phone changed its connection. Bytes on one that broke with the old would wait for minutes: what stands still is
    // cut, so it is offered again and goes on where it was.
    private async Task CutStuckAsync(string deviceId)
    {
        await Task.Delay(_movesAtLeastEvery);

        foreach (var transfer in _active.Values.Where(t => t.DeviceId == deviceId && t.State == FileTransferState.InProgress && t.SinceLastByte >= _movesAtLeastEvery).ToList())
        {
            _logger.LogInformation("Transfer {Id} stood still after the phone changed its connection", transfer.Id);
            await transfer.Attempt.Cancellation.CancelAsync();
        }
    }

    private async Task<bool> WaitForPhoneAsync(FileTransfer transfer, CancellationToken cancellationToken)
    {
        // Right away when the phone is there; one that keeps breaking gets a pause.
        for (var pause = _firstRetryPause; transfer.SinceLastByte < _senderGivesUpAfter; pause = _retryPause)
        {
            await Task.Delay(pause, cancellationToken);

            if (await _channel.EnsureWifiAsync(transfer.DeviceId, "file transfer", cancellationToken))
            {
                return true;
            }
        }

        return false;
    }

    // The phone must open the data connection within 30 seconds of the accept; after that the bytes may take as long
    // as they need. Whoever cancels stops the connection too, so its end is always waited for.
    private static async Task WaitForDataAsync(TransferAttempt attempt, CancellationToken cancellationToken)
    {
        await Task.WhenAny(attempt.DataDone.Task, Task.Delay(_connectWindow, cancellationToken));

        if (!attempt.DataDone.Task.IsCompleted && attempt.TryTake())
        {
            // Ended for everybody: a repeated offer waits for this one.
            if (cancellationToken.IsCancellationRequested)
            {
                attempt.DataDone.TrySetCanceled(cancellationToken);
            }
            else
            {
                attempt.DataDone.TrySetException(new TimeoutException("The phone did not open the data connection"));
            }
        }

        await attempt.DataDone.Task;
    }

    private async Task OnMessageAsync(ChannelMessage message)
    {
        try
        {
            switch (message.Envelope.BodyCase)
            {
                case Envelope.BodyOneofCase.TransferOffer:
                    await OnOfferAsync(message);
                    break;
                case Envelope.BodyOneofCase.TransferAccept when _active.TryGetValue(message.Envelope.TransferAccept.TransferId, out var accepted) && accepted.DeviceId == message.Device.DeviceId:
                    accepted.Attempt.Accepted.TrySetResult(message.Envelope.TransferAccept);
                    break;
                case Envelope.BodyOneofCase.TransferProgress when _active.TryGetValue(message.Envelope.TransferProgress.TransferId, out var reported) && reported.DeviceId == message.Device.DeviceId:
                    if (message.Envelope.TransferProgress.State is TransferState.Completed or TransferState.Failed or TransferState.Cancelled)
                    {
                        reported.Attempt.Confirmed.TrySetResult(message.Envelope.TransferProgress.State);
                    }

                    break;
                case Envelope.BodyOneofCase.TransferPause when (_active.GetValueOrDefault(message.Envelope.TransferPause.TransferId) ?? _kept.GetValueOrDefault(message.Envelope.TransferPause.TransferId)) is { } held && held.DeviceId == message.Device.DeviceId:
                    _logger.LogInformation("{Phone} {What} transfer {Id}", message.Device.Name, message.Envelope.TransferPause.Paused ? "paused" : "goes on with", held.Id);
                    held.HoldUntold = false;
                    await HoldAsync(held, message.Envelope.TransferPause.Paused);
                    break;
                case Envelope.BodyOneofCase.TransferCancel when _active.TryGetValue(message.Envelope.TransferCancel.TransferId, out var cancelled) && cancelled.DeviceId == message.Device.DeviceId:
                    _logger.LogInformation("{Phone} cancelled transfer {Id}", message.Device.Name, cancelled.Id);
                    Abandon(cancelled);
                    break;
                case Envelope.BodyOneofCase.TransferCancel when _expected.TryGetValue(message.Envelope.TransferCancel.TransferId, out var awaited):
                    // Cancelled there before it was offered.
                    awaited.Done.TrySetException(new TransferCancelledException());
                    break;
            }
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Handling {Body} from {Phone} failed", message.Envelope.BodyCase, message.Device.Name);
        }
    }

    private async Task OnOfferAsync(ChannelMessage message)
    {
        var offer = message.Envelope.TransferOffer;
        var accept = new TransferAccept { TransferId = offer.TransferId };

        var backup = offer.Purpose == TransferPurpose.PhotoBackup;
        var before = _kept.GetValueOrDefault(offer.TransferId);
        var ours = before is not null && before.DeviceId == message.Device.DeviceId && offer.CanResume;

        // Bytes only move over Wi‑Fi; an offer over Bluetooth alone cannot be served.
        var refused = offer.Files.Count == 0 ? "no files"
            : !_channel.IsOnWifi(message.Device.DeviceId) ? "no Wi-Fi"
            : !ours && _active.ContainsKey(offer.TransferId) ? "already running"
            : _unwanted.ContainsKey(offer.TransferId) ? "no longer wanted"
            : !_settings.Current.IsOn(AppPart.Files) && !_expected.ContainsKey(offer.TransferId) ? "files are off"
            : backup && (!_settings.Current.TakesPhotoBackup || offer.Files.Count != 1) ? "photo backup is off"
            : null;

        if (refused is not null)
        {
            _logger.LogInformation("Declined transfer {Id} from {Phone}: {Reason}", offer.TransferId, message.Device.Name, refused);
            await _channel.ReplyAsync(message, new Envelope { TransferAccept = accept });
            return;
        }

        if (ours && before is not null)
        {
            // Offered again: the phone's user let it go on.
            before.SetHold(false);
            var attempt = new TransferAttempt();
            var old = before.Attempt;
            before.Attempt = attempt;
            await StopAttemptAsync(old);

            if (before.Batch?.Matches(offer.Files) == true && !before.Cancellation.IsCancellationRequested)
            {
                _logger.LogInformation("Transfer {Id} from {Phone} goes on at {Bytes} bytes", offer.TransferId, message.Device.Name, before.Batch.Kept);
                before.SetState(FileTransferState.Waiting);
                await TakeAsync(message, before, attempt, canResume: true);
                return;
            }

            // Other files under the same id: a new transfer.
            Abandon(before);
        }

        if (backup && PhotoBackupFolder.Has(BackupFolderOf(offer.Files[0]), offer.Files[0].Name, offer.Files[0].Size))
        {
            accept.Accepted = true;
            accept.AlreadyHave = true;
            await _channel.ReplyAsync(message, new Envelope { TransferAccept = accept });
            return;
        }

        // An answer to the PC's own request goes where that request said; an upload into a shared folder goes there
        // when the folder exists and may be written; anything else to the incoming folder.
        _expected.TryGetValue(offer.TransferId, out var expected);
        var folder = expected?.Folder ?? (backup ? BackupFolderOf(offer.Files[0]) : offer.DestinationPath.Length > 0 ? ResolveDestination?.Invoke(offer.DestinationPath) : IncomingFolder);
        expected?.Offered.TrySetResult();

        if (folder is null)
        {
            _logger.LogInformation("Declined transfer {Id} from {Phone}: no shared folder may take it", offer.TransferId, message.Device.Name);
            await _channel.ReplyAsync(message, new Envelope { TransferAccept = accept });
            return;
        }

        var transfer = new FileTransfer(offer.TransferId, message.Device.DeviceId, incoming: true, [.. offer.Files], [])
        {
            Folder = folder,
            Batch = new IncomingBatch([.. offer.Files], folder),
            Expected = expected,
            Backup = backup,
            CanResume = offer.CanResume && !backup,
            Quiet = backup || expected is { Listed: false },
            Thrown = offer.Thrown is not null && expected is null && !backup,
        };

        // Not over a game or a presentation, where Windows keeps its notifications back too.
        transfer.Flies = !transfer.Thrown && !transfer.Quiet && expected is null && offer.DestinationPath.Length == 0 && !NativeMethods.IsFullScreenAppInFront();

        if (offer.CanResume)
        {
            _kept[transfer.Id] = transfer;
        }

        Track(transfer);
        _logger.LogInformation("Accepted {Count} files ({Bytes} bytes) from {Phone}", offer.Files.Count, transfer.TotalBytes, message.Device.Name);

        if (transfer.Thrown)
        {
            Thrown?.Invoke(this, (transfer, offer.Thrown!));
        }
        else if (transfer.Flies)
        {
            Thrown?.Invoke(this, (transfer, new PhotoThrow { X = 0.3f + (0.4f * Random.Shared.NextSingle()), Angle = 24 * (Random.Shared.NextSingle() - 0.5f), Speed = 3 }));
        }

        await TakeAsync(message, transfer, transfer.Attempt, offer.CanResume);
    }

    private string BackupFolderOf(TransferFile file) => PhotoBackupFolder.Of(BackupFolder, file.TakenAt?.ToDateTimeOffset());

    private static async Task StopAttemptAsync(TransferAttempt attempt)
    {
        await attempt.Cancellation.CancelAsync();

        if (attempt.TryTake())
        {
            attempt.DataDone.TrySetCanceled();
        }
        else
        {
            // The end of the old data connection; how it ended was handled where it was awaited.
            await Task.WhenAny(attempt.DataDone.Task, Task.Delay(_connectWindow));
        }
    }

    // Accepts one offer and waits for its bytes.
    private async Task TakeAsync(ChannelMessage message, FileTransfer transfer, TransferAttempt attempt, bool canResume)
    {
        attempt.Offset = transfer.Batch?.Kept ?? 0;
        await _channel.ReplyAsync(message, new Envelope { TransferAccept = new TransferAccept { TransferId = transfer.Id, Accepted = true, DataPort = 0, ResumeFrom = attempt.Offset } });

        try
        {
            await WaitForDataAsync(attempt, transfer.Cancellation.Token);

            // False when only the report had been lost and the phone asked again.
            if (Finish(transfer, FileTransferState.Completed))
            {
                transfer.Expected?.Done.TrySetResult(transfer.SavedPaths);

                if (transfer.Backup)
                {
                    BackedUp(transfer);
                }
                else if (transfer.Expected is null)
                {
                    ShowReceived(transfer);
                }
            }

            _ = ForgetLaterAsync(transfer, attempt);
        }
        catch (Exception exception)
        {
            if (transfer.Attempt != attempt)
            {
                // Offered again: the new attempt has taken over.
                return;
            }

            if (canResume && !transfer.Cancellation.IsCancellationRequested && (IsInterruption(exception) || exception is TimeoutException) && (transfer.IsFinished || transfer.SetState(FileTransferState.Paused)))
            {
                _logger.LogInformation("Transfer {Id} waits for the phone at {Bytes} bytes", transfer.Id, transfer.Batch?.Kept);
                _ = ForgetLaterAsync(transfer, attempt);
                return;
            }

            // Cleaned up before the phone hears of it: it may offer the same files again at once.
            var cancelled = transfer.Cancellation.IsCancellationRequested;
            Drop(transfer, cancelled ? FileTransferState.Cancelled : FileTransferState.Failed);

            if (!cancelled)
            {
                _logger.LogWarning("Receiving transfer {Id} failed: {Reason}", transfer.Id, exception.Message);
                await _channel.SendOverWifiToAsync(transfer.DeviceId, new Envelope { TransferProgress = new TransferProgress { TransferId = transfer.Id, BytesDone = transfer.BytesDone, State = TransferState.Failed } });
            }
        }
    }

    private async Task ForgetLaterAsync(FileTransfer transfer, TransferAttempt attempt)
    {
        if (_kept.ContainsKey(transfer.Id))
        {
            if (!await transfer.WaitForHoldAsync(_pausedAtMost))
            {
                await CancelAsync(transfer);
                return;
            }

            await Task.Delay(_receiverKeepsFor);
        }

        if (transfer.Attempt == attempt)
        {
            Drop(transfer, FileTransferState.Failed);
        }
    }

    // The last word on a transfer: what is incomplete goes away.
    private void Drop(FileTransfer transfer, FileTransferState state)
    {
        _kept.TryRemove(transfer.Id, out _);
        Finish(transfer, state);

        if (transfer.Batch is not { } batch)
        {
            return;
        }

        lock (batch)
        {
            if (transfer.State != FileTransferState.Completed)
            {
                try
                {
                    batch.Discard();
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    _logger.LogWarning("Leftovers of transfer {Id} stay in {Folder}: {Reason}", transfer.Id, transfer.Folder, exception.Message);
                }

                transfer.Expected?.Done.TrySetException(transfer.State == FileTransferState.Cancelled ? new TransferCancelledException() : new IOException("The transfer did not finish"));
            }

            batch.Dispose();
        }
    }

    // Stops a transfer from either side. One whose bytes are moving is cleaned up where they are read.
    private void Abandon(FileTransfer transfer)
    {
        transfer.Cancellation.Cancel();

        if (transfer.Incoming && (transfer.Attempt.TryTake() || transfer.Attempt.DataDone.Task.IsCompleted))
        {
            transfer.Attempt.DataDone.TrySetCanceled();
            Drop(transfer, FileTransferState.Cancelled);
        }
        else
        {
            Finish(transfer, FileTransferState.Cancelled);
        }
    }

    private void BackedUp(FileTransfer transfer)
    {
        try
        {
            // In File Explorer the picture has the day it was taken, like a copy from a camera.
            if (transfer.Files[0].TakenAt is { } taken)
            {
                File.SetLastWriteTimeUtc(transfer.SavedPaths[0], taken.ToDateTime());
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
        {
            _logger.LogDebug(exception, "Setting the date of a backed up photo failed");
        }

        Interlocked.Increment(ref _backedUp);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private async Task ReceiveAsync(FileTransfer transfer, Stream stream, CancellationToken cancellationToken)
    {
        var lastReport = Stopwatch.StartNew();

        void Progress(ulong done)
        {
            transfer.SetProgress(done);

            if (lastReport.Elapsed >= _progressInterval)
            {
                lastReport.Restart();
                _ = _channel.SendOverWifiToAsync(transfer.DeviceId, new Envelope { TransferProgress = new TransferProgress { TransferId = transfer.Id, BytesDone = done, State = TransferState.InProgress } });
            }
        }

        var batch = transfer.Batch ?? throw new InvalidDataException("Not an incoming transfer");
        await batch.ReceiveAsync(stream, Progress, cancellationToken);
        transfer.SetSaved([.. batch.Saved]);
        await _channel.SendOverWifiToAsync(transfer.DeviceId, new Envelope { TransferProgress = new TransferProgress { TransferId = transfer.Id, BytesDone = transfer.TotalBytes, State = TransferState.Completed } }, CancellationToken.None);
        _logger.LogInformation("Received {Count} files ({Bytes} bytes) into {Folder}", batch.Saved.Count, transfer.TotalBytes, transfer.Folder);
    }

    private void Track(FileTransfer transfer, FileTransferState state = FileTransferState.Waiting)
    {
        transfer.SetState(state);
        _active[transfer.Id] = transfer;

        if (transfer.Quiet)
        {
            return;
        }

        transfer.Changed += (sender, e) => Changed?.Invoke(this, EventArgs.Empty);

        lock (_lock)
        {
            _transfers.Insert(0, transfer);

            if (_transfers.Count > _historyLength && _transfers.FindLastIndex(t => t.IsFinished) is var last and >= 0)
            {
                _transfers.RemoveAt(last);
            }
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void Untrack(FileTransfer? row)
    {
        if (row is null)
        {
            return;
        }

        _active.TryRemove(row.Id, out _);

        lock (_lock)
        {
            _transfers.Remove(row);
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    private bool Finish(FileTransfer transfer, FileTransferState state)
    {
        var ended = !transfer.IsFinished && transfer.SetState(state);
        _active.TryRemove(new KeyValuePair<string, FileTransfer>(transfer.Id, transfer));

        if (ended)
        {
            _logger.LogInformation("Transfer {Id} ended: {State}", transfer.Id, transfer.State);
        }

        return ended;
    }

    private void ShowReceived(FileTransfer transfer)
    {
        // A thrown photo shows itself.
        if (transfer.SavedPaths.Count == 0 || transfer.Thrown)
        {
            return;
        }

        try
        {
            var first = transfer.SavedPaths[0];
            var title = transfer.SavedPaths.Count == 1
                ? _localization.Format("Toast_FileReceived", Path.GetFileName(first))
                : _localization.Format("Toast_FilesReceived", transfer.SavedPaths.Count);
            var notification = new AppNotificationBuilder()
                .AddText(title)
                .AddText(transfer.Folder ?? IncomingFolder)
                .AddArgument("page", "Files")
                .AddButton(new AppNotificationButton(_localization.GetString("Toast_ShowFile")).AddArgument("reveal", first))
                .BuildNotification();

            // They were seen coming in: only the list of notifications keeps them.
            notification.SuppressDisplay = transfer.Flies;
            AppNotificationManager.Default.Show(notification);
        }
        catch (Exception exception)
        {
            _logger.LogDebug(exception, "Showing the received-files notification failed");
        }
    }
}
