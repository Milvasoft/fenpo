using Fenpo.Protocol.V1;
using Microsoft.Extensions.Hosting;

namespace Fenpo.App.Services;

/// <summary>
/// The phone's brightness, volumes and ring mode on the PC (protocol/README.md; Android).
/// </summary>
/// <param name="channel">Channel to the phone.</param>
public sealed class PhoneSettingsService(PhoneChannel channel) : IHostedService
{
    private static readonly TimeSpan _together = TimeSpan.FromMilliseconds(80);

    private readonly PhoneChannel _channel = channel;
    private readonly Lock _lock = new();
    private PhoneSettingsChange? _waiting;

    /// <summary>
    /// Raised when the phone told something new or went away.
    /// </summary>
    public event EventHandler? Changed;

    /// <summary>
    /// Gets what the phone last told, or null while it cannot be set from here.
    /// </summary>
    public PhoneSettings? Current { get; private set; }

    /// <inheritdoc/>
    public Task StartAsync(CancellationToken cancellationToken)
    {
        _channel.MessageReceived += (sender, message) =>
        {
            if (message.Envelope.BodyCase == Envelope.BodyOneofCase.PhoneSettings && _channel.Phone?.DeviceId == message.Device.DeviceId)
            {
                Current = message.Envelope.PhoneSettings;
                Changed?.Invoke(this, EventArgs.Empty);
            }
        };
        _channel.Changed += (sender, e) =>
        {
            if (Current is not null && !(_channel.IsConnected && _channel.Supports(Capability.PhoneSettings)))
            {
                Current = null;
                Changed?.Invoke(this, EventArgs.Empty);
            }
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
        lock (_lock)
        {
            if (_waiting is not null)
            {
                _waiting.MergeFrom(change);
                return;
            }

            _waiting = change;
        }

        _ = SendAsync();
    }

    private async Task SendAsync()
    {
        await Task.Delay(_together);
        PhoneSettingsChange? change;

        lock (_lock)
        {
            change = _waiting;
            _waiting = null;
        }

        await _channel.SendAsync(new Envelope { PhoneSettingsChange = change });
    }
}
