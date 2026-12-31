using System.Collections.Concurrent;
using Fenpo.Protocol.V1;
using Microsoft.Extensions.Hosting;

namespace Fenpo.App.Services;

/// <summary>
/// The brightness, volumes and ring mode of the phone that is shown, on the PC (protocol/README.md; Android).
/// </summary>
/// <param name="channel">Channel to the phones.</param>
public sealed class PhoneSettingsService(PhoneChannel channel) : IHostedService
{
    private static readonly TimeSpan _together = TimeSpan.FromMilliseconds(80);

    private readonly PhoneChannel _channel = channel;
    private readonly Lock _lock = new();
    private readonly ConcurrentDictionary<string, PhoneSettings> _told = new();
    private (string Phone, PhoneSettingsChange Change)? _waiting;
    private PhoneSettings? _shown;

    /// <summary>
    /// Raised when the phone told something new or went away.
    /// </summary>
    public event EventHandler? Changed;

    /// <summary>
    /// Gets what the phone last told, or null while it cannot be set from here.
    /// </summary>
    public PhoneSettings? Current => _channel.Phone is { } phone && _channel.Supports(Capability.PhoneSettings) ? _told.GetValueOrDefault(phone.DeviceId) : null;

    /// <inheritdoc/>
    public Task StartAsync(CancellationToken cancellationToken)
    {
        _channel.MessageReceived += (sender, message) =>
        {
            if (message.Envelope.BodyCase == Envelope.BodyOneofCase.PhoneSettings)
            {
                _told[message.Device.DeviceId] = message.Envelope.PhoneSettings;
                Look();
            }
        };
        _channel.Changed += (sender, e) =>
        {
            foreach (var phone in _told.Keys.Where(id => !_channel.IsPresent(id)))
            {
                _told.TryRemove(phone, out _);
            }

            Look();
        };
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>
    /// Sets something on the phone. A slider that is being dragged sends its last place only, a few times a second.
    /// </summary>
    /// <param name="change">What to set.</param>
    public void Set(PhoneSettingsChange change)
    {
        if (_channel.Phone?.DeviceId is not { } phone)
        {
            return;
        }

        lock (_lock)
        {
            if (_waiting is { } waiting && waiting.Phone == phone)
            {
                waiting.Change.MergeFrom(change);
                return;
            }

            _waiting = (phone, change);
        }

        _ = SendAsync();
    }

    private void Look()
    {
        var now = Current;

        if (!ReferenceEquals(Interlocked.Exchange(ref _shown, now), now))
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    private async Task SendAsync()
    {
        await Task.Delay(_together);
        (string Phone, PhoneSettingsChange Change)? waiting;

        lock (_lock)
        {
            waiting = _waiting;
            _waiting = null;
        }

        if (waiting is var (phone, change))
        {
            await _channel.SendToAsync(phone, new Envelope { PhoneSettingsChange = change });
        }
    }
}
