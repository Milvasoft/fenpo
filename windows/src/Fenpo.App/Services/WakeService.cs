using Fenpo.Bluetooth;
using Fenpo.Transport;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Windows.System.Power;

namespace Fenpo.App.Services;

/// <summary>
/// Puts the connections right after the PC slept: the Fenpo Bluetooth service and the link to the iPhone are made again,
/// and every Wi‑Fi session has to answer or is closed. A phone that comes back says Hello on the new Bluetooth channel
/// and gets the PC's current addresses with it (<see cref="PhoneChannel"/>).
/// </summary>
public sealed class WakeService(BluetoothHostedService bluetooth, ControlServer wifi, LanWatcher network, ILogger<WakeService> logger) : IHostedService
{
    // Windows reports a wake twice, once by itself and once more when the user is there.
    private static readonly TimeSpan _sameWake = TimeSpan.FromSeconds(20);

    private readonly BluetoothHostedService _bluetooth = bluetooth;
    private readonly ControlServer _wifi = wifi;
    private readonly LanWatcher _network = network;
    private readonly ILogger<WakeService> _logger = logger;
    private readonly Lock _lock = new();
    private DateTimeOffset _lastWake;

    /// <inheritdoc/>
    public Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            PowerManager.SystemSuspendStatusChanged += OnSuspendStatusChanged;
        }
        catch (Exception exception) when (exception is System.Runtime.InteropServices.COMException or InvalidOperationException)
        {
            // Sessions still time out and Bluetooth off and on is still seen; only the quick recovery is missing.
            _logger.LogWarning(exception, "Fenpo is not told when the PC wakes up");
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task StopAsync(CancellationToken cancellationToken)
    {
        PowerManager.SystemSuspendStatusChanged -= OnSuspendStatusChanged;
        return Task.CompletedTask;
    }

    private void OnSuspendStatusChanged(object? sender, object args)
    {
        var status = PowerManager.SystemSuspendStatus;

        if (status is not (SystemSuspendStatus.AutoResume or SystemSuspendStatus.ManualResume))
        {
            return;
        }

        lock (_lock)
        {
            if (DateTimeOffset.UtcNow - _lastWake < _sameWake)
            {
                return;
            }

            _lastWake = DateTimeOffset.UtcNow;
        }

        _logger.LogInformation("The PC woke up ({Status}); renewing the connections", status);
        _bluetooth.OnWake();
        _wifi.PingAll();
        _network.Renew();
    }
}
