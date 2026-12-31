using Fenpo.App.Helpers;
using Fenpo.Core.Channel;
using Fenpo.Core.Media;
using Fenpo.Protocol.V1;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Windows.Devices.Enumeration;

namespace Fenpo.App.Services;

/// <summary>
/// The phone as the PC's microphone (protocol/README.md, DECISIONS #82): plays what the phone hears on a virtual cable,
/// whose other end apps pick as their microphone.
/// </summary>
/// <param name="channel">Channel to the phone.</param>
/// <param name="logger">Logger.</param>
public sealed class PhoneMicService(PhoneChannel channel, ILogger<PhoneMicService> logger) : IHostedService
{
    private static readonly TimeSpan _comeWithin = TimeSpan.FromSeconds(60);

    private readonly PhoneChannel _channel = channel;
    private readonly ILogger<PhoneMicService> _logger = logger;
    private readonly Lock _lock = new();
    private string? _phone;
    private string? _streamId;
    private MicBuffer? _sound;
    private CablePlayer? _player;
    private int _asked;

    /// <summary>
    /// Raised from any thread when it begins, ends or a cable comes or goes.
    /// </summary>
    public event EventHandler? Changed;

    /// <summary>
    /// Gets a value indicating whether the phone can be a microphone.
    /// </summary>
    public bool Available => _channel.IsConnected && _channel.Supports(Capability.PhoneMic);

    /// <summary>
    /// Gets a value indicating whether it is wanted or runs.
    /// </summary>
    public bool Active { get; private set; }

    /// <summary>
    /// Gets a value indicating whether the phone's sound arrives.
    /// </summary>
    public bool Running => _streamId is not null;

    /// <summary>
    /// Gets a value indicating whether the user muted it on the phone.
    /// </summary>
    public bool Muted { get; private set; }

    /// <summary>
    /// Gets a value indicating whether the last try did not work.
    /// </summary>
    public bool Failed { get; private set; }

    /// <summary>
    /// Gets the cable; <see langword="null"/> while the PC has none.
    /// </summary>
    public VirtualCable? Cable { get; private set; }

