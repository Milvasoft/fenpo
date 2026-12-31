using System.Collections.Concurrent;
using Fenpo.Core.Media;
using Fenpo.Protocol.V1;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Command = Fenpo.Core.Media.MediaCommand;
using WireCommand = Fenpo.Protocol.V1.MediaCommand;

namespace Fenpo.App.Services;

/// <summary>
/// What the Android phone that is shown plays, from MediaState over the Fenpo channel (CAPABILITY_MEDIA, media.proto), as an
/// <see cref="IMediaSource"/> next to AMS. Commands go back as MediaCommand. What the others play is kept for when they
/// are shown.
/// </summary>
public sealed class AndroidMediaSource(PhoneChannel channel, ILogger<AndroidMediaSource> logger) : IMediaSource, IHostedService
{
    private const uint _volumeStep = 10;

    // Clocks of the phone and the PC may differ; a report far from the PC's clock is taken as "now".
    private static readonly TimeSpan _clockTolerance = TimeSpan.FromSeconds(10);

    private readonly PhoneChannel _channel = channel;
    private readonly ILogger<AndroidMediaSource> _logger = logger;
    private readonly ConcurrentDictionary<string, (NowPlaying Playing, uint Volume)> _players = new();
    private NowPlaying _shown = NowPlaying.Empty;

    /// <inheritdoc/>
    public event EventHandler<NowPlaying>? Changed;

    /// <inheritdoc/>
    public NowPlaying Current => Volatile.Read(ref _shown);

    /// <inheritdoc/>
    public Task StartAsync(CancellationToken cancellationToken)
    {
        _channel.MessageReceived += (sender, message) => OnMessage(message);
        _channel.Changed += (sender, e) =>
        {
            foreach (var phone in _players.Keys.Where(id => !_channel.IsPresent(id)))
            {
                _players.TryRemove(phone, out _);
            }

            Publish();
        };
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <inheritdoc/>
    public async Task<bool> SendAsync(Command command, CancellationToken cancellationToken = default)
    {
        if (_channel.AndroidId is not { } phone)
        {
            return false;
        }

        var volume = _players.GetValueOrDefault(phone).Volume;
        var wire = command switch
        {
            Command.Play => new WireCommand { Action = MediaAction.Play },
            Command.Pause => new WireCommand { Action = MediaAction.Pause },
            Command.TogglePlayPause => new WireCommand { Action = MediaAction.Toggle },
            Command.NextTrack => new WireCommand { Action = MediaAction.Next },
            Command.PreviousTrack => new WireCommand { Action = MediaAction.Previous },
            Command.VolumeUp => new WireCommand { Action = MediaAction.SetVolume, VolumePercent = Math.Min(100, volume + _volumeStep) },
            Command.VolumeDown => new WireCommand { Action = MediaAction.SetVolume, VolumePercent = volume > _volumeStep ? volume - _volumeStep : 0 },
            _ => null,
        };

        if (wire is null)
        {
            return false;
        }

        return await _channel.SendToAsync(phone, new Envelope { MediaCommand = wire }, cancellationToken);
    }

    /// <summary>
    /// Turns a MediaState into what the PC shows.
    /// </summary>
    /// <param name="state">Phone's report.</param>
    /// <param name="now">PC time.</param>
    /// <returns>Now playing.</returns>
    public static NowPlaying ToNowPlaying(MediaState state, DateTimeOffset now)
    {
        if (!state.Active)
        {
            return NowPlaying.Empty;
        }

        var reportedAt = state.PositionAt?.ToDateTimeOffset() ?? now;

        if ((reportedAt - now).Duration() > _clockTolerance)
        {
            reportedAt = now;
        }

        var commands = new HashSet<Command> { Command.Play, Command.Pause, Command.TogglePlayPause, Command.VolumeUp, Command.VolumeDown };

        if (state.CanNext)
        {
            commands.Add(Command.NextTrack);
        }

        if (state.CanPrevious)
        {
            commands.Add(Command.PreviousTrack);
        }

        return new NowPlaying
        {
            PlayerName = state.AppName,
            Title = state.Title,
            Artist = state.Artist,
            Album = state.Album,
            Duration = state.DurationMs > 0 ? TimeSpan.FromMilliseconds(state.DurationMs) : null,
            Elapsed = TimeSpan.FromMilliseconds(state.PositionMs),
            ElapsedAt = reportedAt,
            Rate = state.Playing ? 1 : 0,
            State = state.Playing ? PlaybackState.Playing : PlaybackState.Paused,
            Volume = state.VolumePercent / 100.0,
            SupportedCommands = commands,
        };
    }

    private void OnMessage(ChannelMessage message)
    {
        switch (message.Envelope.BodyCase)
        {
            // The iPhone's player comes through AMS; a MediaState here is only ever Android's.
            case Envelope.BodyOneofCase.MediaState when message.Device.Platform != DevicePlatform.Ios:
                var state = message.Envelope.MediaState;
                _players[message.Device.DeviceId] = (ToNowPlaying(state, DateTimeOffset.Now), state.VolumePercent);
                Publish();
                break;
        }
    }

    private void Publish()
    {
        var nowPlaying = _channel.AndroidId is { } phone && _players.TryGetValue(phone, out var player) ? player.Playing : NowPlaying.Empty;
        var previous = Interlocked.Exchange(ref _shown, nowPlaying);

        if (previous == nowPlaying)
        {
            return;
        }

        if (previous.Title != nowPlaying.Title || previous.State != nowPlaying.State)
        {
            _logger.LogInformation("Android media: {Player} {State}, {Length} character title", nowPlaying.PlayerName, nowPlaying.State, nowPlaying.Title.Length);
        }

        Changed?.Invoke(this, nowPlaying);
    }
}
