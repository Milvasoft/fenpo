using Fenpo.Core.Channel;
using Fenpo.Core.Peers;
using Fenpo.Core.Settings;
using Fenpo.Transport;
using Fenpo.Transport.Peers;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Windows.Devices.Enumeration;

namespace Fenpo.App.Services;

/// <summary>
/// A PC with Fenpo that was seen in the network.
/// </summary>
/// <param name="DeviceId">Its id.</param>
/// <param name="Name">Its name.</param>
/// <param name="Address">Where it is.</param>
public sealed record NearbyPc(string DeviceId, string Name, string Address);

/// <summary>
/// The user's other PCs in the app: starts the connections to them, looks for PCs in the network, pairs, and keeps the
/// row they stand in.
/// </summary>
/// <param name="link">Connections.</param>
/// <param name="server">What the other PCs connect to.</param>
/// <param name="pcs">Paired PCs.</param>
/// <param name="settings">Settings.</param>
/// <param name="connection">The user's switch for all connections.</param>
/// <param name="network">The PC's addresses.</param>
/// <param name="identity">What this PC says about itself.</param>
/// <param name="logger">Logger.</param>
public sealed class PeerService(PeerLink link, ControlServer server, PairedPcs pcs, ISettingsStore settings, ConnectionSwitch connection, LanWatcher network, PcIdentity identity, ILogger<PeerService> logger) : IHostedService
{
    // Windows' own search for services in the network (DNS-SD).
    private const string _selector = "System.Devices.AepService.ProtocolId:={4526e8c1-8aac-4153-9b16-55e86ada0e54} AND System.Devices.Dnssd.Domain:=\"local\" AND System.Devices.Dnssd.ServiceName:=\"_fenpo._tcp\"";
    private const string _addresses = "System.Devices.IpAddress";
    private const string _port = "System.Devices.Dnssd.PortNumber";
    private const string _text = "System.Devices.Dnssd.TextAttributes";
    private const string _instance = "System.Devices.Dnssd.InstanceName";

    private readonly PeerLink _link = link;
    private readonly ControlServer _server = server;
    private readonly PairedPcs _pcs = pcs;
    private readonly ISettingsStore _settings = settings;
    private readonly ConnectionSwitch _connection = connection;
    private readonly LanWatcher _network = network;
    private readonly PcIdentity _identity = identity;
    private readonly ILogger<PeerService> _logger = logger;
    private readonly Lock _lock = new();
    private readonly Dictionary<string, (string DeviceId, NearbyPc Pc, IReadOnlyList<string> Addresses)> _found = [];
    private DeviceWatcher? _watcher;
    private bool _open;
    private bool? _on;

    /// <summary>
    /// Raised when a PC came, left or was found, on any thread.
    /// </summary>
    public event EventHandler? Changed;

    /// <summary>
    /// Raised when another PC wants to be paired with this one.
    /// </summary>
    public event EventHandler<PcPairing>? PairingAsked;

    /// <summary>
    /// Gets a value indicating whether PCs are connected at all.
    /// </summary>
    public bool IsOn => _settings.Current.IsOn(AppPart.Computers) && !_connection.IsOff;

    /// <summary>
    /// Gets the paired PCs.
    /// </summary>
    public IReadOnlyList<PairedPc> Pcs => _pcs.All;

    /// <summary>
    /// Gets this PC's id.
    /// </summary>
    public string Me => _identity.DeviceId;

    /// <summary>
    /// Gets this PC's name.
    /// </summary>
    public string MyName => _identity.DeviceName;

    /// <summary>
    /// Gets where this PC is, for a PC that does not find it by itself; null without a network.
    /// </summary>
    public string? MyAddress => _server.Endpoints().FirstOrDefault();

    /// <summary>
    /// Gets the row the PCs stand in, from left to right.
    /// </summary>
    public IReadOnlyList<string> Row => PcRow.Of([.. _settings.Current.PcRow.Where(id => id == Me || _pcs.Find(id) is not null)], Me);

