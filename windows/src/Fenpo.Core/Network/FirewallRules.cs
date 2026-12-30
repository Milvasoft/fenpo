namespace Fenpo.Core.Network;

/// <summary>
/// The kind of network Windows takes the current one for; each has its own firewall rules.
/// </summary>
[Flags]
public enum NetworkKinds
{
    /// <summary>Not known, or no network.</summary>
    None = 0,

    /// <summary>A company network.</summary>
    Domain = 1,

    /// <summary>A home or work network the user trusts.</summary>
    Private = 2,

    /// <summary>Any other network, for example in a café; also what many home networks are left at.</summary>
    Public = 4,
}

/// <summary>
/// What Windows Firewall does with a phone that connects to Fenpo.
/// </summary>
public enum FirewallAccess
{
    /// <summary>Could not be read. Not an error: Fenpo may well be reachable.</summary>
    Unknown,

    /// <summary>The firewall is off for this network.</summary>
    Off,

    /// <summary>A rule lets phones in.</summary>
    Allowed,

    /// <summary>No rule lets phones in, so Windows refuses them.</summary>
    NoRule,

    /// <summary>A rule refuses them, which also overrides one that would let them in.</summary>
    Blocked,
}

/// <summary>
/// Reads Windows Firewall's stored rules ("v2.33|Action=Allow|Active=TRUE|Dir=In|...") and tells whether one lets a
/// connection to a program's port in. Rules it does not fully understand never count as letting in.
/// </summary>
public static class FirewallRules
{
    private const string _tcp = "6";

    /// <summary>
    /// Decides what happens with a TCP connection from the local network.
    /// </summary>
    /// <param name="rules">Stored rules.</param>
    /// <param name="kind">Kinds of the networks the PC is on; when there are several, the strictest result counts.</param>
    /// <param name="program">Full path of the program that listens.</param>
    /// <param name="port">Port it listens on.</param>
    /// <returns>Allowed, no rule or blocked; unknown without a network kind.</returns>
    public static FirewallAccess Evaluate(IEnumerable<string> rules, NetworkKinds kind, string program, int port)
    {
        if (kind == NetworkKinds.None)
        {
            return FirewallAccess.Unknown;
        }

        var matching = rules.Select(Parse).Where(r => r is not null && r.Matches(program, port)).Select(r => r!).ToList();
        var results = new[] { NetworkKinds.Domain, NetworkKinds.Private, NetworkKinds.Public }.Where(k => kind.HasFlag(k)).Select(k =>
        {
            var here = matching.Where(r => r.Kinds.HasFlag(k)).ToList();
            return here.Any(r => !r.Allows) ? FirewallAccess.Blocked : here.Any(r => r.Allows && !r.Limited) ? FirewallAccess.Allowed : FirewallAccess.NoRule;
        });

        return results.Max();
    }

    private static Rule? Parse(string text)
    {
        var fields = text.Split('|', StringSplitOptions.RemoveEmptyEntries)
            .Select(f => f.Split('=', 2))
            .Where(f => f.Length == 2)
            .ToLookup(f => f[0], f => f[1], StringComparer.OrdinalIgnoreCase);

        string? Value(string name) => fields[name].FirstOrDefault();

        if (Value("Active") != "TRUE" || Value("Dir") != "In" || Value("Protocol") is not (null or _tcp))
        {
            return null;
        }

        var action = Value("Action");

        // A rule for a service or a packaged app never applies to Fenpo, which runs as an ordinary program.
        if (action is not ("Allow" or "Block") || fields.Contains("Svc") || fields.Contains("AppPkgId") || fields.Contains("PFN"))
        {
            return null;
        }

        var ports = fields.Where(g => g.Key.StartsWith("LPort", StringComparison.OrdinalIgnoreCase)).SelectMany(g => g).ToList();
        var kinds = fields["Profile"].Aggregate(NetworkKinds.None, (all, name) => all | name switch
        {
            "Domain" => NetworkKinds.Domain,
            "Private" => NetworkKinds.Private,
            "Public" => NetworkKinds.Public,
            _ => NetworkKinds.None,
        });

        // Only the whole local network counts as "phones may come in"; certain addresses, adapters or users do not.
        var remote = fields.Where(g => g.Key.StartsWith("RA4", StringComparison.OrdinalIgnoreCase)).SelectMany(g => g).ToList();
        var limited = (remote.Count > 0 && !remote.Contains("LocalSubnet")) || fields.Contains("RPort") || fields.Contains("IF") || fields.Contains("LA4") || fields.Contains("LUOwn") || fields.Contains("LUAuth") || fields.Contains("RUAuth") || fields.Contains("RMauth");

        // A refusal of only some addresses says nothing about phones.
        return action == "Block" && limited ? null : new Rule(action == "Allow", kinds == NetworkKinds.None ? NetworkKinds.Domain | NetworkKinds.Private | NetworkKinds.Public : kinds, Value("App"), ports, limited);
    }

    private sealed record Rule(bool Allows, NetworkKinds Kinds, string? Program, IReadOnlyList<string> Ports, bool Limited)
    {
        public bool Matches(string program, int port) => MatchesProgram(program) && (Ports.Count == 0 || Ports.Any(p => Contains(p, port)));

        private bool MatchesProgram(string program) => Program is null || string.Equals(Environment.ExpandEnvironmentVariables(Program), program, StringComparison.OrdinalIgnoreCase);

        private static bool Contains(string range, int port)
        {
            var ends = range.Split('-', 2);
            return int.TryParse(ends[0], out var first) && int.TryParse(ends[^1], out var last) && port >= first && port <= last;
        }
    }
}
