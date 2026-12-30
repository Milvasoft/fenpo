using Fenpo.Bluetooth.Gatt;
using Microsoft.Extensions.Logging;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.GenericAttributeProfile;

namespace Fenpo.Bluetooth.Link;

/// <summary>
/// A set of discovered GATT services, valid until <see cref="IphoneLink.ServicesLost"/>.
/// </summary>
/// <param name="Generation">Increases with every discovery; ANCS uids are only unique within one generation.</param>
/// <param name="Services">Services by UUID.</param>
/// <param name="Complete">Whether the phone was still connected when they were read, so that none is missing for that.</param>
/// <param name="Encrypted">Whether a protected value could be read, so the link is encrypted for sure.</param>
public sealed record LinkServices(int Generation, IReadOnlyDictionary<Guid, GattDeviceService> Services, bool Complete, bool Encrypted);

/// <summary>
/// Keeps the Bluetooth LE link to the paired iPhone. The iPhone sends Service Changed after every reconnect, which
/// disposes all GATT objects and their subscriptions (S1), so after a reconnect or Service Changed the link waits for the
/// indications to settle, discovers again without the cache and announces fresh services; clients rebuild from there.
/// </summary>
public sealed class IphoneLink(ILogger<IphoneLink> logger) : IAsyncDisposable
{
    private static readonly TimeSpan _settleDelay = TimeSpan.FromSeconds(4);

    // The iPhone sends Service Changed twice per connection, hardly ever more: after the second one there is little left
    // to wait for.
    private static readonly TimeSpan _settledDelay = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan _discoveryRetry = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan _reopenPause = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan _reopenRetry = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan _brokenBondWindow = TimeSpan.FromSeconds(15);
    private const int _brokenBondDiscoveries = 2;

    // Three quick drops each. A phone at the edge of range reached five in two weeks of logs, always with a good bond.
    private const int _dropSeriesBeforeUnstable = 6;

    private readonly ILogger<IphoneLink> _logger = logger;
    private readonly SemaphoreSlim _discoveryGate = new(1, 1);
    private readonly SemaphoreSlim _deviceGate = new(1, 1);
    private readonly Lock _lock = new();
    private readonly List<DateTimeOffset> _shortConnections = [];
    private BluetoothLEDevice? _device;
    private GattSession? _session;
    private CancellationTokenSource? _pendingDiscovery;
    private DateTimeOffset _connectedAt;
    private int _generation;
    private int _serviceChanges;
    private int _dropSeries;
    private volatile string? _openId;
    private bool _reportedConnected;
    private int _unencryptedDiscoveries;
    private bool _wasDisconnected = true;

    /// <summary>
    /// Raised after services were (re)discovered.
    /// </summary>
    public event EventHandler<LinkServices>? ServicesReady;

    /// <summary>
    /// Raised when the current services became invalid (disconnect or Service Changed).
    /// </summary>
    public event EventHandler? ServicesLost;

    /// <summary>
    /// Raised when the link connects or disconnects.
    /// </summary>
    public event EventHandler<bool>? ConnectionChanged;

    /// <summary>
    /// Raised when the phone refuses to encrypt the link with this PC's bond: it has no bond for this PC any more.
    /// Windows stops reconnecting by itself from then on.
    /// </summary>
    public event EventHandler? BrokenBondDetected;

    /// <summary>
    /// Raised when the link connects and drops again within seconds, over and over, without the phone's services being
    /// reached in between (S1). That is how a broken bond looks,
    /// but also how a phone at the edge of Bluetooth range looks (21 October), so the link keeps reconnecting.
    /// </summary>
    public event EventHandler? UnstableLinkDetected;

    /// <summary>
    /// Gets the phone's name.
    /// </summary>
    public string Name => _device?.Name ?? string.Empty;

    /// <summary>
    /// Gets the phone's LE address.
    /// </summary>
    public ulong Address => _device?.BluetoothAddress ?? 0;

    /// <summary>
    /// Gets a value indicating whether the link is up.
    /// </summary>
    public bool IsConnected => _device?.ConnectionStatus == BluetoothConnectionStatus.Connected;

