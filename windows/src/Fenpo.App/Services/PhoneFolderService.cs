using System.Collections.Concurrent;
using Fenpo.Core.Files;
using Fenpo.Protocol.V1;
using Microsoft.Extensions.Logging;

namespace Fenpo.App.Services;

/// <summary>
/// What came of asking the phone for a folder.
/// </summary>
/// <param name="Listing">The folder, or null.</param>
/// <param name="Gone">The phone answered that the folder is not there, or no longer shown to the PC.</param>
public sealed record PhoneFolderAnswer(FolderListing? Listing, bool Gone = false);

/// <summary>
/// How a copy from the phone ended.
/// </summary>
public enum PhoneCopyEnd
{
    /// <summary>Everything came.</summary>
    Complete,

    /// <summary>Some of it came.</summary>
    Partly,

    /// <summary>Nothing came.</summary>
    Failed,

    /// <summary>Someone cancelled it, here or on the phone.</summary>
    Cancelled,

    /// <summary>It did not start: another copy is running.</summary>
    Busy,
}

/// <summary>
/// What came of a copy from the phone.
/// </summary>
/// <param name="Made">The copies: files and folders on the PC.</param>
/// <param name="End">How it ended.</param>
/// <param name="Files">Files that arrived, also those in folders.</param>
/// <param name="LeftOut">What the phone cannot give at all: hidden files, documents without a file.</param>
public sealed record PhoneCopyResult(IReadOnlyList<string> Made, PhoneCopyEnd End, int Files = 0, int LeftOut = 0);

/// <summary>
/// The phone's folders from the PC (files.proto, CAPABILITY_PHONE_FOLDERS): the ones its user picked, with what is in
/// them. Files come as a transfer the PC accepts without asking and go as one with a destination. Over Wi‑Fi only.
/// </summary>
public sealed class PhoneFolderService(PhoneChannel channel, FileTransferService transfers, ILogger<PhoneFolderService> logger)
{
    private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(20);

    // The phone reads every file once before it offers them.
    private static readonly TimeSpan _offerTime = TimeSpan.FromMinutes(10);

    // The phone answers a deletion when the last file is gone.
    private static readonly TimeSpan _changeTime = TimeSpan.FromMinutes(2);

    // How long the phone may be away before it offered the files.
    private static readonly TimeSpan _awayLimit = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan _look = TimeSpan.FromSeconds(5);
    private const int _maxThumbnails = 400;

    private readonly PhoneChannel _channel = channel;
    private readonly FileTransferService _transfers = transfers;
    private readonly ILogger<PhoneFolderService> _logger = logger;
    private readonly ConcurrentDictionary<string, byte[]> _thumbnails = new();
    private readonly SemaphoreSlim _thumbnailRequests = new(3);
    private CancellationTokenSource? _copy;

    /// <summary>
    /// Gets a value indicating whether the phone that is shown can show its folders now.
    /// </summary>
    public bool Available => _channel.IsConnected && _channel.Supports(Capability.PhoneFolders);

    /// <summary>
    /// Gets a value indicating whether a certain phone can show its folders now.
    /// </summary>
    /// <param name="phone">Phone id.</param>
    /// <returns>True when it can, over Wi‑Fi.</returns>
    public bool Reaches(string phone) => _channel.IsOnWifi(phone) && _channel.Supports(phone, Capability.PhoneFolders);

    /// <summary>
    /// Lists a folder.
    /// </summary>
    /// <param name="path">Path the phone gave, or empty for the picked folders.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <param name="phone">Phone id; null for the one that is shown.</param>
    /// <returns>The phone's answer; neither listing nor gone when it did not answer.</returns>
    public async Task<PhoneFolderAnswer> ListAsync(string path, CancellationToken cancellationToken = default, string? phone = null)
    {
        var answer = await AskAsync(phone, new Envelope { FolderListRequest = new FolderListRequest { Path = path } }, _timeout, cancellationToken);

        if (answer?.FolderListing is { } listing)
        {
            return new PhoneFolderAnswer(listing);
        }

        _logger.LogInformation("Phone folder not listed: {Body} {Error}", answer?.BodyCase, answer?.Error?.Code);
        return new PhoneFolderAnswer(null, answer?.Error?.Code == ErrorCode.InvalidRequest);
    }

