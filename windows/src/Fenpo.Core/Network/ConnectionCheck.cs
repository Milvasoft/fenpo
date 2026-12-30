using System.Globalization;
using System.Text;
using Fenpo.Core.Channel;
using Fenpo.Core.Devices;

namespace Fenpo.Core.Network;

/// <summary>
/// What a line of the connection check looks at.
/// </summary>
public enum CheckSubject
{
    /// <summary>Fenpo's own files.</summary>
    Storage,

    /// <summary>The PC's network.</summary>
    Network,

    /// <summary>Windows Firewall.</summary>
    Firewall,

    /// <summary>Bluetooth on the PC.</summary>
    Bluetooth,

    /// <summary>Phone Link, which takes the same Bluetooth services.</summary>
    PhoneLink,

    /// <summary>The phone's Bluetooth connection.</summary>
    PhoneBluetooth,

    /// <summary>Fenpo on the phone.</summary>
    PhoneApp,

    /// <summary>Whether both sides run a Fenpo of the same age.</summary>
    Version,

    /// <summary>The phone's notifications.</summary>
    Notifications,

    /// <summary>The phone's messages.</summary>
    Messages,
}

/// <summary>
/// How a line of the connection check came out.
/// </summary>
public enum CheckState
{
    /// <summary>Works.</summary>
    Good,

    /// <summary>Not known, or not needed. Says something without calling for anything.</summary>
    Neutral,

    /// <summary>Works in part, or may be the cause.</summary>
    Warning,

    /// <summary>Keeps something from working.</summary>
    Bad,
}

/// <summary>
/// What the user can do about a line with one click.
/// </summary>
public enum CheckFix
{
    /// <summary>Nothing here; the text says what to do, if anything.</summary>
    None,

    /// <summary>Open Windows' network settings.</summary>
    OpenNetworkSettings,

    /// <summary>Let phones on the local network through the firewall.</summary>
    AllowInFirewall,

    /// <summary>Turn Bluetooth on.</summary>
    TurnOnBluetooth,

    /// <summary>Close Phone Link.</summary>
    ClosePhoneLink,

    /// <summary>Remove the broken pairing and pair again.</summary>
    Repair,

    /// <summary>Open the pairing screens.</summary>
    Pair,
}

/// <summary>
/// What a line says. The app has a text for each.
/// </summary>
public enum CheckResult
{
    /// <summary>Settings were damaged and started over.</summary>
    SettingsLost,

    /// <summary>The PC's identity was damaged; every phone has to pair again.</summary>
    IdentityLost,

    /// <summary>A paired phone's entry was damaged.</summary>
    PhonesLost,

    /// <summary>The phone's Bluetooth counters are lost; it has to pair again.</summary>
    CountersLost,

    /// <summary>The PC is on a local network.</summary>
    NetworkGood,

    /// <summary>The PC is on no local network.</summary>
    NetworkMissing,

    /// <summary>Phones get through.</summary>
    FirewallGood,

    /// <summary>No rule lets phones in.</summary>
    FirewallNoRule,

    /// <summary>No rule lets phones in, and Windows takes this network for a public one.</summary>
    FirewallPublic,

    /// <summary>A rule refuses phones.</summary>
    FirewallBlocked,

    /// <summary>Could not be read.</summary>
    FirewallUnknown,

    /// <summary>Phones find this PC over Bluetooth.</summary>
    BluetoothGood,

    /// <summary>Bluetooth is starting.</summary>
    BluetoothStarting,

    /// <summary>The user ended the connection on purpose.</summary>
    BluetoothPaused,

    /// <summary>Bluetooth is off.</summary>
    BluetoothOff,

    /// <summary>No Bluetooth adapter.</summary>
    BluetoothMissing,

    /// <summary>The adapter cannot be found by phones.</summary>
    BluetoothUnsuitable,

    /// <summary>Windows keeps stopping the advertisement.</summary>
    BluetoothHidden,

    /// <summary>Phone Link is running.</summary>
    PhoneLinkRunning,

    /// <summary>The phone is connected over Bluetooth.</summary>
    PhoneBluetoothGood,