    /// <summary>
    /// Gets the services of the current generation, or null.
    /// </summary>
    public LinkServices? Current { get; private set; }

    /// <summary>
    /// Opens the device and keeps the connection; discovery starts as soon as it is connected.
    /// </summary>
    /// <param name="deviceId">BluetoothLEDevice id of the paired phone.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>False when the device cannot be opened.</returns>
    public async Task<bool> StartAsync(string deviceId, CancellationToken cancellationToken = default)
    {
        await _deviceGate.WaitAsync(cancellationToken);

        try
        {
            if (!await OpenAsync(deviceId, cancellationToken))
            {
                return false;
            }

            _openId = deviceId;
            _reportedConnected = IsConnected;
            return true;
        }
        finally
        {
            _deviceGate.Release();
        }
    }

    /// <summary>
    /// Renews the services on the standing link; clients rebuild from <see cref="ServicesReady"/>.
    /// </summary>
    /// <param name="reason">Why, for the log.</param>
    public void Rediscover(string reason)
    {
        if (!IsConnected)
        {
            return;
        }

        _logger.LogInformation("Renewing the services of {Name}: {Reason}", Name, reason);
        var old = Current;
        Invalidate();
        DisposeServices(old);
        ScheduleDiscovery(reason, _settledDelay);
    }

    /// <summary>
    /// Lets go of the phone and opens it again, as after a reconnect. Keeps trying until it is open or the link is
    /// stopped.
    /// </summary>
    /// <param name="reason">Why, for the log.</param>
    /// <returns>A task that completes when the phone is open again.</returns>
    public async Task ReopenAsync(string reason)
    {
        if (_openId is not { } deviceId)
        {
            return;
        }

        _logger.LogInformation("Opening {Name} again: {Reason}", Name, reason);
        var closed = false;

        while (_openId == deviceId)
        {
            await _deviceGate.WaitAsync();

            try
            {
                // Stopped, or another phone is used, while waiting.
                if (_openId != deviceId)
                {
                    return;
                }

                if (!closed)
                {
                    var old = Current;
                    Invalidate();
                    DisposeServices(old);
                    Close();
                    closed = true;
                    await Task.Delay(_reopenPause);
                }

                if (await OpenAsync(deviceId, CancellationToken.None))
                {
                    // The link can come or go while nobody listens to the device.
                    ReportConnection(IsConnected);
                    return;
                }
            }
            catch (Exception exception) when (exception is System.Runtime.InteropServices.COMException or ObjectDisposedException)
            {
                _logger.LogWarning(exception, "Opening the phone again failed");
                Close();
            }
            finally
            {
                _deviceGate.Release();
            }

            await Task.Delay(_reopenRetry);
        }
    }

    private async Task<bool> OpenAsync(string deviceId, CancellationToken cancellationToken)
    {
        _device = await BluetoothLEDevice.FromIdAsync(deviceId).AsTask(cancellationToken);

        if (_device is null)
        {
            _logger.LogWarning("BluetoothLEDevice.FromIdAsync returned null for {DeviceId}", deviceId);
            return false;
        }

        _device.ConnectionStatusChanged += OnConnectionStatusChanged;
        _device.GattServicesChanged += OnGattServicesChanged;

        // MaintainConnection makes Windows reconnect by itself when the phone comes back (S1: within a second).
        _session = await GattSession.FromDeviceIdAsync(_device.BluetoothDeviceId).AsTask(cancellationToken);
        _session.MaintainConnection = true;

        _logger.LogInformation("Opened {Name} ({Address:X12}), status {Status}", _device.Name, _device.BluetoothAddress, _device.ConnectionStatus);
        _wasDisconnected |= !IsConnected;
        ScheduleDiscovery("start", TimeSpan.Zero);
        return true;
    }

    /// <summary>
    /// Lets go of the device, for example when it turned out not to be an iPhone; listeners see the services and the
    /// connection go away.
    /// </summary>
    /// <returns>A task that completes when stopped.</returns>
    public async Task StopAsync()
    {
        await DisposeAsync();
        ServicesLost?.Invoke(this, EventArgs.Empty);
        _reportedConnected = false;
        ConnectionChanged?.Invoke(this, false);
    }

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        // First, so a reopening that is under way ends.
        _openId = null;
        await _deviceGate.WaitAsync();

