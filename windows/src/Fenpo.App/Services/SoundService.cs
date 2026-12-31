using System.Threading.Channels;
using Fenpo.App.Helpers;
using Fenpo.Core.Channel;
using Fenpo.Core.Media;
using Fenpo.Core.Settings;
using Fenpo.Protocol.V1;
using Google.Protobuf;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Fenpo.App.Services;

/// <summary>
/// Where sound goes on its own, without a picture.
/// </summary>
public enum SoundDirection
{
    /// <summary>Nowhere.</summary>
    None,

    /// <summary>The PC's sound plays on the phone.</summary>
    ToPhone,

    /// <summary>The phone's sound plays on the PC.</summary>
    ToPc,
}

/// <summary>
/// The PC's sound on a phone and a phone's sound on the PC (protocol/README.md, Sound). One at a time, with one phone:
/// another one that asks for the PC's sound takes it over.
/// </summary>
/// <param name="channel">Channel to the phone.</param>
/// <param name="settings">Settings.</param>
/// <param name="logger">Logger.</param>
public sealed class SoundService(PhoneChannel channel, ISettingsStore settings, ILogger<SoundService> logger) : IHostedService
{
    private static readonly TimeSpan _openWithin = TimeSpan.FromSeconds(10);

    // About 200 ms: when the network holds the sound up, the oldest goes, so it does not play later and later.
    private const int _mostWaiting = 10;

    private readonly PhoneChannel _channel = channel;
    private readonly ISettingsStore _settings = settings;
    private readonly ILogger<SoundService> _logger = logger;
    private readonly Lock _lock = new();
    private string? _phone;
    private string? _streamId;
    private CancellationTokenSource? _stop;
    private LivePcmPlayer? _player;

    /// <summary>
    /// Raised when sound starts, runs or ends.
    /// </summary>
    public event EventHandler? Changed;

    /// <summary>
    /// Gets where sound goes now, also while it is only being started.
    /// </summary>
    public SoundDirection Direction { get; private set; }

    /// <summary>
    /// Gets a value indicating whether sound arrives already.
    /// </summary>
    public bool Running { get; private set; }

    /// <summary>
    /// Gets a value indicating whether the last start came to nothing.
    /// </summary>
    public bool Failed { get; private set; }

    /// <summary>
    /// Gets a value indicating whether the phone can play the PC's sound.
    /// </summary>
    public bool CanPlayOnPhone => _channel.IsConnected && _channel.Supports(Capability.PcSound);

    /// <summary>
    /// Gets a value indicating whether the phone can send its sound.
    /// </summary>
    public bool CanPlayOnPc => _channel.IsConnected && _channel.Supports(Capability.PhoneSound);

