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
/// Locks Windows when the phone its user carries leaves (DECISIONS #29): advertisement RSSI and the link state feed the
/// <see cref="ProximityDetector"/>; one lock per away period, only while the setting is on.
/// </summary>
public sealed class ProximityLockService(
    AdvertisementRssiMonitor monitor,
    IphoneLink link,
    PhoneChannel channel,
    ISettingsStore settings,
    ConnectionSwitch connection,
    ILogger<ProximityLockService> logger) : BackgroundService
{
    private readonly AdvertisementRssiMonitor _monitor = monitor;
    private readonly IphoneLink _link = link;
    private readonly PhoneChannel _channel = channel;
    private readonly ISettingsStore _settings = settings;
    private readonly ILogger<ProximityLockService> _logger = logger;
    private readonly ConnectionSwitch _connection = connection;
    private readonly ProximityDetector _detector = new();
    private readonly Lock _lock = new();
    private volatile KnownPhone? _carried;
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
    /// Says whether leaving with the phone would lock the PC, or what is in the way.
    /// </summary>
    /// <param name="bluetooth">Bluetooth on the PC.</param>
    /// <returns>The first thing in the way.</returns>
    public ProximityReadiness Check(BluetoothState bluetooth)
    {
        var carried = _channel.Carried;
        var onBluetooth = carried is not null && (carried.Linked ? IphoneConnected(carried) : _channel.OnBluetooth(carried.Id));
        return ProximityCheck.Read(carried?.Status ?? PhoneStatus.Unknown, bluetooth is not (BluetoothState.Off or BluetoothState.NoAdapter), onBluetooth, _detector.AverageDbm is not null);
    }

    /// <inheritdoc/>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _carried = _channel.Carried;
        ApplySettings(_settings.Current);
        _settings.Changed += (_, current) =>
        {
            ApplySettings(current);
            Follow();
        };
        // A phone the user disconnected is not away.
        _connection.Changed += (_, _) => ApplySettings(_settings.Current);
        // The iPhone's signal comes from its advertisements; an Android phone measures the PC on the BLE link instead.
        _monitor.Sample += (_, sample) => Locked(() =>
        {
            if (_measuring && _carried?.Linked == true)
            {
                _detector.AddSample(sample.At, sample.Rssi);
            }
        });
        _channel.AndroidRssi += (_, measured) => Locked(() =>
        {
            if (_measuring && _carried?.Id == measured.DeviceId)
            {
                _detector.AddSample(DateTimeOffset.Now, measured.Dbm);
            }
        });
        _link.ConnectionChanged += (_, _) => Follow();
        _channel.Changed += (_, _) => Follow();
        _channel.PhonesChanged += (_, _) => Follow();
        Follow();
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
    private bool IphoneConnected(KnownPhone iphone) => _link.IsConnected || _channel.OnBluetooth(iphone.Id);

    private void Follow()
    {
        // Until the user picks one it is the phone there was when this was first looked at, whichever is paired later.
        if (_settings.Current.CarriedPhone is null && _channel.ShownId is { } shown)
        {
            _settings.Update(s => s with { CarriedPhone = shown });
        }

        Locked(FollowCarried);
    }

    private void FollowCarried()
    {
        var carried = _channel.Carried;

        // Another phone was picked: where the one before was says nothing about it.
        if (carried?.Id != _carried?.Id)
        {
            _detector.Reset();
        }

        _carried = carried;
        _detector.SetConnected(carried is not null && (carried.Linked ? IphoneConnected(carried) : carried.Status.AppConnected), DateTimeOffset.Now);
    }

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
