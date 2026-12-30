using Fenpo.Core.Network;

namespace Fenpo.Core.Tests.Network;

public sealed class FirewallRulesTests
{
    private const string _program = @"C:\Program Files\WindowsApps\Fenpo\Fenpo.exe";
    private const string _allow = @"v2.33|Action=Allow|Active=TRUE|Dir=In|Protocol=6|Profile=Private|App=C:\Program Files\WindowsApps\Fenpo\fenpo.exe|Name=Fenpo|";

    [Fact]
    public void RuleForTheProgramLetsPhonesInOnlyOnItsNetworks()
    {
        Assert.Equal(FirewallAccess.Allowed, Evaluate(NetworkKinds.Private, _allow));
        Assert.Equal(FirewallAccess.NoRule, Evaluate(NetworkKinds.Public, _allow));
        Assert.Equal(FirewallAccess.NoRule, Evaluate(NetworkKinds.Private | NetworkKinds.Public, _allow));
        Assert.Equal(FirewallAccess.Unknown, Evaluate(NetworkKinds.None, _allow));
    }

    [Fact]
    public void RefusalOverridesPermission()
    {
        var refused = _allow.Replace("Allow", "Block", StringComparison.Ordinal);

        Assert.Equal(FirewallAccess.Blocked, Evaluate(NetworkKinds.Private, _allow, refused));
        Assert.Equal(FirewallAccess.Allowed, Evaluate(NetworkKinds.Private, _allow, refused.Replace("TRUE", "FALSE", StringComparison.Ordinal)));
    }

    [Theory]
    [InlineData("LPort=5000", false)]
    [InlineData("LPort=50000", true)]
    [InlineData("LPort2_10=49990-50010", true)]
    [InlineData("LPort=RPC", false)]
    [InlineData("LPort=50000|RA4=LocalSubnet", true)]
    [InlineData("LPort=50000|RA4=10.0.0.7", false)]
    [InlineData("LPort=50000|IF={guid}", false)]
    [InlineData("LPort=50000|Svc=Spooler", false)]
    [InlineData("LPort=50000|AppPkgId=S-1-15-2-1", false)]
    public void PortRulesCountOnlyWhenTheyFitTheWholeLocalNetwork(string fields, bool allowed) => Assert.Equal(
        allowed ? FirewallAccess.Allowed : FirewallAccess.NoRule,
        Evaluate(NetworkKinds.Public, $"v2.31|Action=Allow|Active=TRUE|Dir=In|Protocol=6|{fields}|Name=x|"));

    [Theory]
    [InlineData("v2.31|Action=Allow|Active=TRUE|Dir=Out|Protocol=6|Name=x|")]
    [InlineData("v2.31|Action=Allow|Active=TRUE|Dir=In|Protocol=17|Name=x|")]
    [InlineData("v2.31|Action=Block|Active=TRUE|Dir=In|Protocol=6|RA4=10.0.0.7|Name=x|")]
    [InlineData("v2.31|Action=Allow|Active=TRUE|Dir=In|App=C:\\other.exe|Name=x|")]
    [InlineData("not a rule")]
    [InlineData("")]
    public void OtherRulesDoNotCount(string rule) => Assert.Equal(FirewallAccess.NoRule, Evaluate(NetworkKinds.Private, rule));

    private static FirewallAccess Evaluate(NetworkKinds kinds, params string[] rules) => FirewallRules.Evaluate(rules, kinds, _program, 50000);
}