    /// <inheritdoc/>
    public Task StartAsync(CancellationToken cancellationToken)
    {
        // Fenpo ended while the speakers were off for the phone.
        TurnSpeakersOn();
        _channel.MessageReceived += (sender, message) => _ = OnMessageAsync(message);
        _channel.Changed += (sender, e) =>
        {
            if (_phone is { } phone && !_channel.IsPresent(phone))
            {
                End(failed: false);
            }

            Changed?.Invoke(this, EventArgs.Empty);
        };
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task StopAsync(CancellationToken cancellationToken) => StopSoundAsync().WaitAsync(TimeSpan.FromSeconds(1), cancellationToken);

    /// <summary>
    /// Plays the PC's sound on the phone.
    /// </summary>
    /// <returns>False when the phone could not be told.</returns>
    public async Task<bool> PlayOnPhoneAsync()
    {
        if (!CanPlayOnPhone || _channel.Phone?.DeviceId is not { } phone)
        {
            return false;
        }

        await StopSoundAsync();
        var id = Begin(SoundDirection.ToPhone, phone, Guid.NewGuid().ToString());
        var sent = await _channel.SendOverWifiToAsync(phone, new Envelope { PcSound = new PcSound { On = true, StreamId = id } });
        AfterAsking(id, sent);
        return sent;
    }

    /// <summary>
    /// Asks the phone for its sound; its user is asked there.
    /// </summary>
    /// <returns>False when the phone could not be told.</returns>
    public async Task<bool> PlayOnPcAsync()
    {
        if (!CanPlayOnPc || _channel.Phone?.DeviceId is not { } phone)
        {
            return false;
        }

        await StopSoundAsync();

        // The phone chooses the id; until then any answer is for this.
        Begin(SoundDirection.ToPc, phone, null);
        var sent = await _channel.SendOverWifiToAsync(phone, new Envelope { PhoneSoundRequest = new PhoneSoundRequest { On = true, Accepted = new AcceptedFormats { Audio = { AudioCodec.PcmS16Le } } } });
        _logger.LogInformation("The phone's sound asked: {Sent}", sent);

        if (!sent)
        {
            End(failed: true);
        }

        return sent;
    }

    /// <summary>
    /// Ends either.
    /// </summary>
    /// <returns>A task.</returns>
    public async Task StopSoundAsync()
    {
        var direction = Direction;

        if (direction == SoundDirection.None || _phone is not { } phone)
        {
            return;
        }

        End(failed: false);
        await _channel.SendToAsync(phone, direction == SoundDirection.ToPhone
            ? new Envelope { PcSound = new PcSound() }
            : new Envelope { PhoneSoundRequest = new PhoneSoundRequest() });
    }

    /// <summary>
    /// Writes the PC's sound on a connection the phone opened, until either side ends it.
    /// </summary>
    /// <param name="open">First frame.</param>
    /// <param name="connection">Connection.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that ends with the sound.</returns>
    public async Task ServeAsync(MediaStreamOpen open, MediaConnection connection, CancellationToken cancellationToken)
    {
        CancellationTokenSource stop;

        lock (_lock)
        {
            if (Direction != SoundDirection.ToPhone || Running || open.StreamId != _streamId || _stop is null)
            {
                _logger.LogInformation("A connection for the PC's sound that nobody waits for was closed");
                return;
            }

            stop = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token, cancellationToken);
            Running = true;
        }

        var waiting = Channel.CreateBounded<PcmPacket>(new BoundedChannelOptions(_mostWaiting) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true });