    /// <summary>The phone is not in reach over Bluetooth.</summary>
    PhoneBluetoothAway,

    /// <summary>The phone keeps dropping.</summary>
    PhoneBluetoothUnstable,

    /// <summary>The phone no longer has this PC's pairing.</summary>
    PhoneBluetoothBroken,

    /// <summary>Fenpo on the phone is connected over Wi‑Fi.</summary>
    AppOnWifi,

    /// <summary>Fenpo on the phone is connected through a VPN.</summary>
    AppOnVpn,

    /// <summary>Fenpo on the phone is connected over Bluetooth only.</summary>
    AppOnBluetooth,

    /// <summary>Fenpo on the phone is not connected.</summary>
    AppAway,

    /// <summary>The iPhone is there over Bluetooth while iOS lets its Fenpo sleep.</summary>
    AppAsleep,

    /// <summary>The iPhone is used without the app.</summary>
    AppNotUsed,

    /// <summary>Fenpo on the phone is older and lacks features.</summary>
    PhoneIsOlder,

    /// <summary>Fenpo on the PC is older and lacks features.</summary>
    PcIsOlder,

    /// <summary>Notifications arrive.</summary>
    NotificationsGood,

    /// <summary>The iPhone does not share its notifications.</summary>
    NotificationsRefused,

    /// <summary>They come once the phone is connected.</summary>
    NotificationsWaiting,

    /// <summary>Messages are accessible.</summary>
    MessagesGood,

    /// <summary>Messages are not shared (optional).</summary>
    MessagesOff,
}

/// <summary>
/// One line of the connection check.
/// </summary>
/// <param name="Subject">What it looks at.</param>
/// <param name="State">How it came out.</param>
/// <param name="Result">What it says.</param>
/// <param name="Fix">What the user can do.</param>
/// <param name="LastGood">When it last worked, while it does not.</param>
public sealed record CheckLine(CheckSubject Subject, CheckState State, CheckResult Result, CheckFix Fix = CheckFix.None, DateTimeOffset? LastGood = null);

/// <summary>
/// The outcome of the whole check.
/// </summary>
public enum CheckVerdict
{
    /// <summary>No phone is paired.</summary>
    NoPhone,

    /// <summary>Everything works.</summary>
    Good,

    /// <summary>The phone is connected, but something does not work.</summary>
    Partly,

    /// <summary>The phone is not connected.</summary>
    NotConnected,
}

/// <summary>
/// What is known about the PC and the phone when the check runs.
/// </summary>
public sealed record ConnectionFacts
{
    /// <summary>Gets a value indicating whether the settings file was damaged beyond repair.</summary>
    public bool SettingsLost { get; init; }

    /// <summary>Gets a value indicating whether the PC has a new identity that no phone knows.</summary>
    public bool IdentityLost { get; init; }

    /// <summary>Gets a value indicating whether a paired phone's entry was damaged.</summary>
    public bool PhonesLost { get; init; }

    /// <summary>Gets a value indicating whether the phone's Bluetooth counters are lost.</summary>
    public bool CountersLost { get; init; }

    /// <summary>Gets a value indicating whether the PC has a LAN address.</summary>
    public bool HasNetwork { get; init; }

    /// <summary>Gets what Windows takes the network for.</summary>
    public NetworkKinds Networks { get; init; }

    /// <summary>Gets what the firewall does.</summary>
    public FirewallAccess Firewall { get; init; }

    /// <summary>Gets a value indicating whether the user has messages turned on in Fenpo.</summary>
    public bool MessagesUsed { get; init; } = true;

    /// <summary>Gets a value indicating whether Fenpo listens on another port than phones and rules know.</summary>
    public bool OtherPort { get; init; }

    /// <summary>Gets the state of Bluetooth on the PC.</summary>
    public BluetoothState Bluetooth { get; init; }

    /// <summary>Gets a value indicating whether Phone Link is running.</summary>
    public bool PhoneLinkRunning { get; init; }

    /// <summary>Gets which phone is looked at.</summary>
    public PhoneKind Kind { get; init; }