    /// <summary>
    /// Gets a small picture of a file.
    /// </summary>
    /// <param name="entry">File.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>JPEG bytes; empty when there is none.</returns>
    public async Task<byte[]> ThumbnailAsync(FolderEntry entry, CancellationToken cancellationToken = default)
    {
        var key = $"{_channel.Phone?.DeviceId}|{entry.Path}|{entry.ModifiedAt?.Seconds}|{entry.Size}";

        if (_thumbnails.TryGetValue(key, out var known))
        {
            return known;
        }

        await _thumbnailRequests.WaitAsync(cancellationToken);

        try
        {
            var answer = await _channel.RequestOverWifiAsync(new Envelope { FileThumbnailRequest = new FileThumbnailRequest { Path = entry.Path, MaxPx = 96 } }, _timeout, cancellationToken);

            if (answer?.FileThumbnail is not { } thumbnail)
            {
                return [];
            }

            if (_thumbnails.Count >= _maxThumbnails)
            {
                _thumbnails.Clear();
            }

            return _thumbnails[key] = thumbnail.Jpeg.ToByteArray();
        }
        finally
        {
            _thumbnailRequests.Release();
        }
    }

    /// <summary>
    /// Renames, deletes or creates.
    /// </summary>
    /// <param name="kind">What.</param>
    /// <param name="path">The item, or the folder to create in.</param>
    /// <param name="name">New name.</param>
    /// <returns>Whether the phone did it; null when it did not answer, so nobody knows.</returns>
    public async Task<bool?> ChangeAsync(FileChangeKind kind, string path, string name = "")
    {
        var answer = await RequestChangeAsync(kind, path, name);
        return answer is null ? null : answer.FileChangeResult is { Ok: true };
    }

    /// <summary>
    /// The same for who needs the item as it is afterwards.
    /// </summary>
    /// <param name="kind">What.</param>
    /// <param name="path">The item, or the folder to create in.</param>
    /// <param name="name">New name.</param>
    /// <param name="phone">Phone id.</param>
    /// <returns>The phone's answer, or null.</returns>
    public async Task<FileChangeResult?> ChangeItemAsync(FileChangeKind kind, string path, string name, string phone) => (await RequestChangeAsync(kind, path, name, phone))?.FileChangeResult;

    private async Task<Envelope?> AskAsync(string? phone, Envelope request, TimeSpan timeout, CancellationToken cancellationToken = default) => (phone ?? _channel.Phone?.DeviceId) is { } id ? await _channel.RequestOverWifiAsync(id, request, timeout, cancellationToken) : null;

    private Task<Envelope?> RequestChangeAsync(FileChangeKind kind, string path, string name, string? phone = null) => AskAsync(phone, new Envelope { FileChange = new FileChange { Kind = kind, Path = path, NewName = name } }, _changeTime);

    /// <summary>
    /// Sends files into a folder of the phone.
    /// </summary>
    /// <param name="files">Files on the PC.</param>
    /// <param name="folder">Path the phone gave.</param>
    /// <returns>Whether the offer went out, or why not.</returns>
    public Task<SendFilesResult> UploadAsync(IReadOnlyList<string> files, string folder) => _transfers.SendAsync(files, folder);

    /// <summary>
    /// Raised when <see cref="Copying"/> changed, on any thread.
    /// </summary>
    public event EventHandler? CopyingChanged;

    /// <summary>
    /// Gets how many files of the running copy arrived so far, or null when nothing is being copied.
    /// </summary>
    public int? Copying { get; private set; }

    /// <summary>
    /// Stops the running copy; what arrived stays.
    /// </summary>
    public void CancelCopy()
    {
        try
        {
            _copy?.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // It ended at this moment.
        }
    }

    /// <summary>
    /// Copies files and folders, one such copy at a time. It goes on when the page that started it is closed.
    /// </summary>
    /// <param name="items">Items of the phone.</param>
    /// <param name="target">Folder on the PC.</param>
    /// <param name="listed">Whether single files show on the Files page.</param>
    /// <returns>What came of it.</returns>
    public async Task<PhoneCopyResult> CopyAsync(IReadOnlyList<FolderEntry> items, string target, bool listed)
    {
        using var copy = new CancellationTokenSource();

        if (Interlocked.CompareExchange(ref _copy, copy, null) is not null)
        {
            return new PhoneCopyResult([], PhoneCopyEnd.Busy);
        }

        var made = new List<string>();
        var complete = true;
        var files = 0;
        var leftOut = 0;

        // The copy stays with this phone, also when another one is shown meanwhile.
        var phone = _channel.Phone?.DeviceId;

        try
        {
            Report(0);

            foreach (var paths in items.Where(i => !i.IsFolder).Select(i => i.Path).Chunk(FolderCopy.FilesAtOnce))
            {
                var saved = await FetchAsync(paths, target, listed, copy.Token, phone);
                made.AddRange(saved);
                files += saved.Count;
                complete &= saved.Count == paths.Length;
                Report(files);
            }

            foreach (var folder in items.Where(i => i.IsFolder))
            {
                var before = files;
                var result = await CopyFolderAsync(folder, target, count => Report(before + count), copy.Token, phone);
                made.Add(result.Path);
                files += result.Copied;
                leftOut += result.LeftOut;
                complete &= result.Complete;
            }

            return new PhoneCopyResult(made, complete ? PhoneCopyEnd.Complete : made.Count == 0 ? PhoneCopyEnd.Failed : PhoneCopyEnd.Partly, files, leftOut);
        }
        catch (OperationCanceledException)
        {
            return new PhoneCopyResult(made, PhoneCopyEnd.Cancelled, files, leftOut);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            _logger.LogInformation("Copying from the phone failed: {Reason}", exception.Message);
            return new PhoneCopyResult(made, PhoneCopyEnd.Failed, files, leftOut);
        }
        finally
        {
            _copy = null;
            Report(null);
        }
    }