    /// <inheritdoc/>
    public Task StartAsync(CancellationToken cancellationToken)
    {
        _channel.MessageReceived += (sender, message) =>
        {
            if (message.Envelope.BodyCase == Envelope.BodyOneofCase.PhoneMicStatus)
            {
                OnStatus(message);
            }
        };
        _channel.Changed += (sender, e) =>
        {
            if (Active && _phone is { } phone && !_channel.IsPresent(phone))
            {
                End(failed: false);
            }

            Changed?.Invoke(this, EventArgs.Empty);
        };
        _ = LookForCableAsync();
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task StopAsync(CancellationToken cancellationToken) => StopListeningAsync().WaitAsync(TimeSpan.FromSeconds(1), cancellationToken);

    /// <summary>
    /// Asks the phone to listen.
    /// </summary>
    /// <returns>False when it could not be asked.</returns>
    public async Task<bool> ListenAsync()
    {
        if (!Available || _channel.Phone?.DeviceId is not { } phone)
        {
            return false;
        }

        // One phone at a time is the microphone.
        if (_phone != phone)
        {
            await StopListeningAsync();
        }

        await LookForCableAsync();
        int asked;

        lock (_lock)
        {
            asked = ++_asked;
            _phone = phone;
            Active = true;
            Failed = false;
        }

        Changed?.Invoke(this, EventArgs.Empty);

        if (!await _channel.SendOverWifiToAsync(phone, new Envelope { PhoneMicRequest = new PhoneMicRequest { On = true } }))
        {
            End(failed: true);
            return false;
        }

        // Its user may have to say yes first, but not for ever.
        _ = Task.Delay(_comeWithin).ContinueWith(
            _ =>
            {
                if (asked == _asked && Active && !Running)
                {
                    End(failed: true);
                }
            },
            TaskScheduler.Default);
        return true;
    }

    /// <summary>
    /// Ends it from the PC.
    /// </summary>
    /// <returns>A task.</returns>
    public async Task StopListeningAsync()
    {
        if (Active && _phone is { } phone)
        {
            End(failed: false);
            await _channel.SendToAsync(phone, new Envelope { PhoneMicRequest = new PhoneMicRequest() });
        }
    }

    /// <summary>
    /// Looks for a virtual cable, e.g. after the user installed one.
    /// </summary>
    /// <returns>A task.</returns>
    public async Task LookForCableAsync()
    {
        try
        {
            var speakers = await DeviceInformation.FindAllAsync(DeviceClass.AudioRender);
            var microphones = await DeviceInformation.FindAllAsync(DeviceClass.AudioCapture);
            var cable = VirtualCable.Find(Named(speakers), Named(microphones));

            if (cable != Cable)
            {
                _logger.LogInformation("Virtual cable: {Name}", cable?.Speakers.Name ?? "none");
                Cable = cable;
                await MoveToCableAsync();
                Changed?.Invoke(this, EventArgs.Empty);
            }
        }
        catch (Exception exception)
        {
            _logger.LogWarning("The PC's sound devices could not be listed: {Reason}", exception.Message);
        }

        static List<SoundDevice> Named(DeviceInformationCollection devices) => [.. devices.Where(d => d.IsEnabled).Select(d => new SoundDevice(VirtualCable.EndpointId(d.Id), d.Name))];
    }

    /// <summary>
    /// Plays a connection the phone opened, until it ends.
    /// </summary>
    /// <param name="device">The phone.</param>
    /// <param name="feed">Its packets.</param>
    /// <returns>False when nobody waits for it.</returns>
    public bool Accept(PairedAppDevice device, MediaFeed feed)
    {
        // A phone may begin by itself, but not while another one is the microphone. What cannot be played is not taken.
        if ((_phone is { } phone && phone != device.DeviceId) || feed.Open.AudioSampleRate is not (0 or MicBuffer.Rate) || feed.Open.AudioChannels > 1)
        {
            _logger.LogInformation("A microphone that cannot be taken was closed: {Rate} Hz, {Channels} channels", feed.Open.AudioSampleRate, feed.Open.AudioChannels);
            return false;
        }

        var sound = new MicBuffer();
        CablePlayer? before;

        lock (_lock)
        {
            before = _player;
            _phone = device.DeviceId;
            _streamId = feed.Open.StreamId;
            _sound = sound;
            _player = Cable is { } cable ? new CablePlayer(cable.Speakers.Id, sound, _logger) : null;
            Active = true;
            Failed = false;
        }

        before?.Dispose();
        _ = FillAsync(feed, sound);
        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    /// <summary>
    /// Says that the phone's connection closed.
    /// </summary>
    /// <param name="streamId">Its id.</param>
    public void Ended(string streamId)
    {
        if (_streamId == streamId)
        {
            End(failed: false);
        }
    }

    private static async Task FillAsync(MediaFeed feed, MicBuffer sound)
    {
        await foreach (var packet in feed.Audio.ReadAllAsync())
        {
            sound.Add(packet.Data.Span);
        }
    }

    // A cable came or went while the phone is already listening: play there, and let the phone name it.
    private async Task MoveToCableAsync()
    {
        CablePlayer? before;

        lock (_lock)
        {
            if (_streamId is null || _sound is null)
            {
                return;
            }

            before = _player;
            _player = Cable is { } cable ? new CablePlayer(cable.Speakers.Id, _sound, _logger) : null;
        }

        before?.Dispose();

        if (_phone is { } phone)
        {
            await _channel.SendOverWifiToAsync(phone, new Envelope { PhoneMicPlace = Place() });
        }
    }

    private PhoneMicPlace Place() => new() { AsMicrophone = Cable is not null, Name = Cable?.Microphone.Name ?? string.Empty };

    private void OnStatus(ChannelMessage message)
    {
        var status = message.Envelope.PhoneMicStatus;

        if (_phone is { } phone && phone != message.Device.DeviceId)
        {
            // Another phone is the microphone already.
            if (status.State == ScreenState.Streaming)
            {
                _ = _channel.ReplyAsync(message, new Envelope { PhoneMicRequest = new PhoneMicRequest() });
            }

            return;
        }

        _logger.LogInformation("The phone's microphone: {State} muted {Muted} {Reason}", status.State, status.Muted, status.Reason);

        switch (status.State)
        {
            case ScreenState.Streaming:
                Active = true;
                _phone = message.Device.DeviceId;
                Muted = status.Muted;
                _ = _channel.ReplyAsync(message, new Envelope { PhoneMicPlace = Place() });
                Changed?.Invoke(this, EventArgs.Empty);
                break;
            case ScreenState.Stopped or ScreenState.Failed when Active:
                End(failed: status.State == ScreenState.Failed);
                break;
        }
    }

    private void End(bool failed)
    {
        CablePlayer? player;

        lock (_lock)
        {
            player = _player;
            _player = null;
            _sound = null;
            _phone = null;
            _streamId = null;
            Active = false;
            Muted = false;
            Failed = failed;
        }

        player?.Dispose();
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
