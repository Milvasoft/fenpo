using System.ComponentModel;
using System.Diagnostics;
using Fenpo.Bluetooth;
using Fenpo.Core.Channel;
using Fenpo.Core.Devices;
using Fenpo.Core.Network;
using Fenpo.Core.Settings;
using Fenpo.Core.Storage;
using Fenpo.Protocol.V1;
using Fenpo.Transport;
using Fenpo.Transport.LocalSend;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Windows.Devices.Radios;

namespace Fenpo.App.Services;

/// <summary>
/// Gathers what the connection check looks at and carries out its fixes. Nothing is changed on this PC without a click.
/// </summary>
/// <param name="settings">Settings.</param>
/// <param name="settingsFile">The settings' file, for its state.</param>
/// <param name="certificate">The PC's identity.</param>
/// <param name="phones">Paired phones.</param>
/// <param name="counters">Bluetooth counters.</param>
/// <param name="network">LAN addresses.</param>
/// <param name="server">Control server (its port).</param>
/// <param name="bluetooth">Bluetooth on this PC.</param>
/// <param name="status">Phone status.</param>
/// <param name="channel">Channels to the phone.</param>
/// <param name="logger">Logger.</param>
public sealed class ConnectionCheckService(
    ISettingsStore settings,
    JsonSettingsStore settingsFile,
    PcCertificate certificate,
    JsonPairedAppDevices phones,
    IBleCounters counters,
    LanWatcher network,
    ControlServer server,
    BluetoothHostedService bluetooth,
    IPhoneStatusSource status,
    PhoneChannel channel,
    ILogger<ConnectionCheckService> logger) : IHostedService
{
    // Windows' code for "the user said no to the administrator prompt".
    private const int _cancelled = 1223;
    private const string _phoneLink = "PhoneExperienceHost";
    private static readonly TimeSpan _firewallAge = TimeSpan.FromSeconds(15);

    private readonly ISettingsStore _settings = settings;
    private readonly JsonSettingsStore _settingsFile = settingsFile;
    private readonly PcCertificate _certificate = certificate;
    private readonly JsonPairedAppDevices _phones = phones;
    private readonly IBleCounters _counters = counters;
    private readonly LanWatcher _network = network;
    private readonly ControlServer _server = server;
    private readonly BluetoothHostedService _bluetooth = bluetooth;
    private readonly IPhoneStatusSource _status = status;
    private readonly PhoneChannel _channel = channel;
    private readonly ILogger<ConnectionCheckService> _logger = logger;
    private readonly LastGoodLog _lastGood = new(TimeProvider.System);
    private (FirewallAccess Access, NetworkKinds Networks) _firewall;
    private long? _firewallRead;

    /// <inheritdoc/>
    public Task StartAsync(CancellationToken cancellationToken)
    {
        _status.Changed += OnStatusChanged;
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task StopAsync(CancellationToken cancellationToken)
    {
        _status.Changed -= OnStatusChanged;
        return Task.CompletedTask;
    }

    /// <summary>
    /// Reads everything the check looks at. The slow part runs on another thread.
    /// </summary>
    /// <param name="kind">Phone to look at, or null for the one in use.</param>
    /// <param name="fresh">Whether to read the firewall again even if that was just done.</param>
    /// <returns>What is known.</returns>
    public async Task<ConnectionFacts> ReadAsync(PhoneKind? kind = null, bool fresh = false)
    {
        var looked = kind ?? _status.Active;
        var phoneLink = await Task.Run(() =>
        {
            // The rules are many hundred; they do not change while someone looks at the page.
            if (fresh || _firewallRead is not { } at || Stopwatch.GetElapsedTime(at) > _firewallAge)
            {
                _firewall = FirewallReader.Read(Environment.ProcessPath ?? string.Empty, _server.Port);
                _firewallRead = Stopwatch.GetTimestamp();
            }

            return IsPhoneLinkRunning();
        });

        var platform = looked == PhoneKind.Android ? DevicePlatform.Android : DevicePlatform.Ios;
        var devices = _phones.All.Where(d => d.Platform == platform).ToList();
        var preferred = _settings.Current.ControlPort;
        return new ConnectionFacts
        {
            SettingsLost = _settingsFile.State == StoredFileState.Damaged,
            IdentityLost = _certificate.State is StoredFileState.Damaged or StoredFileState.Unreadable,
            PhonesLost = _phones.PhonesLost,
            CountersLost = devices.Any(d => _counters.IsLost(d.DeviceId)),
            HasNetwork = _network.Addresses.Count > 0,
            Networks = _firewall.Networks,
            Firewall = _firewall.Access,
            OtherPort = preferred != 0 && preferred != _server.Port,
            Bluetooth = _bluetooth.ChannelState,
            PhoneLinkRunning = phoneLink,
            MessagesUsed = _settings.Current.IsOn(AppPart.Messages),
            Kind = looked,
            Phone = _status.StatusOf(looked),
            HasApp = devices.Count > 0,
            AppOnBluetooth = _channel.OnBluetooth(looked),
            RoundTrip = _channel.RoundTrip(looked),
            Older = VersionGap.Of(_channel.Offered(looked)),
            LastGood = _lastGood.Of(looked),
        };
    }

    /// <summary>
    /// Carries out a fix that needs no screen of its own.
    /// </summary>
    /// <param name="fix">What to do.</param>
    /// <returns>False when the user or Windows refused.</returns>
    public async Task<bool> FixAsync(CheckFix fix)
    {
        switch (fix)
        {
            case CheckFix.OpenNetworkSettings:
                return await Windows.System.Launcher.LaunchUriAsync(new Uri("ms-settings:network"));

            case CheckFix.AllowInFirewall:
                return await AllowInFirewallAsync();

            case CheckFix.TurnOnBluetooth:
                return await TurnOnBluetoothAsync() || await Windows.System.Launcher.LaunchUriAsync(new Uri("ms-settings:bluetooth"));

            case CheckFix.ClosePhoneLink:
                ClosePhoneLink();
                return true;

            default:
                return false;
        }
    }

    private static bool IsPhoneLinkRunning()
    {
        var processes = Process.GetProcessesByName(_phoneLink);

        foreach (var process in processes)
        {
            process.Dispose();
        }

        return processes.Length > 0;
    }

    private void OnStatusChanged(object? sender, PhoneStatus status)
    {
        _lastGood.Note(PhoneKind.Iphone, _status.StatusOf(PhoneKind.Iphone));
        _lastGood.Note(PhoneKind.Android, _status.StatusOf(PhoneKind.Android));
    }

    private async Task<bool> TurnOnBluetoothAsync()
    {
        try
        {
            var radio = (await Radio.GetRadiosAsync()).FirstOrDefault(r => r.Kind == RadioKind.Bluetooth);
            return radio is not null && await Radio.RequestAccessAsync() == RadioAccessStatus.Allowed && await radio.SetStateAsync(RadioState.On) == RadioAccessStatus.Allowed;
        }
        catch (Exception exception) when (exception is UnauthorizedAccessException or System.Runtime.InteropServices.COMException)
        {
            _logger.LogInformation("Bluetooth could not be turned on from here: {Reason}", exception.Message);
            return false;
        }
    }

    private void ClosePhoneLink()
    {
        foreach (var process in Process.GetProcessesByName(_phoneLink))
        {
            using (process)
            {
                try
                {
                    process.Kill();
                }
                catch (Exception exception) when (exception is InvalidOperationException or Win32Exception)
                {
                    _logger.LogInformation("Phone Link could not be closed: {Reason}", exception.Message);
                }
            }
        }
    }

    // Windows asks for an administrator; the command changes only rules for Fenpo.exe and opens only Fenpo's ports.
    private async Task<bool> AllowInFirewallAsync()
    {
        try
        {
            var command = FirewallRepair.Command(Environment.ProcessPath ?? string.Empty, _server.Port, _settings.Current.LocalSendOn ? LocalSendServer.DefaultPort : null, _settings.Current.VpnConnections ? ControlServer.VpnAddresses().Select(v => v.Network).OfType<string>() : []);
            var shell = Path.Combine(Environment.SystemDirectory, "cmd.exe");
            // Not on the window's thread, which would stand still while Windows asks.
            using var process = await Task.Run(() => Process.Start(new ProcessStartInfo(shell, $"/d /c {command}") { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden }));

            if (process is null)
            {
                return false;
            }

            await process.WaitForExitAsync();
            _firewallRead = null;
            _logger.LogInformation("The firewall command finished: {ExitCode}", process.ExitCode);
            return process.ExitCode == 0;
        }
        catch (Win32Exception exception) when (exception.NativeErrorCode == _cancelled)
        {
            _logger.LogInformation("The firewall change was not approved");
            return false;
        }
        catch (Exception exception) when (exception is ArgumentException or Win32Exception)
        {
            _logger.LogWarning(exception, "The firewall could not be changed");
            return false;
        }
    }
}
