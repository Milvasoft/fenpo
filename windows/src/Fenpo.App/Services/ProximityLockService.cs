using Fenpo.Bluetooth.Link;
using Fenpo.Bluetooth.Proximity;
using Fenpo.Core.Channel;
using Fenpo.Core.Devices;
using Fenpo.Core.Proximity;
using Fenpo.Core.Settings;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Fenpo.App.Services;

/// <summary>
/// Locks Windows when the phone leaves (DECISIONS #29): advertisement RSSI and the link state feed the
/// <see cref="ProximityDetector"/>; one lock per away period, only while the setting is on.
/// </summary>
public sealed class ProximityLockService(
    AdvertisementRssiMonitor monitor,
    IphoneLink link,
    PhoneChannel channel,
    IPhoneStatusSource status,
    ISettingsStore settings,
    ConnectionSwitch connection,
    ILogger<ProximityLockService> logger) : BackgroundService
{
    private readonly AdvertisementRssiMonitor _monitor = monitor;
    private readonly IphoneLink _link = link;
    private readonly PhoneChannel _channel = channel;
    private readonly IPhoneStatusSource _status = status;
    private readonly ISettingsStore _settings = settings;
    private readonly ILogger<ProximityLockService> _logger = logger;
    private readonly ConnectionSwitch _connection = connection;
    private readonly ProximityDetector _detector = new();
    private readonly Lock _lock = new();
    private bool _measuring;

    /// <summary>
    /// Raised when the phone's proximity state changes.
    /// </summary>
    public event EventHandler<ProximityState>? StateChanged;

    /// <summary>
    /// Gets the current state.
    /// </summary>
    public ProximityState State => _detector.State;

    /// <summary>
    /// Says whether leaving with the phone in use would lock the PC, or what is in the way.
    /// </summary>
    /// <param name="bluetooth">Bluetooth on the PC.</param>
    /// <returns>The first thing in the way.</returns>
    public ProximityReadiness Check(BluetoothState bluetooth)
    {
        var onBluetooth = _status.Active == PhoneKind.Iphone ? IphoneConnected() : _channel.OnBluetooth(PhoneKind.Android);
        return ProximityCheck.Read(_status.Current, bluetooth is not (BluetoothState.Off or BluetoothState.NoAdapter), onBluetooth, _detector.AverageDbm is not null);
    }

    /// <inheritdoc/>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        ApplySettings(_settings.Current);
        _settings.Changed += (_, current) => ApplySettings(current);
        // A phone the user disconnected is not away.
        _connection.Changed += (_, _) => ApplySettings(_settings.Current);
        // The iPhone's signal comes from its advertisements; an Android phone measures the PC on the BLE link instead.
        _monitor.Sample += (_, sample) => Locked(() =>
        {
            if (_measuring && _status.Active == PhoneKind.Iphone)
            {
                _detector.AddSample(sample.At, sample.Rssi);
            }
        });
        _channel.AndroidRssi += (_, rssi) => Locked(() =>
        {
            if (_measuring && _status.Active == PhoneKind.Android)
            {
                _detector.AddSample(DateTimeOffset.Now, rssi);
            }
        });
        _link.ConnectionChanged += (_, connected) => Locked(() =>
        {
            if (_status.Active == PhoneKind.Iphone)
            {
                _detector.SetConnected(connected || _channel.OnBluetooth(PhoneKind.Iphone), DateTimeOffset.Now);
            }
        });
        _channel.Changed += (_, _) => Locked(() =>
        {
            if (_status.Active == PhoneKind.Iphone)
            {
                _detector.SetConnected(IphoneConnected(), DateTimeOffset.Now);
            }
        });
        _status.Changed += (_, current) => Locked(() =>
        {
            if (_status.Active == PhoneKind.Android)
            {
                _detector.SetConnected(current.AppConnected, DateTimeOffset.Now);
            }
        });
        _status.ActiveChanged += (_, kind) => Locked(() => _detector.SetConnected(kind == PhoneKind.Iphone ? IphoneConnected() : _status.Current.AppConnected, DateTimeOffset.Now));
        _detector.StateChanged += (_, state) =>
        {
            _logger.LogInformation("Proximity {State} (average {Average:F0} dBm)", state, _detector.AverageDbm);
            StateChanged?.Invoke(this, state);
        };
        _detector.LockRequested += (_, _) => LockIfEnabled();
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));

        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            Locked(() =>
            {
                if (_measuring)
                {
                    _detector.Tick(DateTimeOffset.Now);
                }
            });
        }
    }

    // The service link flaps at times while Fenpo on the iPhone stays on its Bluetooth channel; either is in Bluetooth
    // range, so either proves the phone is around. Fenpo connected over Wi‑Fi only does not: that reaches the whole
    // network.
    private bool IphoneConnected() => _link.IsConnected || _channel.OnBluetooth(PhoneKind.Iphone);

    private void ApplySettings(AppSettings current) => Locked(() =>
    {
        _detector.ThresholdDbm = current.ProximityThresholdDbm;
        _detector.Delay = TimeSpan.FromSeconds(current.ProximityDelaySeconds);

        var measure = current.ProximityLock && !_connection.IsOff;

        if (measure == _measuring)
        {
            return;
        }

        // Scanning wakes Fenpo for every Bluetooth device around, so it only runs while the lock is on.
        _measuring = measure;

        if (_measuring)
        {
            _detector.Reset();
            _monitor.Start();
        }
        else
        {
            _monitor.Stop();
        }
    });

    private void LockIfEnabled()
    {
        if (!_settings.Current.ProximityLock || _connection.IsOff)
        {
            return;
        }

        _logger.LogInformation("Phone stayed away for {Delay} s, locking", _settings.Current.ProximityDelaySeconds);

        if (!NativeMethods.LockWorkStation())
        {
            _logger.LogWarning("LockWorkStation failed");
        }
    }

    private void Locked(Action action)
    {
        lock (_lock)
        {
            action();
        }
    }
}