    /// <summary>Gets its status.</summary>
    public PhoneStatus Phone { get; init; } = PhoneStatus.Unknown;

    /// <summary>Gets a value indicating whether Fenpo on the phone was ever paired with this PC.</summary>
    public bool HasApp { get; init; }

    /// <summary>Gets a value indicating whether Fenpo on the phone is on the Bluetooth channel.</summary>
    public bool AppOnBluetooth { get; init; }

    /// <summary>Gets how long the phone took to answer over Wi‑Fi the last time it was asked.</summary>
    public TimeSpan? RoundTrip { get; init; }

    /// <summary>Gets which side runs an older Fenpo, as far as the phone's Hello tells.</summary>
    public OlderSide Older { get; init; }

    /// <summary>Gets when each subject last worked since Fenpo started.</summary>
    public IReadOnlyDictionary<CheckSubject, DateTimeOffset> LastGood { get; init; } = new Dictionary<CheckSubject, DateTimeOffset>();
}

/// <summary>
/// Turns what is known into lines a user can act on, and into a report without personal content.
/// </summary>
public static class ConnectionCheck
{
    private static readonly CheckSubject[] _aboutPc = [CheckSubject.Storage, CheckSubject.Network, CheckSubject.Firewall, CheckSubject.Bluetooth, CheckSubject.PhoneLink];

    /// <summary>
    /// Works out the lines, in the order they are shown.
    /// </summary>
    /// <param name="facts">What is known.</param>
    /// <returns>The lines. Without a paired phone only those about the PC.</returns>
    public static IReadOnlyList<CheckLine> Lines(ConnectionFacts facts)
    {
        var lines = new List<CheckLine>();
        lines.AddRange(Storage(facts));
        lines.Add(facts.HasNetwork ? new(CheckSubject.Network, CheckState.Good, CheckResult.NetworkGood) : new(CheckSubject.Network, CheckState.Bad, CheckResult.NetworkMissing, CheckFix.OpenNetworkSettings));

        if (facts.HasNetwork)
        {
            lines.Add(Firewall(facts));
        }

        lines.Add(Bluetooth(facts.Bluetooth));

        // Two programs asking the iPhone for its notifications get in each other's way; an Android phone does not care.
        if (facts.PhoneLinkRunning && facts.Kind == PhoneKind.Iphone)
        {
            lines.Add(new(CheckSubject.PhoneLink, CheckState.Warning, CheckResult.PhoneLinkRunning, CheckFix.ClosePhoneLink));
        }

        if (facts.Phone.State == PhoneConnectionState.NotPaired)
        {
            return lines;
        }

        if (facts.Kind == PhoneKind.Iphone)
        {
            lines.Add(IphoneLink(facts.Phone));
        }

        lines.Add(App(facts));

        if (facts.Older != OlderSide.None)
        {
            lines.Add(new(CheckSubject.Version, CheckState.Warning, facts.Older == OlderSide.Phone ? CheckResult.PhoneIsOlder : CheckResult.PcIsOlder));
        }

        lines.Add(Notifications(facts));

        if (facts.MessagesUsed)
        {
            lines.Add(facts.Phone.MessagesAvailable ? new(CheckSubject.Messages, CheckState.Good, CheckResult.MessagesGood) : new(CheckSubject.Messages, CheckState.Neutral, CheckResult.MessagesOff));
        }

        return [.. lines.Select(l => l.State != CheckState.Good && facts.LastGood.TryGetValue(l.Subject, out var at) ? l with { LastGood = at } : l)];
    }

    /// <summary>
    /// Gets the lines about the PC that need attention before a phone is paired.
    /// </summary>
    /// <param name="facts">What is known.</param>
    /// <returns>Lines that are not fine.</returns>
    public static IReadOnlyList<CheckLine> BeforePairing(ConnectionFacts facts) => [.. Lines(facts).Where(l => _aboutPc.Contains(l.Subject) && l.Subject != CheckSubject.Storage && l.State is CheckState.Bad or CheckState.Warning)];

