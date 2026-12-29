using System.Runtime.InteropServices;
using Fenpo.Core.Network;
using Microsoft.Win32;

namespace Fenpo.Transport;

/// <summary>
/// What Windows Firewall does with phones that connect to this program. Reads only: every user may, and nothing changes.
/// </summary>
public static class FirewallReader
{
    private const string _rules = @"SYSTEM\CurrentControlSet\Services\SharedAccess\Parameters\FirewallPolicy\FirewallRules";
    private const string _policyRules = @"SOFTWARE\Policies\Microsoft\WindowsFirewall\FirewallRules";

    /// <summary>
    /// Reads the state for a port. Takes a few milliseconds up to a second; not for the UI thread.
    /// </summary>
    /// <param name="program">Full path of the program that listens.</param>
    /// <param name="port">Port it listens on.</param>
    /// <returns>The state and the kind of the current network.</returns>
    public static (FirewallAccess Access, NetworkKinds Networks) Read(string program, int port)
    {
        object? policy = null;

        try
        {
            if (Type.GetTypeFromProgID("HNetCfg.FwPolicy2") is not { } type || Activator.CreateInstance(type) is not { } created)
            {
                return (FirewallAccess.Unknown, NetworkKinds.None);
            }

            policy = created;
            dynamic firewall = created;
            var networks = (NetworkKinds)((int)firewall.CurrentProfileTypes & 7);
            var guarded = new[] { NetworkKinds.Domain, NetworkKinds.Private, NetworkKinds.Public }.Where(k => networks.HasFlag(k) && (bool)firewall.FirewallEnabled[(int)k]).ToList();

            if (networks == NetworkKinds.None)
            {
                return (FirewallAccess.Unknown, networks);
            }

            if (guarded.Count == 0)
            {
                return (FirewallAccess.Off, networks);
            }

            // "Block all incoming connections, including those in the list of allowed apps".
            if (guarded.Any(k => (bool)firewall.BlockAllInboundTraffic[(int)k]))
            {
                return (FirewallAccess.Blocked, networks);
            }

            if (guarded.All(k => (int)firewall.DefaultInboundAction[(int)k] == 1))
            {
                return (FirewallAccess.Allowed, networks);
            }

            return (FirewallRules.Evaluate([.. Stored(_rules), .. Stored(_policyRules)], guarded.Aggregate((a, b) => a | b), program, port), networks);
        }
        catch (Exception exception) when (exception is COMException or InvalidCastException or UnauthorizedAccessException or System.Security.SecurityException or IOException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException)
        {
            // Another firewall took over, or a policy hides it.
            return (FirewallAccess.Unknown, NetworkKinds.None);
        }
        finally
        {
            if (policy is not null)
            {
                Marshal.FinalReleaseComObject(policy);
            }
        }
    }

    private static List<string> Stored(string path)
    {
        using var key = Registry.LocalMachine.OpenSubKey(path);
        return key is null ? [] : [.. key.GetValueNames().Select(name => key.GetValue(name)).OfType<string>()];
    }
}
