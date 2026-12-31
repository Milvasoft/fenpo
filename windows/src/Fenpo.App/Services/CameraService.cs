using Fenpo.Core.Channel;
using Fenpo.Core.Settings;
using Fenpo.Protocol.V1;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Fenpo.App.Services;

/// <summary>
/// The phone's camera (CAPABILITY_CAMERA, camera.proto): starts and stops it, keeps the lens choice in step both
/// ways (the Camera page and changes made on the phone), and takes the camera stream from
/// <see cref="MediaStreamRouter"/> for the preview. Center Stage, portrait blur and the phone's microphone are not
/// offered (removed 17 Oct: they did not work reliably), so both are always sent off.
/// </summary>
public sealed class CameraService(PhoneChannel channel, ISettingsStore settings, ILogger<CameraService> logger) : IHostedService
{
    private const float _largestZoom = 8;
    private const uint _fullHd = 1080;
    private const uint _ultraHd = 2160;
    private static readonly TimeSpan _changeInterval = TimeSpan.FromMilliseconds(80);
    private static readonly TimeSpan _settles = TimeSpan.FromMilliseconds(700);

    private readonly PhoneChannel _channel = channel;
    private readonly ISettingsStore _settings = settings;
    private readonly ILogger<CameraService> _logger = logger;

    // The phone whose camera runs, also while another one is shown.
    private string? _phone;
    private string? _streamId;
    private CameraSettings? _sent;
    private bool _adopting;
    private float _zoom = 1;
    private uint? _appHeight;
    private DateTimeOffset _changedAt;
    private bool _sendingChange;
    private CameraSettings? _unsettled;

    /// <summary>
    /// Raised from a background thread when the state or what the camera offers changed.
    /// </summary>
    public event EventHandler? Changed;

    /// <summary>
    /// Raised from a background thread when the phone opened the camera stream.
    /// </summary>
    public event EventHandler<MediaFeed>? StreamOpened;

    /// <summary>
    /// Gets the latest state the phone reported.
    /// </summary>
    public CameraState State { get; private set; } = CameraState.Stopped;

    /// <summary>
    /// Gets the size and codec as encoded, or null before streaming.
    /// </summary>
    public VideoFormat? Video { get; private set; }

    /// <summary>
    /// Gets the lens in use, also when it was changed on the phone.
    /// </summary>
    public CameraLens Lens => _settings.Current.CameraLens;

    /// <summary>
    /// Gets the zoom of the wide and the front lens, from 1.
    /// </summary>
    public float Zoom => _zoom;

    /// <summary>
    /// Gets the largest zoom to offer; 1 when the phone offers none.
    /// </summary>
    public float MaxZoom { get; private set; } = 1;

    /// <summary>
    /// Gets a value indicating whether the phone's light is on.
    /// </summary>
    public bool Light { get; private set; }

    /// <summary>
    /// Gets a value indicating whether the camera in use has a light.
    /// </summary>
    public bool HasLight { get; private set; }

    /// <summary>
    /// Gets a value indicating whether the phone said that this camera has no 4K picture.
    /// </summary>
    public bool No4K { get; private set; }

    /// <summary>
    /// Gets or sets the height an app with Fenpo Kamera open takes; null while none has. More would only warm the phone.
    /// </summary>
    public uint? AppHeight
    {
        get => _appHeight;
        set
        {
            if (_appHeight != value)
            {
                _appHeight = value;
                _ = SendChangeAsync();
            }
        }
    }

    /// <summary>
    /// Gets a value indicating whether the last start failed because Fenpo on the phone does not offer the camera
    /// (an older version).
    /// </summary>
    public bool Unsupported { get; private set; }

    /// <summary>
    /// Gets a value indicating whether the phone that is shown has a camera Fenpo can use.
    /// </summary>
    public bool CanUseCamera => _channel.IsConnected && _channel.Supports(Capability.Camera) && _settings.Current.IsOn(AppPart.Camera);