        try
        {
            using var capture = new PcSoundCapture(packet => waiting.Writer.TryWrite(packet), _logger);

            if (_settings.Current.QuietWhileOnPhone && SystemVolume.Mute() is { } muted)
            {
                _settings.Update(s => s with { MutedSpeakers = muted });
            }

            Changed?.Invoke(this, EventArgs.Empty);

            // The phone writes nothing here; the end of its side is the only way to notice that it is gone while the PC is quiet.
            var gone = EndWithAsync(connection, stop);

            await foreach (var packet in waiting.Reader.ReadAllAsync(stop.Token))
            {
                await connection.WriteAsync(new StreamPacket { Track = StreamTrack.Audio, PtsUs = packet.TimeUs, Data = UnsafeByteOperations.UnsafeWrap(packet.Data) }, stop.Token);
            }

            await gone;
        }
        catch (Exception exception) when (exception is IOException or OperationCanceledException or ObjectDisposedException)
        {
            _logger.LogInformation("The PC's sound on the phone ended: {Reason}", exception.Message);
        }
        finally
        {
            stop.Dispose();
            EndOf(open.StreamId);
        }
    }

    /// <summary>
    /// Plays a connection with the phone's sound.
    /// </summary>
    /// <param name="device">The phone.</param>
    /// <param name="feed">What arrives on it.</param>
    /// <returns>False when nobody asked for it.</returns>
    public bool Accept(PairedAppDevice device, MediaFeed feed)
    {
        lock (_lock)
        {
            if (Direction != SoundDirection.ToPc || _phone != device.DeviceId || Running || (_streamId is not null && _streamId != feed.Open.StreamId))
            {
                return false;
            }

            _streamId = feed.Open.StreamId;
            Running = true;
            _player = new LivePcmPlayer(feed.Audio, feed.Open.AudioSampleRate, feed.Open.AudioChannels, _logger);
            _player.Player.CommandManager.IsEnabled = false;
        }

        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    /// <summary>
    /// Says that the phone's connection closed.
    /// </summary>
    /// <param name="streamId">Its id.</param>
    public void PhoneSoundEnded(string streamId) => EndOf(streamId);

    private static async Task EndWithAsync(MediaConnection connection, CancellationTokenSource stop)
    {
        await connection.WatchAsync(stop.Token);
        await stop.CancelAsync();
    }

    private string Begin(SoundDirection direction, string phone, string? id)
    {
        lock (_lock)
        {
            _stop = new CancellationTokenSource();
            _streamId = id;
            _phone = phone;
            Direction = direction;
            Running = false;
            Failed = false;
        }

        Changed?.Invoke(this, EventArgs.Empty);
        return id ?? string.Empty;
    }

    // The phone opens the connection within 10 seconds, or it does not come.
    private void AfterAsking(string id, bool sent)
    {
        _logger.LogInformation("The PC's sound offered to the phone: {Sent}", sent);

        if (!sent)
        {
            End(failed: true);
            return;
        }

        _ = Task.Delay(_openWithin).ContinueWith(
            _ =>
            {
                if (_streamId == id && !Running)
                {
                    _logger.LogInformation("The phone did not come for the PC's sound");
                    End(failed: true);
                }
            },
            TaskScheduler.Default);
    }

    private void EndOf(string streamId)
    {
        if (_streamId == streamId)
        {
            End(failed: false);
        }
    }

    private void End(bool failed)
    {
        LivePcmPlayer? player;

        lock (_lock)
        {
            if (Direction == SoundDirection.None)
            {
                return;
            }

            _stop?.Cancel();
            _stop = null;
            _streamId = null;
            _phone = null;
            player = _player;
            _player = null;
            Direction = SoundDirection.None;
            Running = false;
            Failed = failed;
        }

        player?.Dispose();
        TurnSpeakersOn();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void TurnSpeakersOn()
    {
        if (_settings.Current.MutedSpeakers is { } muted)
        {
            SystemVolume.Unmute(muted);
            _settings.Update(s => s with { MutedSpeakers = null });
        }
    }

    private async Task OnMessageAsync(ChannelMessage message)
    {
        switch (message.Envelope.BodyCase)
        {
            case Envelope.BodyOneofCase.PcSoundRequest when message.Envelope.PcSoundRequest.On:
                await StopSoundAsync();
                var id = Begin(SoundDirection.ToPhone, message.Device.DeviceId, Guid.NewGuid().ToString());
                AfterAsking(id, await _channel.ReplyAsync(message, new Envelope { PcSound = new PcSound { On = true, StreamId = id } }));
                break;
            case Envelope.BodyOneofCase.PcSoundRequest:
                if (Direction == SoundDirection.ToPhone && _phone == message.Device.DeviceId)
                {
                    End(failed: false);
                }

                await _channel.ReplyAsync(message, new Envelope { PcSound = new PcSound() });
                break;
            case Envelope.BodyOneofCase.PhoneSoundStatus when Direction == SoundDirection.ToPc && _phone == message.Device.DeviceId:
                var status = message.Envelope.PhoneSoundStatus;
                _logger.LogInformation("The phone's sound: {State} {Reason}", status.State, status.Reason);

                if (status.State == ScreenState.Streaming && status.StreamId.Length > 0)
                {
                    lock (_lock)
                    {
                        _streamId ??= status.StreamId;
                    }
                }
                else if (status.State is ScreenState.Stopped or ScreenState.Failed)
                {
                    End(failed: status.State == ScreenState.Failed);
                }

                break;
        }
    }
}