    /// <summary>
    /// Sums the lines up.
    /// </summary>
    /// <param name="facts">What is known.</param>
    /// <param name="lines">Its lines.</param>
    /// <returns>The verdict.</returns>
    public static CheckVerdict Verdict(ConnectionFacts facts, IReadOnlyList<CheckLine> lines) => facts.Phone.State == PhoneConnectionState.NotPaired ? CheckVerdict.NoPhone
        : !facts.Phone.AppConnected && !facts.Phone.BluetoothConnected ? CheckVerdict.NotConnected
        : lines.Any(l => l.State is CheckState.Bad or CheckState.Warning) ? CheckVerdict.Partly
        : CheckVerdict.Good;

    /// <summary>
    /// Gets the lines as text for someone who helps. Names, addresses, keys, phone numbers and message texts are not
    /// among the facts, so they cannot be in it.
    /// </summary>
    /// <param name="facts">What is known.</param>
    /// <param name="appVersion">Fenpo's version.</param>
    /// <param name="osVersion">Windows' version.</param>
    /// <param name="now">Time of the report.</param>
    /// <returns>The report, in English for every language.</returns>
    public static string Report(ConnectionFacts facts, string appVersion, string osVersion, DateTimeOffset now)
    {
        var lines = Lines(facts);
        var text = new StringBuilder();
        text.AppendLine(CultureInfo.InvariantCulture, $"Fenpo {appVersion}, {osVersion}, {now.ToUniversalTime():yyyy-MM-dd HH:mm} UTC");
        text.AppendLine(CultureInfo.InvariantCulture, $"Result: {Verdict(facts, lines)}");

        if (facts.Phone.State != PhoneConnectionState.NotPaired)
        {
            text.AppendLine(CultureInfo.InvariantCulture, $"Phone: {facts.Kind}, {facts.Phone.ModelIdentifier ?? "model unknown"}, {facts.Phone.OsVersion ?? "OS unknown"}, {facts.Phone.State}, app {(facts.HasApp ? "paired" : "not used")}");
        }

        text.AppendLine(CultureInfo.InvariantCulture, $"Network: {facts.Networks}, firewall {facts.Firewall}{(facts.OtherPort ? ", replacement port" : string.Empty)}");

        if (facts.RoundTrip is { } roundTrip)
        {
            text.AppendLine(CultureInfo.InvariantCulture, $"Wi-Fi answer: {roundTrip.TotalMilliseconds:0} ms");
        }

        foreach (var line in lines)
        {
            text.Append(CultureInfo.InvariantCulture, $"- {line.Subject}: {line.State}, {line.Result}");
            text.AppendLine(line.LastGood is { } at ? string.Create(CultureInfo.InvariantCulture, $", last worked {(now - at).TotalMinutes:0} min ago") : string.Empty);
        }

        return text.ToString();
    }

    private static IEnumerable<CheckLine> Storage(ConnectionFacts facts)
    {
        if (facts.IdentityLost)
        {
            // Covers the phones' entries and counters too: every phone pairs again.
            yield return new(CheckSubject.Storage, CheckState.Bad, CheckResult.IdentityLost, CheckFix.Pair);
        }
        else if (facts.PhonesLost)
        {
            yield return new(CheckSubject.Storage, CheckState.Bad, CheckResult.PhonesLost, CheckFix.Pair);
        }
        else if (facts.CountersLost)
        {
            yield return new(CheckSubject.Storage, CheckState.Bad, CheckResult.CountersLost, CheckFix.Pair);
        }

        if (facts.SettingsLost)
        {
            yield return new(CheckSubject.Storage, CheckState.Warning, CheckResult.SettingsLost);
        }
    }

