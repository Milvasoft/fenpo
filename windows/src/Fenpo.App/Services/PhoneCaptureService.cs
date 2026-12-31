using Fenpo.Core.Settings;
using Fenpo.Protocol.V1;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Windows.AppNotifications;
using Microsoft.Windows.AppNotifications.Builder;

namespace Fenpo.App.Services;

/// <summary>
/// How a request for a photo or a document ended.
/// </summary>
public enum CaptureEnd
{
    /// <summary>It is on the PC.</summary>
    Taken,

    /// <summary>The PC's user does not want it any more.</summary>
    Stopped,

    /// <summary>The phone's user does not want to, or someone cancelled the transfer.</summary>
    Refused,

    /// <summary>The phone could not take or send it.</summary>
    Failed,

    /// <summary>Nothing came for a long time.</summary>
    TimedOut,
}

/// <summary>
/// The request the phone works on.
/// </summary>
/// <param name="Kind">What was asked for.</param>
/// <param name="State">What the phone said last; unspecified before it said anything.</param>
/// <param name="Coming">Whether the file is on its way.</param>
public sealed record RunningCapture(CaptureKind Kind, CaptureState State, bool Coming);

/// <summary>
/// What came of a request.
/// </summary>
/// <param name="Kind">What was asked for.</param>
/// <param name="End">How it ended.</param>
/// <param name="Path">The file, when it was taken.</param>
public sealed record CaptureResult(CaptureKind Kind, CaptureEnd End, string? Path = null);

/// <summary>
/// Photos and scanned documents the PC's user asks the phone for (capture.proto, CAPABILITY_CAPTURE), one at a time. The
/// file comes as a transfer the PC accepts without asking and goes to the incoming folder.
/// </summary>
public sealed class PhoneCaptureService(PhoneChannel channel, FileTransferService transfers, CameraService camera, ISettingsStore settings, LocalizationService localization, ILogger<PhoneCaptureService> logger) : IHostedService
{
    // protocol/README.md, "A photo or a document for the PC".
    private static readonly TimeSpan _openWithin = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan _patience = TimeSpan.FromHours(1);
    private static readonly TimeSpan _wifiCheck = TimeSpan.FromSeconds(20);

    private readonly PhoneChannel _channel = channel;
    private readonly FileTransferService _transfers = transfers;
    private readonly CameraService _camera = camera;
    private readonly ISettingsStore _settings = settings;
    private readonly LocalizationService _localization = localization;
    private readonly ILogger<PhoneCaptureService> _logger = logger;
    private readonly Lock _state = new();
    private Request? _request;

    /// <summary>
    /// Raised from any thread when <see cref="Running"/> or <see cref="Last"/> changed.
    /// </summary>
    public event EventHandler? Changed;

    /// <summary>
    /// Gets a value indicating whether the phone in use can take something for the PC now.
    /// </summary>
    public bool Available => _channel.IsConnected && _channel.Supports(Capability.Capture) && _settings.Current.IsOn(AppPart.Files);

    /// <summary>
    /// Gets a value indicating whether the phone's camera is in use as a webcam; a photo would break its picture.
    /// </summary>
    public bool CameraBusy => _camera.State is CameraState.Starting or CameraState.Streaming;

    /// <summary>
    /// Gets the request the phone works on, or null.
    /// </summary>
    public RunningCapture? Running { get; private set; }

    /// <summary>
    /// Gets what came of the last request since Fenpo started, or null.
    /// </summary>
    public CaptureResult? Last { get; private set; }

    /// <summary>
    /// Gets or sets how long a file that is on its way may stand still.
    /// </summary>
    internal TimeSpan Standstill { get; set; } = TimeSpan.FromMinutes(10);