    private void Report(int? files)
    {
        Copying = files;
        CopyingChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Copies files from the phone.
    /// </summary>
    /// <param name="paths">Paths the phone gave, <see cref="FolderCopy.FilesAtOnce"/> at most.</param>
    /// <param name="folder">Folder on the PC.</param>
    /// <param name="listed">Whether the transfer shows on the Files page.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <param name="phone">Phone id; null for the one that is shown.</param>
    /// <returns>The saved files; empty when they did not come.</returns>
    /// <exception cref="OperationCanceledException">Cancelled here, in the list of transfers or on the phone.</exception>
    public async Task<IReadOnlyList<string>> FetchAsync(IReadOnlyList<string> paths, string folder, bool listed, CancellationToken cancellationToken = default, string? phone = null)
    {
        phone ??= _channel.Phone?.DeviceId;
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        using var asking = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var transferId = Guid.NewGuid().ToString();
        var fetch = new FileFetch { Path = paths[0], TransferId = transferId };
        fetch.MorePaths.AddRange(paths.Skip(1));

        // The offer is the answer; from then on the transfer has its own limits.
        var expected = _transfers.ExpectAsync(transferId, folder, listed, _offerTime, asking.Cancel, stop.Token);
        var refused = RefusedAsync(phone, new Envelope { FileFetch = fetch }, asking.Token);
        var left = LeftAsync(phone, asking.Token);

        try
        {
            var open = new List<Task<bool>> { refused, left };

            while (open.Count > 0 && await Task.WhenAny([expected, .. open]) is Task<bool> ended)
            {
                open.Remove(ended);

                if (await ended)
                {
                    _logger.LogInformation("The phone does not send {Count} files: {Reason}", paths.Count, ended == left ? "it left" : "refused");
                    await stop.CancelAsync();
                    break;
                }
            }

            return await expected;
        }
        catch (TransferCancelledException exception)
        {
            throw new OperationCanceledException(exception.Message, exception);
        }
        catch (Exception exception) when (exception is TimeoutException or IOException or InvalidDataException or UnauthorizedAccessException || (exception is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            _logger.LogInformation("Copying {Count} files from the phone failed: {Reason}", paths.Count, exception.Message);
            return [];
        }
        finally
        {
            await asking.CancelAsync();
            await stop.CancelAsync();
        }
    }

    // True when the phone says that no offer will come, or cannot be asked. No answer because it opened a new session
    // says nothing: it offers on that one.
    private async Task<bool> RefusedAsync(string? phone, Envelope request, CancellationToken cancellationToken)
    {
        try
        {
            var answer = await AskAsync(phone, request, Timeout.InfiniteTimeSpan, cancellationToken);
            return answer is null ? !IsThere(phone) : answer.Error is not null;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }

    private bool IsThere(string? phone) => phone is not null && _channel.IsOnWifi(phone);

    // True once the phone has been away for a while.
    private async Task<bool> LeftAsync(string? phone, CancellationToken cancellationToken)
    {
        try
        {
            for (var away = TimeSpan.Zero; away < _awayLimit; away = IsThere(phone) ? TimeSpan.Zero : away + _look)
            {
                await Task.Delay(_look, cancellationToken);
            }

            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }

    /// <summary>
    /// Copies a folder with everything in it.
    /// </summary>
    /// <param name="folder">The phone's folder.</param>
    /// <param name="target">Folder on the PC.</param>
    /// <param name="progress">Called with the number of files that arrived so far.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <param name="phone">Phone id; null for the one that is shown.</param>
    /// <returns>Where it is and whether all of it came.</returns>
    public Task<FolderCopyResult> CopyFolderAsync(FolderEntry folder, string target, Action<int>? progress, CancellationToken cancellationToken, string? phone = null)
    {
        var copy = new FolderCopy(async (path, token) => (await ListAsync(path, token, phone)).Listing, async (paths, into, token) => (await FetchAsync(paths, into, listed: false, token, phone)).Count);
        return copy.RunAsync(folder, target, progress, cancellationToken);
    }
}
