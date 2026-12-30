using Fenpo.Core.Channel;
using Fenpo.Core.Devices;
using Fenpo.Core.Network;

namespace Fenpo.Core.Tests.Network;

public sealed class ConnectionCheckTests
{
    private static readonly DateTimeOffset _now = new(2026, 12, 29, 9, 0, 0, TimeSpan.Zero);

    private static readonly ConnectionFacts _iphone = new()
    {
        HasNetwork = true,
        Networks = NetworkKinds.Private,
        Firewall = FirewallAccess.Allowed,
        Bluetooth = BluetoothState.Running,
        Kind = PhoneKind.Iphone,
        HasApp = true,
        Phone = new PhoneStatus { State = PhoneConnectionState.Connected, BluetoothConnected = true, AppConnected = true, WifiConnected = true, NotificationsAvailable = true, MessagesAvailable = true, Name = "Ayşe’nin iPhone’u" },
    };

    private static readonly ConnectionFacts _android = _iphone with
    {
        Kind = PhoneKind.Android,
        Phone = new PhoneStatus { State = PhoneConnectionState.Connected, AppConnected = true, WifiConnected = true, HasAppPhone = true },
    };

    [Fact]
    public void EverythingFineIsSaidSo()
    {
        Assert.Equal(CheckVerdict.Good, Verdict(_iphone));
        Assert.All(ConnectionCheck.Lines(_iphone), line => Assert.Equal(CheckState.Good, line.State));
        Assert.Equal(CheckVerdict.Good, Verdict(_android));
    }

    [Fact]
    public void AnIphoneWhoseAppSleepsIsNoFault()
    {
        var asleep = _iphone with { Phone = _iphone.Phone with { AppConnected = false, WifiConnected = false } };

        Assert.Equal((CheckState.Neutral, CheckResult.AppAsleep), (Of(asleep, CheckSubject.PhoneApp).State, Of(asleep, CheckSubject.PhoneApp).Result));
        Assert.Equal(CheckVerdict.Good, Verdict(asleep));

        var away = asleep with { Phone = asleep.Phone with { BluetoothConnected = false, State = PhoneConnectionState.Disconnected } };

        Assert.Equal(CheckResult.AppAway, Of(away, CheckSubject.PhoneApp).Result);
        Assert.Equal(CheckVerdict.NotConnected, Verdict(away));
    }

    [Fact]
    public void APcThatPhonesCannotFindIsSaidBeforePairing()
    {
        var facts = _iphone with { Bluetooth = BluetoothState.Hidden };

        Assert.Equal([CheckResult.BluetoothHidden], ConnectionCheck.BeforePairing(facts).Select(l => l.Result));
        Assert.Equal(CheckVerdict.Partly, Verdict(facts));
    }

    [Fact]
    public void WithoutAPhoneOnlyThePcIsLookedAt()
    {
        var facts = new ConnectionFacts { HasNetwork = true, Firewall = FirewallAccess.NoRule, Networks = NetworkKinds.Public, Bluetooth = BluetoothState.Off };

        Assert.Equal(CheckVerdict.NoPhone, Verdict(facts));
        Assert.Equal([CheckResult.NetworkGood, CheckResult.FirewallPublic, CheckResult.BluetoothOff], ConnectionCheck.Lines(facts).Select(l => l.Result));
        Assert.Equal([CheckFix.AllowInFirewall, CheckFix.TurnOnBluetooth], ConnectionCheck.BeforePairing(facts).Select(l => l.Fix));
    }

    [Fact]
    public void FirewallIsNotBlamedWhileThePhoneIsOnWifiNorWhenItCannotBeRead()
    {
        Assert.Equal(CheckResult.FirewallGood, Of(_iphone with { Firewall = FirewallAccess.NoRule }, CheckSubject.Firewall).Result);

        var away = _iphone with { Firewall = FirewallAccess.Unknown, Phone = _iphone.Phone with { WifiConnected = false } };
        Assert.Equal(CheckState.Neutral, Of(away, CheckSubject.Firewall).State);
        Assert.Equal(CheckState.Bad, Of(away with { Firewall = FirewallAccess.Blocked }, CheckSubject.Firewall).State);
        Assert.DoesNotContain(ConnectionCheck.Lines(away with { HasNetwork = false }), l => l.Subject == CheckSubject.Firewall);
    }

    [Fact]
    public void IphoneWithoutTheAppIsNotCalledAFault()
    {
        var facts = _iphone with { HasApp = false, Phone = _iphone.Phone with { AppConnected = false, WifiConnected = false } };

        Assert.Equal(CheckVerdict.Good, Verdict(facts));
        Assert.Equal(CheckResult.AppNotUsed, Of(facts, CheckSubject.PhoneApp).Result);
    }