    private static CheckLine Firewall(ConnectionFacts facts) => facts.Firewall switch
    {
        FirewallAccess.Allowed or FirewallAccess.Off => new(CheckSubject.Firewall, CheckState.Good, CheckResult.FirewallGood),

        // A phone that is on Wi‑Fi got through, whatever the rules seem to say.
        _ when facts.Phone.WifiConnected => new(CheckSubject.Firewall, CheckState.Good, CheckResult.FirewallGood),
        FirewallAccess.Blocked => new(CheckSubject.Firewall, CheckState.Bad, CheckResult.FirewallBlocked, CheckFix.AllowInFirewall),
        FirewallAccess.NoRule => new(CheckSubject.Firewall, CheckState.Bad, facts.Networks.HasFlag(NetworkKinds.Public) ? CheckResult.FirewallPublic : CheckResult.FirewallNoRule, CheckFix.AllowInFirewall),
        _ => new(CheckSubject.Firewall, CheckState.Neutral, CheckResult.FirewallUnknown),
    };

    private static CheckLine Bluetooth(BluetoothState state) => state switch
    {
        BluetoothState.Running => new(CheckSubject.Bluetooth, CheckState.Good, CheckResult.BluetoothGood),
        BluetoothState.Hidden => new(CheckSubject.Bluetooth, CheckState.Warning, CheckResult.BluetoothHidden),
        BluetoothState.Off => new(CheckSubject.Bluetooth, CheckState.Bad, CheckResult.BluetoothOff, CheckFix.TurnOnBluetooth),
        BluetoothState.NoAdapter => new(CheckSubject.Bluetooth, CheckState.Bad, CheckResult.BluetoothMissing),
        BluetoothState.Paused => new(CheckSubject.Bluetooth, CheckState.Warning, CheckResult.BluetoothPaused),
        BluetoothState.Unsuitable => new(CheckSubject.Bluetooth, CheckState.Warning, CheckResult.BluetoothUnsuitable),
        _ => new(CheckSubject.Bluetooth, CheckState.Neutral, CheckResult.BluetoothStarting),
    };

    private static CheckLine IphoneLink(PhoneStatus phone) => phone.State switch
    {
        PhoneConnectionState.BrokenBond => new(CheckSubject.PhoneBluetooth, CheckState.Bad, CheckResult.PhoneBluetoothBroken, CheckFix.Repair),
        PhoneConnectionState.Unstable => new(CheckSubject.PhoneBluetooth, CheckState.Warning, CheckResult.PhoneBluetoothUnstable),
        _ when phone.BluetoothConnected => new(CheckSubject.PhoneBluetooth, CheckState.Good, CheckResult.PhoneBluetoothGood),
        _ => new(CheckSubject.PhoneBluetooth, CheckState.Bad, CheckResult.PhoneBluetoothAway),
    };

    private static CheckLine App(ConnectionFacts facts) => facts.Phone.WifiConnected ? new(CheckSubject.PhoneApp, CheckState.Good, facts.Phone.OverVpn ? CheckResult.AppOnVpn : CheckResult.AppOnWifi)
        : facts.Phone.AppConnected || facts.AppOnBluetooth ? new(CheckSubject.PhoneApp, CheckState.Good, CheckResult.AppOnBluetooth)
        // iOS puts apps that are not on the screen to sleep. The iPhone itself is there, so that is no fault.
        : facts.HasApp && facts.Kind == PhoneKind.Iphone && facts.Phone.BluetoothConnected ? new(CheckSubject.PhoneApp, CheckState.Neutral, CheckResult.AppAsleep)
        : facts.HasApp || facts.Kind == PhoneKind.Android ? new(CheckSubject.PhoneApp, CheckState.Bad, CheckResult.AppAway)
        : new(CheckSubject.PhoneApp, CheckState.Neutral, CheckResult.AppNotUsed, CheckFix.Pair);

    // An Android phone sends its notifications through the app.
    private static CheckLine Notifications(ConnectionFacts facts)
    {
        var arrive = facts.Kind == PhoneKind.Iphone ? facts.Phone.NotificationsAvailable : facts.Phone.AppConnected;
        return arrive ? new(CheckSubject.Notifications, CheckState.Good, CheckResult.NotificationsGood)
            : facts.Phone.NotificationsRefused ? new(CheckSubject.Notifications, CheckState.Bad, CheckResult.NotificationsRefused)
            : new(CheckSubject.Notifications, CheckState.Neutral, CheckResult.NotificationsWaiting);
    }
}
