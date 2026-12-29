using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using Fenpo.Core.Channel;
using Fenpo.Core.Devices;
using Fenpo.Core.Network;
using Fenpo.Protocol.V1;
using Fenpo.Transport;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Fenpo.App.Services;

/// <summary>
/// Knows which network adapters can wake this PC and tells the phones, over Wi‑Fi here and over Bluetooth with the rest
/// of the PC's status (protocol/README.md, Waking the PC).
/// </summary>
public sealed class WakeTargetService(IPhoneStatusSource status, LanWatcher network, ILogger<WakeTargetService> logger) : IHostedService, IWakeTargets
{
    private readonly IPhoneStatusSource _status = status;
    private readonly LanWatcher _network = network;
    private readonly ILogger<WakeTargetService> _logger = logger;

    /// <inheritdoc/>
    public event EventHandler? Changed;

    /// <inheritdoc/>
    public IReadOnlyList<WakeTarget> Current { get; private set; } = [];

    /// <inheritdoc/>
    public Task StartAsync(CancellationToken cancellationToken)
    {
        _network.Changed += OnNetworkChanged;
        _ = ReadAsync();
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task StopAsync(CancellationToken cancellationToken)
    {
        _network.Changed -= OnNetworkChanged;
        return Task.CompletedTask;
    }

    /// <summary>
    /// Sends the PC's status to the phones on Wi‑Fi whenever it changes and after each Hello there.
    /// </summary>
    /// <param name="channel">The Fenpo channel.</param>
    public void Follow(PhoneChannel channel)
    {
        channel.HelloReceived += (sender, hello) =>
        {
            if (hello.OverWifi)
            {
                _ = channel.ReplyAsync(hello, Status());
            }
        };
        Changed += (sender, e) => _ = channel.SendOverWifiIfUpAsync(Status());
    }

    private static List<WakeAdapter> Adapters() => [.. NetworkInterface.GetAllNetworkInterfaces()
        .Where(n => n.OperationalStatus == OperationalStatus.Up)
        .SelectMany(n => n.GetIPProperties().UnicastAddresses
            .Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork)
            .Select(a => new WakeAdapter(n.Description, n.GetPhysicalAddress(), a.Address, a.IPv4Mask)))];

    private Envelope Status() => new() { PcStatus = PcStatusMessage.Create(_status, this) };

    private void OnNetworkChanged(object? sender, IReadOnlyList<System.Net.IPAddress> addresses) => _ = ReadAsync();

    private async Task ReadAsync()
    {
        try
        {
            // Asking is allowed for everybody; only changing the list needs an administrator.
            using var process = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "powercfg.exe"), "-devicequery wake_armed") { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true });

            if (process is null)
            {
                return;
            }

            var armed = await process.StandardOutput.ReadToEndAsync();
            var targets = WakeAdapters.Pick(Adapters(), armed);

            // Without a network there is nothing new to say; the phone keeps what it has for when the PC sleeps.
            if (targets.Count == 0 && _network.Addresses.Count == 0)
            {
                return;
            }

            if (!targets.SequenceEqual(Current))
            {
                Current = targets;
                _logger.LogInformation("{Count} network adapters can wake this PC", targets.Count);
                Changed?.Invoke(this, EventArgs.Empty);
            }
        }
        catch (Exception exception)
        {
            _logger.LogInformation("Reading which adapters can wake the PC failed: {Reason}", exception.Message);
        }
    }
}