        try
        {
            Close();
        }
        finally
        {
            _deviceGate.Release();
        }
    }

    private void Close()
    {
        lock (_lock)
        {
            _pendingDiscovery?.Cancel();
        }

        Current = null;
        _session?.Dispose();
        _session = null;

        if (_device is { } device)
        {
            device.ConnectionStatusChanged -= OnConnectionStatusChanged;
            device.GattServicesChanged -= OnGattServicesChanged;
            device.Dispose();
            _device = null;
        }
    }

    // Windows keeps a service open, with what it knows about it, until its object is closed.
    private static void DisposeServices(LinkServices? services)
    {
        foreach (var service in services?.Services.Values ?? [])
        {
            service.Dispose();
        }
    }

    private void OnGattServicesChanged(BluetoothLEDevice sender, object args)
    {
        _logger.LogInformation("Service Changed from {Name}", sender.Name);
        Invalidate();
        ScheduleDiscovery("services changed", Interlocked.Increment(ref _serviceChanges) >= 2 ? _settledDelay : _settleDelay);
    }

    private void ReportConnection(bool connected)
    {
        if (_reportedConnected != connected)
        {
            _reportedConnected = connected;
            ConnectionChanged?.Invoke(this, connected);
        }
    }

    private void OnConnectionStatusChanged(BluetoothLEDevice sender, object args)
    {
        var connected = sender.ConnectionStatus == BluetoothConnectionStatus.Connected;
        _logger.LogInformation("{Name}: {Status}", sender.Name, sender.ConnectionStatus);
        _reportedConnected = connected;
        ConnectionChanged?.Invoke(this, connected);

        if (connected)
        {
            _connectedAt = DateTimeOffset.Now;

            if (_wasDisconnected)
            {
                _wasDisconnected = false;
                Interlocked.Exchange(ref _serviceChanges, 0);
                Invalidate();
                ScheduleDiscovery("reconnected", _settleDelay);
            }

            return;
        }

        _wasDisconnected = true;
        TrackShortConnection();
        Invalidate();
    }

    private void TrackShortConnection()
    {
        if (DateTimeOffset.Now - _connectedAt > _brokenBondWindow)
        {
            return;
        }

        lock (_lock)
        {
            _shortConnections.Add(DateTimeOffset.Now);
            _shortConnections.RemoveAll(t => DateTimeOffset.Now - t > TimeSpan.FromMinutes(1));

            if (_shortConnections.Count < 3)
            {
                return;
            }

            _shortConnections.Clear();
        }

        var series = Interlocked.Increment(ref _dropSeries);
        _logger.LogWarning("{Name} keeps dropping right after connecting: out of range, or a broken bond", Name);

        // Fenpo tells its user that the connection is unstable on this; a few drops while walking away must not.
        if (series >= _dropSeriesBeforeUnstable)
        {
            UnstableLinkDetected?.Invoke(this, EventArgs.Empty);
        }
    }

    // A phone without this PC's bond asks its user to pair whenever the link tries to encrypt, for example a phone that
    // was paired with this PC once and forgot it, while it is used with another PC in the same house. Reconnecting would
    // ask again and again, so Windows stops keeping the connection.
    private void ReportBrokenBond(string why)
    {
        _logger.LogWarning("{Name}: {Why}; the bond looks broken, so the link stops reconnecting", Name, why);

        if (_session is { } session)
        {
            session.MaintainConnection = false;
        }

        BrokenBondDetected?.Invoke(this, EventArgs.Empty);
    }

    // Only the phone's own answer counts: an attribute error for missing authentication or encryption. A read that is
    // merely unreachable (the phone walked away mid-read) says nothing about the bond.
    private static bool RefusedEncryption(GattReadResult read)
    {
        return read.Status == GattCommunicationStatus.ProtocolError
            && read.ProtocolError is { } error
            && (error == GattProtocolError.InsufficientAuthentication
                || error == GattProtocolError.InsufficientEncryption
                || error == GattProtocolError.InsufficientEncryptionKeySize);
    }

    private void TrackEncryption(bool failed)
    {
        if (!failed)
        {
            _unencryptedDiscoveries = 0;
            return;
        }

        if (++_unencryptedDiscoveries >= _brokenBondDiscoveries)
        {
            _unencryptedDiscoveries = 0;
            ReportBrokenBond("the link cannot be encrypted");
        }
    }

    private void Invalidate()
    {
        if (Current is null)
        {
            return;
        }

        Current = null;
        ServicesLost?.Invoke(this, EventArgs.Empty);
    }

    private void ScheduleDiscovery(string reason, TimeSpan delay)
    {
        CancellationTokenSource cts;

        lock (_lock)
        {
            _pendingDiscovery?.Cancel();
            _pendingDiscovery = cts = new CancellationTokenSource();
        }

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(delay, cts.Token);
                await DiscoverAsync(reason, cts.Token);
            }
            catch (OperationCanceledException)
            {
                // A newer event scheduled another discovery.
            }
            catch (Exception exception)
            {
                _logger.LogError(exception, "Discovery after {Reason} failed", reason);
            }
        });
    }

    private async Task DiscoverAsync(string reason, CancellationToken cancellationToken)
    {
        await _discoveryGate.WaitAsync(cancellationToken);

        try
        {
            if (_device is null)
            {
                return;
            }

            // ANCS shows up only on an encrypted link; touching the battery level makes Windows encrypt with the bond.
            // When that read fails the phone has no bond for this PC and is showing its user a pairing request; reading
            // again would show another one, so the discovery ends there.
            var unencrypted = false;
            var encrypted = false;

            for (var attempt = 1; attempt <= 3; attempt++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var result = await _device.GetGattServicesAsync(BluetoothCacheMode.Uncached).AsTask(cancellationToken);

                if (result.Status != GattCommunicationStatus.Success)
                {
                    _logger.LogInformation("Discovery ({Reason}) attempt {Attempt}: {Status}", reason, attempt, result.Status);
                    await Task.Delay(TimeSpan.FromSeconds(2), cancellationToken);
                    continue;
                }

                var services = result.Services.GroupBy(s => s.Uuid).ToDictionary(g => g.Key, g => g.First());

                if (!services.ContainsKey(GattUuids.Ancs) && attempt < 3 && services.TryGetValue(GattUuids.Battery, out var battery) && await battery.GetCharacteristicAsync(GattUuids.BatteryLevel) is { } level)
                {
                    var read = await level.ReadValueAsync(BluetoothCacheMode.Uncached).AsTask(cancellationToken);

                    if (!RefusedEncryption(read))
                    {
                        encrypted |= read.Status == GattCommunicationStatus.Success;
                        await Task.Delay(TimeSpan.FromSeconds(2), cancellationToken);
                        continue;
                    }

                    _logger.LogInformation("Discovery ({Reason}): the phone refused to encrypt ({Status} 0x{Error:X2})", reason, read.Status, read.ProtocolError);
                    unencrypted = true;
                }

                var generation = Interlocked.Increment(ref _generation);
                Current = new LinkServices(generation, services, Complete: services.Count > 0 && IsConnected, Encrypted: encrypted && !unencrypted);
                _logger.LogInformation("Discovery ({Reason}) generation {Generation}: {Count} services, ANCS {Ancs}, AMS {Ams}", reason, generation, services.Count, services.ContainsKey(GattUuids.Ancs), services.ContainsKey(GattUuids.Ams));

                if (services.ContainsKey(GattUuids.Ancs))
                {
                    Interlocked.Exchange(ref _dropSeries, 0);
                }

                ServicesReady?.Invoke(this, Current);
                TrackEncryption(unencrypted);
                return;
            }

            // The next event would start over, but a link that stays up sends none.
            if (IsConnected && !cancellationToken.IsCancellationRequested)
            {
                _logger.LogInformation("Discovery ({Reason}) found nothing on a standing link; again in {Delay} s", reason, _discoveryRetry.TotalSeconds);
                ScheduleDiscovery(reason, _discoveryRetry);
            }
        }
        finally
        {
            _discoveryGate.Release();
        }
    }
}