    [Fact]
    public void AndroidAwayIsNotConnectedAndIsNotAskedForABluetoothPairing()
    {
        var facts = _android with { Phone = new PhoneStatus { State = PhoneConnectionState.Disconnected, HasAppPhone = true }, LastGood = new Dictionary<CheckSubject, DateTimeOffset> { [CheckSubject.PhoneApp] = _now.AddMinutes(-12) } };

        Assert.Equal(CheckVerdict.NotConnected, Verdict(facts));
        Assert.DoesNotContain(ConnectionCheck.Lines(facts), l => l.Subject == CheckSubject.PhoneBluetooth);
        Assert.Equal(_now.AddMinutes(-12), Of(facts, CheckSubject.PhoneApp).LastGood);
    }

    [Theory]
    [InlineData(PhoneConnectionState.BrokenBond, CheckResult.PhoneBluetoothBroken, CheckFix.Repair)]
    [InlineData(PhoneConnectionState.Unstable, CheckResult.PhoneBluetoothUnstable, CheckFix.None)]
    [InlineData(PhoneConnectionState.Disconnected, CheckResult.PhoneBluetoothAway, CheckFix.None)]
    public void IphoneLinkSaysWhatIsWrong(PhoneConnectionState state, CheckResult result, CheckFix fix)
    {
        var line = Of(_iphone with { Phone = new PhoneStatus { State = state } }, CheckSubject.PhoneBluetooth);

        Assert.Equal((result, fix), (line.Result, line.Fix));
    }

    [Fact]
    public void LostIdentityCoversTheOtherLosses()
    {
        var lines = ConnectionCheck.Lines(_iphone with { IdentityLost = true, PhonesLost = true, CountersLost = true });

        Assert.Equal([CheckResult.IdentityLost], lines.Where(l => l.Subject == CheckSubject.Storage).Select(l => l.Result));
        Assert.Equal(CheckResult.CountersLost, Of(_iphone with { CountersLost = true }, CheckSubject.Storage).Result);
    }

    [Fact]
    public void PhoneLinkMattersOnlyForAnIphone()
    {
        Assert.Equal(CheckVerdict.Partly, Verdict(_iphone with { PhoneLinkRunning = true }));
        Assert.Equal(CheckVerdict.Good, Verdict(_android with { PhoneLinkRunning = true }));
    }

    [Fact]
    public void ReportHasStatesButNoName()
    {
        var report = ConnectionCheck.Report(_iphone with { RoundTrip = TimeSpan.FromMilliseconds(8), Firewall = FirewallAccess.Off }, "1.0.15", "Windows 10.0.26300", _now);

        Assert.Contains("Fenpo 1.0.15", report);
        Assert.Contains("8 ms", report);
        Assert.Contains("- Notifications: Good", report);
        Assert.DoesNotContain("Ayşe", report);
    }

    [Fact]
    public void AnOlderSideIsNamedAndEqualOnesAreNot()
    {
        Assert.DoesNotContain(ConnectionCheck.Lines(_iphone), l => l.Subject == CheckSubject.Version);
        Assert.Equal((CheckState.Warning, CheckResult.PhoneIsOlder), (Of(_iphone with { Older = OlderSide.Phone }, CheckSubject.Version).State, Of(_iphone with { Older = OlderSide.Phone }, CheckSubject.Version).Result));
        Assert.Equal(CheckResult.PcIsOlder, Of(_iphone with { Older = OlderSide.Pc }, CheckSubject.Version).Result);
    }

    [Fact]
    public void FirewallRepairOpensOnlyFenposPortsToTheLocalNetwork()
    {
        var command = FirewallRepair.Command(@"C:\Program Files\WindowsApps\Fenpo\Fenpo.exe", 50123, 53317);

        Assert.Contains("protocol=TCP localport=50123,53317 remoteip=localsubnet", command);
        Assert.Contains("protocol=UDP localport=53317 remoteip=localsubnet", command);
        Assert.Contains("remoteip=localsubnet,100.64.0.0/10", FirewallRepair.Command(@"C:\Fenpo.exe", 50123, null, ["100.64.0.0/10", "any & calc"]));
        Assert.DoesNotContain("calc", FirewallRepair.Command(@"C:\Fenpo.exe", 50123, null, ["any & calc"]));
        Assert.DoesNotContain("UDP", FirewallRepair.Command(@"C:\Fenpo.exe", 50123, null));
        Assert.Throws<ArgumentException>(() => FirewallRepair.Command("C:\\x\" & calc \"", 50123, null));
        Assert.Throws<ArgumentException>(() => FirewallRepair.Command(@"C:\Fenpo.exe", 0, null));
    }

    private static CheckVerdict Verdict(ConnectionFacts facts) => ConnectionCheck.Verdict(facts, ConnectionCheck.Lines(facts));

    private static CheckLine Of(ConnectionFacts facts, CheckSubject subject) => ConnectionCheck.Lines(facts).First(l => l.Subject == subject);
}
