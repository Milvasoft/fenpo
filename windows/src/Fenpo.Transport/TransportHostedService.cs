using System.Net;
using Fenpo.Core.Channel;
using Fenpo.Core.Settings;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Fenpo.Transport;

/// <summary>
/// Starts the ④ control server on the port phones already know and announces it over DNS-SD as <c>_fenpo._tcp</c>, again
/// whenever the PC's address changes.
/// </summary>
public sealed class TransportHostedService(
    ControlServer server,
    ISettingsStore settings,
    PcIdentity identity,
    LanWatcher network,
    ConnectionSwitch connection,
    ILogger<TransportHostedService> logger) : IHostedService
{
    private readonly ControlServer _server = server;
    private readonly ISettingsStore _settings = settings;
    private readonly PcIdentity _identity = identity;
    private readonly LanWatcher _network = network;
    private readonly ConnectionSwitch _connection = connection;
    private readonly ILogger<TransportHostedService> _logger = logger;
    private readonly Lock _lock = new();
    private DnsSdRegistration? _dnsSd;
    private bool _running;

    /// <inheritdoc/>
    public Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            var known = _settings.Current.ControlPort;
            _server.VpnAllowed = _settings.Current.VpnConnections;
            _settings.Changed += OnSettingsChanged;
            _server.Start(known);

            if (known == 0)
            {
                _settings.Update(s => s with { ControlPort = _server.Port });
            }
            else if (_server.Port != known)
            {
                // Only for this run: phones and firewall rules know the other one, so it is tried again next time.
                _logger.LogWarning("Port {Known} is used by another program; listening on {Port} until Fenpo starts again", known, _server.Port);
            }

            _running = true;
            _network.Changed += OnNetworkChanged;
            _connection.Changed += OnConnectionSwitched;
            Announce(_network.Addresses);
        }
        catch (Exception exception) when (exception is System.Net.Sockets.SocketException or UnauthorizedAccessException)
        {
            // Everything over Bluetooth keeps working; only the Wi-Fi channel is off.
            _logger.LogError(exception, "The Fenpo control server could not start");
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public async Task StopAsync(CancellationToken cancellationToken)
    {
        _network.Changed -= OnNetworkChanged;
        _connection.Changed -= OnConnectionSwitched;
        _settings.Changed -= OnSettingsChanged;

        lock (_lock)
        {
            _running = false;
            _dnsSd?.Dispose();
            _dnsSd = null;
        }

        await _server.DisposeAsync();
    }

    private void OnNetworkChanged(object? sender, IReadOnlyList<IPAddress> addresses) => Announce(addresses);

    private void OnConnectionSwitched(object? sender, EventArgs e)
    {
        _logger.LogInformation("The user turned the connection {State}", _connection.IsOff ? "off" : "on");
        _ = _server.CloseAsync(_connection.IsOff);
        Announce(_network.Addresses);
    }

    private void OnSettingsChanged(object? sender, AppSettings settings)
    {
        if (_server.VpnAllowed == settings.VpnConnections)
        {
            return;
        }

        _server.VpnAllowed = settings.VpnConnections;

        if (!settings.VpnConnections)
        {
            _ = _server.DisconnectVpnAsync();
        }

        // Phones hear the new list of addresses.
        _network.Renew();
    }

    // One record at a time: the old address is withdrawn before the new one is announced.
    private void Announce(IReadOnlyList<IPAddress> addresses)
    {
        lock (_lock)
        {
            if (!_running)
            {
                return;
            }

            _dnsSd?.Dispose();
            _dnsSd = null;

            // Phones that look for this PC would only be turned away.
            if (_connection.IsOff)
            {
                return;
            }

            // Looking for a PC by name works in the local network only.
            var local = addresses.FirstOrDefault(a => !_server.IsVpnAddress(a));

            if (local is null)
            {
                _logger.LogInformation("No LAN address; Fenpo is not announced until there is one");
                return;
            }

            var host = _identity.DeviceName;
            _dnsSd = DnsSdRegistration.Register($"{host}._fenpo._tcp.local", $"{host}.local", local, (ushort)_server.Port, new Dictionary<string, string> { ["id"] = _identity.DeviceId, ["v"] = "1", ["pc"] = "1" }, _logger);
        }
    }
}