    /// <inheritdoc/>
    public Task StartAsync(CancellationToken cancellationToken)
    {
        _channel.MessageReceived += (sender, message) => OnMessage(message);
        _settings.Changed += (sender, current) => _ = OnSettingsChangedAsync(current);
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    // Closing Fenpo is a stop, not a lost connection: the phone says so instead of reporting a failure.
    Task IHostedService.StopAsync(CancellationToken cancellationToken) => StopCameraAsync().WaitAsync(TimeSpan.FromSeconds(1), cancellationToken);

    /// <summary>
    /// Asks the phone to start its camera for an app; Android first asks for a tap on the phone.
    /// </summary>
    /// <param name="consumer">App using the camera, shown on the phone.</param>
    /// <returns>False when the phone could not be reached.</returns>
    public async Task<bool> StartCameraAsync(string consumer)
    {
        if (!CanUseCamera)
        {
            _logger.LogInformation("Camera not asked: phone connected {Connected}, offers the camera {Offers}", _channel.IsConnected, _channel.Supports(Capability.Camera));
            SetState(CameraState.Failed);
            Unsupported = _channel.IsConnected;
            return false;
        }

        if (_channel.Phone?.DeviceId is { } phone && phone != _phone)
        {
            await StopCameraAsync();
            _phone = phone;
        }

        Unsupported = false;
        _zoom = 1;
        Light = false;
        _unsettled = null;
        _sent = ToWire(_settings.Current);
        var (width, height) = _sent.PictureHeight == _ultraHd ? (3840u, _ultraHd) : (1920u, _fullHd);
        var start = new CameraStart
        {
            Settings = _sent,
            Video = new VideoFormat { Codec = VideoCodec.H264, Width = width, Height = height, Fps = 30, BitrateKbps = height == _ultraHd ? 25000u : 6000u },
            Consumer = consumer,

            // No audio until the PC has a virtual microphone to put it in.
            Accepted = new AcceptedFormats { Video = { VideoCodec.H264 } },
        };
        SetState(CameraState.Starting);
        var sent = await SendAsync(new Envelope { CameraStart = start });
        _logger.LogInformation("Camera asked for {Consumer} at {Width}x{Height}: {Sent}", consumer, width, height, sent);

        if (!sent)
        {
            SetState(CameraState.Failed);
        }

        return sent;
    }

    /// <summary>
    /// Stops the phone's camera.
    /// </summary>
    /// <returns>A task that completes when the phone was told.</returns>
    public async Task StopCameraAsync()
    {
        if (State is CameraState.Stopped)
        {
            return;
        }

        await SendAsync(new Envelope { CameraStop = new CameraStop() });
        SetState(CameraState.Stopped);
    }

    /// <summary>
    /// Asks the phone for a key frame, so the picture can start or recover without waiting for the next one.
    /// </summary>
    /// <returns>A task that completes when sent.</returns>
    public Task RequestKeyFrameAsync() => _streamId is { } id ? SendAsync(new Envelope { RequestKeyFrame = new RequestKeyFrame { StreamId = id } }) : Task.CompletedTask;

    /// <summary>
    /// Takes the camera stream the phone opened.
    /// </summary>
    /// <param name="device">The phone.</param>
    /// <param name="feed">Stream.</param>
    /// <returns>False when another phone's camera runs; otherwise true once the phone was asked for a key frame.</returns>
    public async Task<bool> AcceptAsync(PairedAppDevice device, MediaFeed feed)
    {
        if (!Takes(device))
        {
            return false;
        }

        _streamId = feed.Open.StreamId;
        Video = feed.Open.Video;
        StreamOpened?.Invoke(this, feed);
        await RequestKeyFrameAsync();
        return true;
    }

    private async Task<bool> SendAsync(Envelope envelope) => _phone is { } phone && await _channel.SendToAsync(phone, envelope);

    // One camera at a time: while it runs, what another phone says about its own changes nothing.
    private bool Takes(PairedAppDevice device)
    {
        if (_phone != device.DeviceId && State is not (CameraState.Stopped or CameraState.Failed))
        {
            return false;
        }

        _phone = device.DeviceId;
        return true;
    }

    /// <summary>
    /// Zooms the running camera.
    /// </summary>
    /// <param name="zoom">Ratio, from 1.</param>
    /// <returns>A task that completes when the phone was told.</returns>
    public Task SetZoomAsync(double zoom)
    {
        _zoom = (float)Math.Round(Math.Clamp(zoom, 1, Math.Max(1, MaxZoom)), 1);
        return SendChangeAsync();
    }

    /// <summary>
    /// Turns the phone's light on or off while the camera runs.
    /// </summary>
    /// <param name="on">On.</param>
    /// <returns>A task that completes when the phone was told.</returns>
    public Task SetLightAsync(bool on)
    {
        Light = on && HasLight;
        return SendChangeAsync();
    }

    // Lens choices on the PC: wide (back, 1×), ultra wide (back, 0.5×), front.
    private CameraSettings ToWire(AppSettings settings) => new()
    {
        Facing = settings.CameraLens == CameraLens.Front ? CameraFacing.Front : CameraFacing.Back,
        Zoom = settings.CameraLens == CameraLens.UltraWide ? 0.5f : _zoom,
        Light = Light,
        Microphone = false,
        CenterStage = false,
        PictureHeight = settings.CameraIn4K && !No4K && (_appHeight ?? _ultraHd) > _fullHd ? _ultraHd : _fullHd,
    };

    private static CameraLens LensOf(CameraSettings settings) => settings.Facing == CameraFacing.Front ? CameraLens.Front : settings.Zoom is > 0 and < 1 ? CameraLens.UltraWide : CameraLens.Wide;

    // A change on the Camera page goes to the phone while the camera runs.
    private async Task OnSettingsChangedAsync(AppSettings current)
    {
        // A change that came from the phone is not sent back to it.
        if (_adopting)
        {
            return;
        }

        // Another lens starts without zoom, and the front one has no light.
        if (_sent is { } sent && LensOf(sent) != current.CameraLens)
        {
            // Another lens may have it.
            No4K = false;
            _zoom = 1;
            Light &= current.CameraLens != CameraLens.Front;
        }

        await SendChangeAsync();
    }

    // A slider moves faster than the phone needs to know: one message at a time, the last value always goes.
    private async Task SendChangeAsync()
    {
        // Every setting of Fenpo comes by here; only one of the camera starts the wait for the phone's answer.
        if (!ToWire(_settings.Current).Equals(_sent))
        {
            _changedAt = DateTimeOffset.Now;
        }

        if (_sendingChange)
        {
            return;
        }

        _sendingChange = true;

        try
        {
            while (State is CameraState.Starting or CameraState.Streaming or CameraState.WaitingForTap && ToWire(_settings.Current) is { } wanted && !wanted.Equals(_sent))
            {
                _sent = wanted;
                await SendAsync(new Envelope { CameraSettings = new CameraSettingsChange { Settings = wanted } });
                await Task.Delay(_changeInterval);
            }
        }
        finally
        {
            _sendingChange = false;
        }
    }

    private void OnMessage(ChannelMessage message)
    {
        if (message.Envelope.BodyCase is not (Envelope.BodyOneofCase.CameraStatus or Envelope.BodyOneofCase.CameraSettings or Envelope.BodyOneofCase.CameraStop) || !Takes(message.Device))
        {
            return;
        }

        switch (message.Envelope.BodyCase)
        {
            case Envelope.BodyOneofCase.CameraStatus:
                var status = message.Envelope.CameraStatus;
                _streamId = string.IsNullOrEmpty(status.StreamId) ? _streamId : status.StreamId;
                Video = status.Video ?? Video;
                _logger.LogInformation("Camera status {State} ({Width}x{Height}) {Reason}", status.State, status.Video?.Width, status.Video?.Height, status.Reason);

                HasLight = status.LightAvailable;

                // 0 is a phone that does not say, or has not looked yet.
                No4K = status.MaxPictureHeight is > 0 and < _ultraHd;
                MaxZoom = Math.Clamp(status.MaxZoom > 0 ? status.MaxZoom : status.ZoomPresets.DefaultIfEmpty(1).Max(), 1, _largestZoom);

                if (status.Settings is { } applied)
                {
                    Adopt(applied);
                }

                SetState(status.State);
                break;
            case Envelope.BodyOneofCase.CameraSettings:
                // Changed on the phone's screen: the Camera page follows.
                Adopt(message.Envelope.CameraSettings.Settings);
                Changed?.Invoke(this, EventArgs.Empty);
                break;
            case Envelope.BodyOneofCase.CameraStop:
                SetState(CameraState.Stopped);
                break;
        }
    }

    private void Adopt(CameraSettings applied)
    {
        // The answer to an earlier step of the slider must not pull it back. The last one counts once the slider rests:
        // the phone may have refused, or something was changed there.
        if (IsSettling)
        {
            var waits = _unsettled is not null;
            _unsettled = applied;

            if (!waits)
            {
                _ = AdoptLaterAsync();
            }

            return;
        }

        _unsettled = null;

        _zoom = Math.Max(1, applied.Zoom);
        Light = applied.Light;
        _adopting = true;

        try
        {
            _settings.Update(s => s with { CameraLens = LensOf(applied) });
        }
        finally
        {
            _adopting = false;
        }

        // What the phone applied, in the PC's own terms, so the next real change is compared against it.
        _sent = ToWire(_settings.Current);
    }

    private bool IsSettling => _sendingChange || DateTimeOffset.Now - _changedAt < _settles;

    private async Task AdoptLaterAsync()
    {
        while (IsSettling)
        {
            await Task.Delay(_changeInterval);
        }

        if (_unsettled is { } last)
        {
            Adopt(last);
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    private void SetState(CameraState state)
    {
        State = state;
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
