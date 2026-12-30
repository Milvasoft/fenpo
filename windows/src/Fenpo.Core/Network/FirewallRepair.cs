using System.Globalization;

namespace Fenpo.Core.Network;

/// <summary>
/// The commands that let phones on the local network reach Fenpo, run once with the user's administrator approval. They
/// touch only rules for Fenpo's own program and add one for its ports, open to the local network and the user's VPN only.
/// </summary>
public static class FirewallRepair
{
    /// <summary>
    /// Name of the rules this adds.
    /// </summary>
    public const string RuleName = "Fenpo (local network)";

    /// <summary>
    /// Gets the command line for cmd.exe.
    /// </summary>
    /// <param name="program">Full path of Fenpo.exe.</param>
    /// <param name="port">Port phones connect to.</param>
    /// <param name="localSendPort">LocalSend's port, or null when it is off.</param>
    /// <param name="vpnNetworks">Networks of the user's VPN, like "100.64.0.0/10".</param>
    /// <returns>Commands joined with "&amp;".</returns>
    /// <exception cref="ArgumentException">The path or a port could change the command.</exception>
    public static string Command(string program, int port, int? localSendPort, IEnumerable<string>? vpnNetworks = null)
    {
        if (program.IndexOfAny(['"', '%', '&', '|', '<', '>', '^', '!', '\r', '\n']) >= 0 || port is <= 0 or > 65535)
        {
            throw new ArgumentException("Not a usable path or port", nameof(program));
        }

        var remote = string.Join(',', (vpnNetworks ?? []).Where(n => n.All(c => char.IsAsciiDigit(c) || c is '.' or '/')).Distinct().Prepend("localsubnet"));
        const string netsh = "netsh advfirewall firewall";
        var tcp = localSendPort is { } extra ? string.Create(CultureInfo.InvariantCulture, $"{port},{extra}") : port.ToString(CultureInfo.InvariantCulture);
        var commands = new List<string>
        {
            // A refusal the user once clicked in Windows' own question would override every permission.
            $"{netsh} delete rule name=all dir=in program=\"{program}\"",
            $"{netsh} delete rule name=\"{RuleName}\"",
            $"{netsh} add rule name=\"{RuleName}\" dir=in action=allow protocol=TCP localport={tcp} remoteip={remote} profile=any",
        };

        if (localSendPort is { } udp)
        {
            commands.Add(string.Create(CultureInfo.InvariantCulture, $"{netsh} add rule name=\"{RuleName}\" dir=in action=allow protocol=UDP localport={udp} remoteip=localsubnet profile=any"));
        }

        return string.Join(" & ", commands);
    }
}