    /// <inheritdoc/>
    public Task StartAsync(CancellationToken cancellationToken)
    {
        _channel.MessageReceived += (sender, message) => _ = OnStatusAsync(message);
        _camera.Changed += (sender, e) => Changed?.Invoke(this, EventArgs.Empty);
        _channel.HelloReceived += (sender, message) => _ = AskAgainAsync(message);
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>
    /// Asks the phone's user for a photo or a document and waits for it.
    /// </summary>
    /// <param name="kind">What.</param>
    /// <returns>What came of it, or null when it did not start: another request runs, the phone is a webcam now, or no phone can do it.</returns>
    public async Task<CaptureResult?> TakeAsync(CaptureKind kind)
    {
        if (!Available || CameraBusy || _channel.Phone is not { } phone)
        {
            return null;
        }

        using var request = new Request(kind, phone.DeviceId);

        if (Interlocked.CompareExchange(ref _request, request, null) is not null)
        {
            return null;
        }

        Last = null;
        Report(request, CaptureState.Unspecified, coming: false);
        CaptureResult result;

        try
        {
            result = await RunAsync(request);
        }
        finally
        {
            lock (_state)
            {
                _request = null;
                Running = null;
            }
        }

        _logger.LogInformation("Asked the phone for a {Kind}: {End}", kind, result.End);
        Last = result;
        Changed?.Invoke(this, EventArgs.Empty);

        if (result.Path is { } path)
        {
            ShowTaken(kind, path);
        }

        return result;
    }

    /// <summary>
    /// Gives up the running request.
    /// </summary>
    public void Stop() => _request?.End(CaptureEnd.Stopped);

    private async Task<CaptureResult> RunAsync(Request request)
    {
        var expected = _transfers.ExpectAsync(request.TransferId, _transfers.IncomingFolder, listed: true, _patience, () => OnComing(request), request.Token);
        _ = GiveUpUnopenedAsync(request);
        var end = CaptureEnd.Failed;

        try
        {
            // Not sent: it may be on its way back to the PC, and then hears of it after its Hello.
            await _channel.SendToAsync(request.DeviceId, request.Message(), request.Token);
            var files = await expected;

            if (files.Count == 1 && IsAnswer(request.Kind, files[0]))
            {
                return new CaptureResult(request.Kind, CaptureEnd.Taken, files[0]);
            }

            _logger.LogWarning("The phone answered a request for a {Kind} with something else", request.Kind);
        }
        catch (OperationCanceledException)
        {
            end = request.Ended ?? CaptureEnd.Stopped;
        }
        catch (TransferCancelledException)
        {
            // Files turned off on the PC end it too, and then the phone has to hear of it.
            end = _settings.Current.IsOn(AppPart.Files) ? CaptureEnd.Refused : CaptureEnd.Stopped;
        }
        catch (TimeoutException)
        {
            end = CaptureEnd.TimedOut;
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentOutOfRangeException)
        {
            _logger.LogInformation("The phone's {Kind} did not arrive: {Reason}", request.Kind, exception.Message);
        }

        // Ends the waiting too when the request itself could not be sent.
        request.End(end);
        await Task.WhenAny(expected);

        if (end is CaptureEnd.Stopped or CaptureEnd.TimedOut)
        {
            await _channel.SendToAsync(request.DeviceId, Cancel(request.TransferId));
        }

        return new CaptureResult(request.Kind, end);
    }

    private static async Task GiveUpUnopenedAsync(Request request)
    {
        try
        {
            await Task.Delay(_openWithin, request.Token);

            if (!request.Opened && !request.Coming)
            {
                request.End(CaptureEnd.TimedOut);
            }
        }
        catch (Exception exception) when (exception is OperationCanceledException or ObjectDisposedException)
        {
            // The request ended.
        }
    }

    // "Open" starts what came, so it has to be what was asked for.
    private static bool IsAnswer(CaptureKind kind, string path) => Path.GetExtension(path).ToUpperInvariant() is var type && (kind == CaptureKind.Document ? type is ".PDF" : type is ".JPG" or ".JPEG");

    private void OnComing(Request request)
    {
        request.Coming = true;
        Report(request, CaptureState.Open, coming: true);
        _ = GiveUpStandingAsync(request);
    }

    // A phone that ended with the file half sent says nothing any more.
    private async Task GiveUpStandingAsync(Request request)
    {
        try
        {
            var moved = DateTimeOffset.Now;
            ulong? bytes = null;

            while (DateTimeOffset.Now - moved < Standstill)
            {
                await Task.Delay(Standstill / 30, request.Token);

                if (_transfers.Transfers.FirstOrDefault(t => t.Id == request.TransferId) is { } transfer && transfer.BytesDone != bytes)
                {
                    bytes = transfer.BytesDone;
                    moved = DateTimeOffset.Now;
                }
            }

            request.End(CaptureEnd.TimedOut);
        }
        catch (Exception exception) when (exception is OperationCanceledException or ObjectDisposedException)
        {
            // The request ended.
        }
    }

    private async Task OnStatusAsync(ChannelMessage message)
    {
        if (message.Envelope.BodyCase != Envelope.BodyOneofCase.CaptureStatus)
        {
            return;
        }

        var status = message.Envelope.CaptureStatus;

        if (_request is not { } request || request.TransferId != status.TransferId || request.DeviceId != message.Device.DeviceId || request.Token.IsCancellationRequested)
        {
            // Given up on here while the phone was away.
            if (status.State is CaptureState.WaitingForTap or CaptureState.Open)
            {
                await _channel.ReplyAsync(message, Cancel(status.TransferId));
            }

            return;
        }

        switch (status.State)
        {
            case CaptureState.Cancelled:
                request.End(CaptureEnd.Refused);
                break;
            case CaptureState.Failed:
                request.End(CaptureEnd.Failed);
                break;
            case CaptureState.WaitingForTap or CaptureState.Open when !request.Coming:
                Report(request, status.State, coming: false);

                if (status.State == CaptureState.Open && request.TryOpen())
                {
                    await KeepWifiAsync(request);
                }

                break;
        }
    }

    // The file goes over Wi‑Fi only, and nobody knows when it is ready: the phone is kept on Wi‑Fi while its camera is open.
    private async Task KeepWifiAsync(Request request)
    {
        try
        {
            while (!request.Coming)
            {
                await _channel.EnsureWifiAsync(request.DeviceId, "capture", request.Token);
                await Task.Delay(_wifiCheck, request.Token);
            }
        }
        catch (Exception exception) when (exception is OperationCanceledException or ObjectDisposedException)
        {
            // The request ended.
        }
    }

    // The phone was away, or Fenpo on it was restarted: it may not have the request.
    private async Task AskAgainAsync(ChannelMessage hello)
    {
        if (_request is { Coming: false } request && request.DeviceId == hello.Device.DeviceId && !request.Token.IsCancellationRequested && hello.Envelope.Hello is { } offered && offered.Capabilities.Contains(Capability.Capture))
        {
            await _channel.ReplyAsync(hello, request.Message());
        }
    }

    private void Report(Request request, CaptureState state, bool coming)
    {
        lock (_state)
        {
            // It ended while this was on its way, or the file came first.
            if (_request != request || (request.Coming && !coming))
            {
                return;
            }

            Running = new RunningCapture(request.Kind, state, coming);
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    private static Envelope Cancel(string transferId) => new() { CaptureCancel = new CaptureCancel { TransferId = transferId } };

    private void ShowTaken(CaptureKind kind, string path)
    {
        try
        {
            var notification = new AppNotificationBuilder()
                .AddText(_localization.GetString(kind == CaptureKind.Document ? "Capture_DocumentCame" : "Capture_PhotoCame"))
                .AddText(Path.GetFileName(path))
                .AddArgument("page", "Files")
                .AddButton(new AppNotificationButton(_localization.GetString("Capture_Copy/Content")).AddArgument("copyfile", path))
                .AddButton(new AppNotificationButton(_localization.GetString("Toast_ShowFile")).AddArgument("reveal", path))
                .BuildNotification();
            AppNotificationManager.Default.Show(notification);
        }
        catch (Exception exception)
        {
            _logger.LogDebug(exception, "Showing the notification of a {Kind} failed", kind);
        }
    }

    private sealed class Request : IDisposable
    {
        private readonly CancellationTokenSource _stop = new();
        private readonly Lock _lock = new();
        private int _opened;
        private bool _disposed;

        public Request(CaptureKind kind, string deviceId)
        {
            Kind = kind;
            DeviceId = deviceId;
            Token = _stop.Token;
        }

        public CaptureKind Kind { get; }

        public string DeviceId { get; }

        public string TransferId { get; } = Guid.NewGuid().ToString();

        public CancellationToken Token { get; }

        public CaptureEnd? Ended { get; private set; }

        public bool Coming { get; set; }

        public bool Opened => Volatile.Read(ref _opened) != 0;

        public Envelope Message() => new() { CaptureRequest = new CaptureRequest { Kind = Kind, TransferId = TransferId } };

        // Only the first time: the caller then keeps the phone on Wi‑Fi.
        public bool TryOpen() => Interlocked.Exchange(ref _opened, 1) == 0;

        public void End(CaptureEnd end)
        {
            lock (_lock)
            {
                if (_disposed || Ended is not null)
                {
                    return;
                }

                Ended = end;
            }

            _stop.Cancel();
        }

        public void Dispose()
        {
            End(CaptureEnd.Stopped);

            lock (_lock)
            {
                _disposed = true;
            }

            _stop.Dispose();
        }
    }
}