    /// <summary>
    /// Gets the PCs seen in the network that are not paired yet.
    /// </summary>
    public IReadOnlyList<NearbyPc> Nearby
    {
        get
        {
            lock (_lock)
            {
                return [.. _found.Values.Where(f => f.DeviceId != Me && _pcs.Find(f.DeviceId) is null).Select(f => f.Pc).DistinctBy(p => p.DeviceId).OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)];
            }
        }
    }

    /// <inheritdoc/>
    public Task StartAsync(CancellationToken cancellationToken)
    {
        _link.Changed += OnLinkChanged;
        _link.PairingAsked += (_, pairing) =>
        {
            PlaceWhenPaired(pairing, left: true);
            PairingAsked?.Invoke(this, pairing);
        };
        _settings.Changed += (_, _) => Apply();
        _connection.Changed += (_, _) => Apply();
        _network.Changed += (_, _) => _link.LookNow();
        _link.Start();
        Apply();
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public async Task StopAsync(CancellationToken cancellationToken)
    {
        Look(false);
        await _link.DisposeAsync();
    }

    /// <summary>
    /// Follows the page: while it is open PCs are searched for and may ask to be paired.
    /// </summary>
    /// <param name="open">Whether the user has it open.</param>
    public void Open(bool open)
    {
        _open = open;
        Apply();
    }

    /// <summary>
    /// Gets a value indicating whether a PC is connected.
    /// </summary>
    /// <param name="deviceId">Its id.</param>
    /// <returns>True while it is.</returns>
    public bool IsConnected(string deviceId) => _link.IsConnected(deviceId);

    /// <summary>
    /// Gets a value indicating whether a PC lets this one use its mouse and keyboard there.
    /// </summary>
    /// <param name="deviceId">Its id.</param>
    /// <returns>True while it does.</returns>
    public bool LetsControl(string deviceId) => _link.GrantedBy(deviceId).Input;

    /// <summary>
    /// Gets a value indicating whether a PC shows this one its screen.
    /// </summary>
    /// <param name="deviceId">Its id.</param>
    /// <returns>True while it does.</returns>
    public bool LetsWatch(string deviceId) => _link.GrantedBy(deviceId).Screen;

    /// <summary>
    /// Asks a PC to be paired.
    /// </summary>
    /// <param name="address">A name or address with a port, as that PC shows it.</param>
    /// <returns>The pairing, or why there is none.</returns>
    public async Task<(PcPairing? Pairing, PcPairingEnd End)> PairAsync(string address)
    {
        var (pairing, end) = await Task.Run(() => _link.PairAsync(address));

        if (pairing is not null)
        {
            PlaceWhenPaired(pairing, left: false);
        }

        return (pairing, end);
    }

    /// <summary>
    /// Asks a PC seen in the network to be paired, at each of its addresses until it answers.
    /// </summary>
    /// <param name="pc">The PC.</param>
    /// <returns>The pairing, or why there is none.</returns>
    public async Task<(PcPairing? Pairing, PcPairingEnd End)> PairAsync(NearbyPc pc)
    {
        IReadOnlyList<string> addresses;

        lock (_lock)
        {
            addresses = _found.Values.FirstOrDefault(f => f.DeviceId == pc.DeviceId).Addresses ?? [pc.Address];
        }

        (PcPairing? Pairing, PcPairingEnd End) answer = (null, PcPairingEnd.Unreachable);

        foreach (var address in addresses)
        {
            answer = await PairAsync(address);

            if (answer.End != PcPairingEnd.Unreachable || answer.Pairing is not null)
            {
                break;
            }
        }

        return answer;
    }

    /// <summary>
    /// Forgets a PC.
    /// </summary>
    /// <param name="deviceId">Its id.</param>
    /// <returns>A task.</returns>
    public async Task ForgetAsync(string deviceId)
    {
        await _link.ForgetAsync(deviceId);
        SetRow(PcRow.Put(Row, deviceId, inside: false));
    }

    /// <summary>
    /// Changes what a PC may do here.
    /// </summary>
    /// <param name="deviceId">Its id.</param>
    /// <param name="change">What to change.</param>
    public void Allow(string deviceId, Func<PairedPc, PairedPc> change) => _pcs.Update(deviceId, change);

    /// <summary>
    /// Puts a PC into the row or takes it out.
    /// </summary>
    /// <param name="deviceId">Its id.</param>
    /// <param name="inside">Whether the mouse goes there.</param>
    public void Put(string deviceId, bool inside) => SetRow(PcRow.Put(Row, deviceId, inside));

    /// <summary>
    /// Moves a PC one place in the row.
    /// </summary>
    /// <param name="deviceId">Its id.</param>
    /// <param name="left">To the left.</param>
    public void Move(string deviceId, bool left) => SetRow(PcRow.Move(Row, deviceId, left));

    private static string[] TextOf(DeviceInformation found) => found.Properties.GetValueOrDefault(_text) as string[] ?? [];

    // The PC that asked stands on the left: its user sits before both and just walked over to the second one.
    private void PlaceWhenPaired(PcPairing pairing, bool left)
    {
        var before = _pcs.All.Select(p => p.DeviceId).ToHashSet();
        _ = pairing.End.ContinueWith(
            end =>
            {
                if (end.Result == PcPairingEnd.Paired && _pcs.All.FirstOrDefault(p => !before.Contains(p.DeviceId)) is { } pc)
                {
                    var row = Row.Where(id => id != pc.DeviceId);
                    SetRow(left ? [pc.DeviceId, .. row] : [.. row, pc.DeviceId]);
                }
            },
            TaskScheduler.Default);
    }

    private void SetRow(IReadOnlyList<string> row)
    {
        _settings.Update(s => s.PcRow.SequenceEqual(row) ? s : s with { PcRow = row });
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void OnLinkChanged(object? sender, EventArgs e)
    {
        Apply();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void Apply()
    {
        var on = IsOn;

        if (_on != on)
        {
            _on = on;
            _link.Turn(off: !on);
        }

        _link.TakesPairing = on && _open;

        // A paired PC that is not connected may have another address now.
        Look(on && (_open || _pcs.All.Any(p => !_link.IsConnected(p.DeviceId))));
    }

    private void Look(bool on)
    {
        DeviceWatcher? stop = null;

        lock (_lock)
        {
            if (on == (_watcher is not null))
            {
                return;
            }

            if (on)
            {
                _found.Clear();

                try
                {
                    _watcher = DeviceInformation.CreateWatcher(_selector, [_addresses, _port, _text, _instance], DeviceInformationKind.AssociationEndpointService);
                    _watcher.Added += OnFound;
                    _watcher.Updated += OnUpdated;
                    _watcher.Removed += OnRemoved;
                    _watcher.Start();
                }
                catch (Exception exception) when (exception is System.Runtime.InteropServices.COMException or ArgumentException)
                {
                    _logger.LogWarning(exception, "Looking for PCs in the network failed");
                    _watcher = null;
                }
            }
            else
            {
                stop = _watcher;
                _watcher = null;
                _found.Clear();
            }
        }

        if (stop is not null)
        {
            stop.Added -= OnFound;
            stop.Updated -= OnUpdated;
            stop.Removed -= OnRemoved;

            if (stop.Status is DeviceWatcherStatus.Started or DeviceWatcherStatus.EnumerationCompleted)
            {
                stop.Stop();
            }
        }
    }

    private void OnFound(DeviceWatcher sender, DeviceInformation found)
    {
        var text = TextOf(found);
        var id = text.FirstOrDefault(t => t.StartsWith("id=", StringComparison.Ordinal))?[3..];

        if (string.IsNullOrEmpty(id) || id == Me || found.Properties.GetValueOrDefault(_addresses) is not string[] { Length: > 0 } hosts || found.Properties.GetValueOrDefault(_port) is not { } portValue)
        {
            return;
        }

        var port = Convert.ToInt32(portValue, System.Globalization.CultureInfo.InvariantCulture);
        var addresses = PeerAddress.BestFirst(hosts.Where(h => !h.Contains(':', StringComparison.Ordinal)).Select(h => $"{h}:{port}").Where(a => PeerAddress.TryRead(a, out _, out _)), ControlServer.LanAddresses());

        if (addresses.Count == 0)
        {
            return;
        }

        lock (_lock)
        {
            // An older Fenpo knows nothing of other PCs.
            if (text.Contains("pc=1"))
            {
                _found[found.Id] = (id, new NearbyPc(id, found.Properties.GetValueOrDefault(_instance) as string ?? found.Name, addresses[0]), addresses);
            }
        }

        _link.Seen(id, addresses);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void OnUpdated(DeviceWatcher sender, DeviceInformationUpdate update) => _ = ReadAgainAsync(sender, update.Id);

    private async Task ReadAgainAsync(DeviceWatcher watcher, string id)
    {
        try
        {
            OnFound(watcher, await DeviceInformation.CreateFromIdAsync(id, [_addresses, _port, _text, _instance], DeviceInformationKind.AssociationEndpointService));
        }
        catch (Exception exception) when (exception is System.Runtime.InteropServices.COMException or ArgumentException or FileNotFoundException)
        {
            _logger.LogDebug(exception, "A PC in the network could not be read again");
        }
    }

    private void OnRemoved(DeviceWatcher sender, DeviceInformationUpdate update)
    {
        lock (_lock)
        {
            if (!_found.Remove(update.Id))
            {
                return;
            }
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }
}
