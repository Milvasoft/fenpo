using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading.Channels;
using Fenpo.Bluetooth.Status;
using Fenpo.Core.Channel;
using Fenpo.Core.Devices;
using Fenpo.Core.Network;
using Fenpo.Protocol.V1;
using Microsoft.Extensions.Logging;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Devices.Radios;

namespace Fenpo.Bluetooth.AppChannel;

/// <summary>
/// The PC side of the Fenpo BLE channel (③): the fixed Fenpo GATT service with <c>rx</c> (phone writes) and <c>tx</c>
/// (PC notifies), advertised so the iPhone app finds the PC (S4). Each connected phone gets a
/// <see cref="BleChannelSession"/>.
/// </summary>
public sealed class FenpoGattServer(
    IPairedAppDevices devices,
    IBleCounters counters,
    PcIdentity identity,
    PhoneStatusTracker status,
    IWakeTargets wake,
    ILogger<FenpoGattServer> logger) : IAsyncDisposable
{
    /// <summary>Fenpo service (protocol/README.md).</summary>
    public static readonly Guid ServiceUuid = Guid.Parse("1888047E-C8C5-45CC-AAEA-333A8859E79F");

    /// <summary>Phone to PC.</summary>
    public static readonly Guid RxUuid = Guid.Parse("ECC8D0D1-990A-4B02-A4FC-49FA647E7254");

    /// <summary>PC to phone.</summary>
    public static readonly Guid TxUuid = Guid.Parse("E9EC01E0-8C02-4B8E-902C-4F113E25DFC8");

    private readonly IPairedAppDevices _devices = devices;
    private readonly IBleCounters _counters = counters;
    private readonly PcIdentity _identity = identity;
    private readonly PhoneStatusTracker _status = status;
    private readonly IWakeTargets _wake = wake;
    private readonly ILogger<FenpoGattServer> _logger = logger;
    private static readonly TimeSpan _advertisingCheck = TimeSpan.FromSeconds(30);

    private readonly ConcurrentDictionary<string, Connection> _connections = new();
    private readonly Lock _openLock = new();
    private readonly InOrder _writes = new();
    private readonly GattServiceProviderAdvertisingParameters _advertising = new() { IsConnectable = true, IsDiscoverable = true };
    private Timer? _advertisingWatch;
    private int _stoppedChecks;
    private volatile bool _isHidden;
    private GattServiceProvider? _provider;
    private GattLocalCharacteristic? _rx;
    private GattLocalCharacteristic? _tx;
    private PcStatus _lastPcStatus = new();

    /// <summary>
    /// Raised when the Fenpo app on a phone says Hello over Bluetooth.
    /// </summary>
    public event EventHandler<(PairedAppDevice Device, Hello Hello)>? HelloReceived;

    /// <summary>
    /// Raised when a phone that said Hello leaves the channel (unsubscribed or disconnected).
    /// </summary>
    public event EventHandler<PairedAppDevice>? SessionClosed;

    /// <summary>
    /// Raised with the Bluetooth LE id of a phone that said Hello as Android (it is not an iPhone for the ANCS link).
    /// </summary>
    public event EventHandler<string>? AndroidPhoneSeen;

    /// <summary>
    /// Raised with the Bluetooth LE id of a phone that said Hello as iOS. Its channel is encrypted with the bond, so the
    /// bond works.
    /// </summary>
    public event EventHandler<string>? IphoneSeen;

    /// <summary>
    /// Raised for messages from the phone app that the channel does not answer itself.
    /// </summary>
    public event EventHandler<(PairedAppDevice Device, Envelope Envelope)>? MessageReceived;

    /// <summary>
    /// Gets a value indicating whether the service is up and advertised.
    /// </summary>
    public bool IsRunning => _provider is not null;

    /// <summary>
    /// Gets a value indicating whether phones cannot find this PC although the service is up: the advertisement was
    /// stopped at two checks in a row.
    /// </summary>
    public bool IsHidden => _isHidden;

    /// <summary>
    /// Raised on a background thread when <see cref="IsHidden"/> changed.
    /// </summary>
    public event EventHandler? HiddenChanged;

    /// <summary>
    /// Raised when Windows no longer lets the service be advertised, so it has to be made again.
    /// </summary>
    public event EventHandler? ServiceLost;

    /// <summary>
    /// Publishes the service and starts advertising; possible again after a stop or a failure. Does nothing while it
    /// runs, and nothing when the adapter cannot be a peripheral (S0). Not called from two places at once
    /// (<see cref="ChannelSupervisor"/>).
    /// </summary>
    /// <returns><see cref="BluetoothState.Running"/> when running, otherwise what is in the way.</returns>
    public async Task<BluetoothState> StartAsync()
    {
        if (_provider is not null)
        {
            return BluetoothState.Running;
        }

        if (await AdapterProblemAsync() is { } problem)
        {
            return problem;
        }

        var created = await GattServiceProvider.CreateAsync(ServiceUuid);

        if (created.Error != BluetoothError.Success)
        {
            _logger.LogWarning("Fenpo GATT service could not be created: {Error}", created.Error);
            return BluetoothState.Retrying;
        }

        try
        {
            // Kept from here on, so that a failure further down is taken back too.
            _provider = created.ServiceProvider;

            if (await PublishAsync(_provider))
            {
                return BluetoothState.Running;
            }
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "Publishing the Fenpo GATT service failed");
        }

        await StopAsync();
        return BluetoothState.Retrying;
    }

    /// <summary>
    /// Takes the service down and lets go of everything the start made. Phones on the channel count as gone.
    /// </summary>
    /// <returns>A task that completes when stopped.</returns>
    public Task StopAsync() => Task.Run(() =>
    {
        TakeDown();

        // A service provider cannot be closed: Windows keeps the service until the last reference is gone. Without this
        // a phone could see the old service next to the new one until .NET happens to clean up.
        GC.Collect();
        GC.WaitForPendingFinalizers();
    });

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void TakeDown()
    {
        _status.Changed -= OnPhoneStatusChanged;
        _wake.Changed -= OnWakeTargetsChanged;
        _advertisingWatch?.Dispose();
        _advertisingWatch = null;
        NoteAdvertising(running: true);
        var provider = _provider;
        _provider = null;

        try
        {
            if (provider is not null)
            {
                provider.StopAdvertising();
                provider.AdvertisementStatusChanged -= OnAdvertisementStatusChanged;
            }

            if (_rx is not null)
            {
                _rx.WriteRequested -= OnWriteRequested;
            }

            if (_tx is not null)
            {
                _tx.SubscribedClientsChanged -= OnSubscribedClientsChanged;
            }
        }
        catch (Exception exception) when (exception is System.Runtime.InteropServices.COMException or ObjectDisposedException or InvalidOperationException)
        {
            // Bluetooth is off or the adapter is gone, and the service with it.
            _logger.LogDebug(exception, "Stopping the Fenpo advertisement failed");
        }

        _rx = null;
        _tx = null;

        foreach (var id in _connections.Keys.ToList())
        {
            Close(id);
        }
    }

    // Null when the adapter can carry the channel.
    private static async Task<BluetoothState?> AdapterProblemAsync()
    {
        var adapter = await BluetoothAdapter.GetDefaultAsync();

        if (adapter is null)
        {
            // Windows may show no adapter while its radio is off.
            var radios = await Radio.GetRadiosAsync();
            return radios.Any(r => r.Kind == RadioKind.Bluetooth) ? BluetoothState.Off : BluetoothState.NoAdapter;
        }

        // Asked first: with the radio off the adapter may not report its roles.
        if (await adapter.GetRadioAsync() is { } radio && radio.State != RadioState.On)
        {
            return BluetoothState.Off;
        }

        return adapter.IsPeripheralRoleSupported ? null : BluetoothState.Unsuitable;
    }

    private async Task<bool> PublishAsync(GattServiceProvider provider)
    {
        // Encryption required: the first access bonds the phone, which the PC then uses for ANCS (protocol/README.md).
        var rx = await provider.Service.CreateCharacteristicAsync(RxUuid, new GattLocalCharacteristicParameters
        {
            CharacteristicProperties = GattCharacteristicProperties.WriteWithoutResponse,
            WriteProtectionLevel = GattProtectionLevel.EncryptionRequired,
        });
        var tx = await provider.Service.CreateCharacteristicAsync(TxUuid, new GattLocalCharacteristicParameters
        {
            CharacteristicProperties = GattCharacteristicProperties.Notify,
            ReadProtectionLevel = GattProtectionLevel.EncryptionRequired,
            WriteProtectionLevel = GattProtectionLevel.EncryptionRequired,
        });

        if (rx.Error != BluetoothError.Success || tx.Error != BluetoothError.Success)
        {
            _logger.LogWarning("Fenpo characteristics could not be created: rx {Rx}, tx {Tx}", rx.Error, tx.Error);
            return false;
        }

        _tx = tx.Characteristic;
        _rx = rx.Characteristic;
        _rx.WriteRequested += OnWriteRequested;
        _tx.SubscribedClientsChanged += OnSubscribedClientsChanged;

        // The first status after StartAdvertising is a short Aborted, then the real one (S4). The advertisement can also
        // stay Aborted or stop later (seen from Android, A1), which hides the PC; a check restarts it.
        provider.AdvertisementStatusChanged += OnAdvertisementStatusChanged;
        provider.StartAdvertising(_advertising);
        _advertisingWatch = new Timer(_ => KeepAdvertising(), null, _advertisingCheck, _advertisingCheck);
        _status.Changed += OnPhoneStatusChanged;
        _wake.Changed += OnWakeTargetsChanged;
        _logger.LogInformation("Fenpo BLE channel advertised");
        return true;
    }

    /// <summary>
    /// Sends a message to a phone connected over Bluetooth.
    /// </summary>
    /// <param name="deviceId">Phone id (the Fenpo app's, not the Bluetooth one).</param>
    /// <param name="envelope">Message; at most 4096 bytes once sealed.</param>
    /// <returns>False when the phone is not on the channel or the message is too large for it.</returns>
    public bool Send(string deviceId, Envelope envelope)
    {
        var connection = _connections.Values.FirstOrDefault(c => c.Session.Device?.DeviceId == deviceId);

        if (connection is null)
        {
            return false;
        }

        try
        {
            return connection.Session.Send(envelope);
        }
        catch (ArgumentException)
        {
            // Larger than a sealed BLE message: it has to wait for Wi-Fi.
            return false;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            // Without a counter nothing can be sealed (the disk is full, the counters are lost): Wi-Fi may still work.
            _logger.LogWarning("Nothing can be sent over the Fenpo BLE channel: {Reason}", exception.Message);
            return false;
        }
    }

    /// <summary>
    /// Drops a forgotten phone's connections; its next message finds no key that opens it.
    /// </summary>
    /// <param name="deviceId">Phone id.</param>
    public void Forget(string deviceId)
    {
        foreach (var id in _connections.Where(c => c.Value.Session.Device?.DeviceId == deviceId).Select(c => c.Key).ToList())
        {
            Close(id);
        }
    }

    /// <summary>
    /// Gets a value indicating whether a phone is on the Bluetooth channel.
    /// </summary>
    /// <param name="deviceId">Phone id.</param>
    /// <returns>True when it said Hello and is still subscribed.</returns>
    public bool IsConnected(string deviceId) => _connections.Values.Any(c => c.Session.Device?.DeviceId == deviceId);

    /// <inheritdoc/>
    public ValueTask DisposeAsync()
    {
        TakeDown();
        return ValueTask.CompletedTask;
    }

    private void OnAdvertisementStatusChanged(GattServiceProvider sender, GattServiceProviderAdvertisementStatusChangedEventArgs args)
    {
        _logger.LogDebug("Fenpo advertisement {Status} ({Error})", args.Status, args.Error);
    }

    // One stopped check can be the moment of a restart; two mean that Windows does not let it run.
    private void NoteAdvertising(bool running)
    {
        _stoppedChecks = running ? 0 : _stoppedChecks + 1;
        var hidden = _stoppedChecks >= 2;

        if (hidden == _isHidden)
        {
            return;
        }

        _isHidden = hidden;
        _logger.LogInformation("Phones can find this PC over Bluetooth: {Visible}", !hidden);
        HiddenChanged?.Invoke(this, EventArgs.Empty);
    }

    private void KeepAdvertising()
    {
        if (_provider is not { } provider)
        {
            return;
        }

        try
        {
            if (provider.AdvertisementStatus is GattServiceProviderAdvertisementStatus.Started or GattServiceProviderAdvertisementStatus.StartedWithoutAllAdvertisementData)
            {
                NoteAdvertising(running: true);
                return;
            }

            NoteAdvertising(running: false);

            _logger.LogInformation("Fenpo advertisement was {Status}; starting it again", provider.AdvertisementStatus);

            if (provider.AdvertisementStatus != GattServiceProviderAdvertisementStatus.Stopped)
            {
                provider.StopAdvertising();
            }

            provider.StartAdvertising(_advertising);
        }
        catch (Exception exception) when (exception is System.Runtime.InteropServices.COMException or ObjectDisposedException or InvalidOperationException)
        {
            _logger.LogInformation(exception, "Restarting the Fenpo advertisement failed");

            // The service itself is gone. A phone still on the channel shows that it is not.
            if (_connections.IsEmpty)
            {
                ServiceLost?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    // The chunks of a message come right after each other, each with its own call for its bytes: they are put together in
    // the order they came, or the first message of a connection is lost.
    private void OnWriteRequested(GattLocalCharacteristic sender, GattWriteRequestedEventArgs args)
    {
        var deferral = args.GetDeferral();
        _ = _writes.Run(() => ReadWriteAsync(args, deferral));
    }

    private async Task ReadWriteAsync(GattWriteRequestedEventArgs args, Windows.Foundation.Deferral writing)
    {
        using var deferral = writing;

        try
        {
            var request = await args.GetRequestAsync();

            // A write that was still under way when the service was taken down must not open a connection again.
            if (request is null || _provider is null)
            {
                return;
            }

            var connection = ConnectionFor(args.Session);

            if (connection.Session.OnChunk(request.Value.ToArray()) is { } dropped)
            {
                _logger.LogWarning("Fenpo BLE message from {Device} dropped: {Reason}", args.Session.DeviceId.Id, dropped);
            }

            if (request.Option == GattWriteOption.WriteWithResponse)
            {
                request.Respond();
            }
        }
        catch (Exception exception) when (exception is System.Runtime.InteropServices.COMException or ObjectDisposedException)
        {
            _logger.LogDebug(exception, "Fenpo rx write abandoned");
        }
        catch (Exception exception)
        {
            // An exception leaving an event handler would end Fenpo. The phone opens a new connection and says Hello.
            _logger.LogError(exception, "A message on the Fenpo BLE channel failed; closing the connection");
            Close(args.Session.DeviceId.Id);
        }
    }

    private void OnSubscribedClientsChanged(GattLocalCharacteristic sender, object args)
    {
        var subscribed = sender.SubscribedClients.Select(c => c.Session.DeviceId.Id).ToHashSet();

        foreach (var client in sender.SubscribedClients)
        {
            // The notification size is the true limit per phone (Android: MTU 517, 514 per notification).
            ConnectionFor(client.Session).Session.PayloadLength = Math.Max(1, client.MaxNotificationSize - BleChunks.HeaderLength);
        }

        foreach (var gone in _connections.Keys.Where(id => !subscribed.Contains(id)).ToList())
        {
            Close(gone);
        }
    }

    private void Close(string id)
    {
        if (!_connections.TryRemove(id, out var connection))
        {
            return;
        }

        connection.Outgoing.Writer.TryComplete();

        if (connection.Session.Device is { } device)
        {
            SessionClosed?.Invoke(this, device);
        }
    }

    // One connection per phone, also when a write and the subscription come at the same moment.
    private Connection ConnectionFor(GattSession gattSession)
    {
        var id = gattSession.DeviceId.Id;

        lock (_openLock)
        {
            return _connections.TryGetValue(id, out var open) ? open : _connections[id] = Open(gattSession, id);
        }
    }

    private Connection Open(GattSession gattSession, string id)
    {
        // Chunks fit the largest notification: ATT MTU minus the ATT and chunk headers.
        var payload = BleChunks.PayloadLength(Math.Max(23, (int)gattSession.MaxPduSize));
        _logger.LogInformation("Fenpo BLE channel opened by {Device} (PDU {Pdu})", id, gattSession.MaxPduSize);
        var session = new BleChannelSession(_devices, _counters, _identity, CurrentPcStatus, payload);
        var connection = new Connection(id, session, Channel.CreateUnbounded<byte[]>());
        session.ChunkReady += (sender, chunk) => connection.Outgoing.Writer.TryWrite(chunk);
        session.HelloReceived += (sender, hello) =>
        {
            _logger.LogInformation("Fenpo app on {Phone} said hello ({Platform} {Os})", session.Device?.Name, hello.Platform, hello.OsVersion);

            if (hello.Platform == DevicePlatform.Android)
            {
                AndroidPhoneSeen?.Invoke(this, id);
            }
            else if (hello.Platform == DevicePlatform.Ios)
            {
                IphoneSeen?.Invoke(this, id);
            }

            if (session.Device is { } device)
            {
                HelloReceived?.Invoke(this, (device, hello));
            }
        };
        session.MessageReceived += (sender, envelope) =>
        {
            if (session.Device is { } device)
            {
                MessageReceived?.Invoke(this, (device, envelope));
            }
        };
        gattSession.SessionStatusChanged += (sender, e) =>
        {
            // The phone may be back on a new connection already, after the service was made again.
            if (e.Status == GattSessionStatus.Closed && _connections.TryGetValue(id, out var current) && ReferenceEquals(current, connection))
            {
                Close(id);
            }
        };
        _ = Task.Run(() => SendLoopAsync(connection));
        return connection;
    }

    // Notifications go out one at a time and in order, to the phone they belong to.
    private async Task SendLoopAsync(Connection connection)
    {
        await foreach (var chunk in connection.Outgoing.Reader.ReadAllAsync())
        {
            var client = _tx?.SubscribedClients.FirstOrDefault(c => c.Session.DeviceId.Id == connection.Id);

            if (client is null || _tx is null)
            {
                continue;
            }

            try
            {
                var result = await _tx.NotifyValueAsync(chunk.AsBuffer(), client);

                if (result.Status != GattCommunicationStatus.Success)
                {
                    _logger.LogWarning("Fenpo tx notify failed: {Status}", result.Status);
                }
            }
            catch (Exception exception) when (exception is System.Runtime.InteropServices.COMException or ObjectDisposedException)
            {
                _logger.LogDebug(exception, "Fenpo tx notify abandoned");
            }
        }
    }

    private PcStatus CurrentPcStatus() => PcStatusMessage.Create(_status, _wake);

    private void OnWakeTargetsChanged(object? sender, EventArgs e) => SendPcStatusIfChanged();

    private void OnPhoneStatusChanged(object? sender, PhoneStatus phoneStatus) => SendPcStatusIfChanged();

    private void SendPcStatusIfChanged()
    {
        var current = CurrentPcStatus();

        if (current.Equals(_lastPcStatus))
        {
            return;
        }

        _lastPcStatus = current;

        foreach (var connection in _connections.Values)
        {
            connection.Session.SendPcStatus();
        }
    }

    private sealed record Connection(string Id, BleChannelSession Session, Channel<byte[]> Outgoing);
}
