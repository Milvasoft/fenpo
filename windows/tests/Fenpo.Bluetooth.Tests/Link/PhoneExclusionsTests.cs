using Fenpo.Bluetooth.Link;
using Fenpo.Core.Settings;
using Fenpo.Transport.Tests;

namespace Fenpo.Bluetooth.Tests.Link;

public sealed class PhoneExclusionsTests
{
    private const string _phone = "BluetoothLE#BluetoothLE00:11:22:33:44:55-aa:bb:cc:dd:ee:ff";

    private readonly TestClock _clock = new();
    private readonly MemorySettings _settings = new();
    private readonly PhoneExclusions _exclusions;

    public PhoneExclusionsTests()
    {
        _exclusions = new PhoneExclusions(_settings, _clock);
    }

    [Fact]
    public void AnAndroidHelloExcludesAtOnceAndOnce()
    {
        _exclusions.OnAndroidHello(_phone);
        _exclusions.OnAndroidHello(_phone.ToUpperInvariant());

        Assert.Equal([_phone], _exclusions.Ids);
    }

    [Fact]
    public void OneDiscoveryWithoutIphoneServicesNeverExcludes()
    {
        Assert.Equal(DiscoveryVerdict.AskAgain, Without(complete: true, encrypted: true));
        Assert.Empty(_exclusions.Ids);
    }

    [Fact]
    public void TwoSuchDiscoveriesAMinuteApartExclude()
    {
        Without(complete: true, encrypted: true);
        _clock.Advance(TimeSpan.FromSeconds(59));
        Assert.Equal(DiscoveryVerdict.Keep, Without(complete: true, encrypted: true));
        Assert.Empty(_exclusions.Ids);

        _clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(DiscoveryVerdict.NotAnIphone, Without(complete: true, encrypted: true));
        Assert.Equal([_phone], _exclusions.Ids);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public void UnencryptedOrCutOffDiscoveriesDoNotCount(bool complete, bool encrypted)
    {
        for (var i = 0; i < 5; i++)
        {
            Assert.Equal(DiscoveryVerdict.Keep, Without(complete, encrypted));
            _clock.Advance(TimeSpan.FromMinutes(2));
        }

        Assert.Empty(_exclusions.Ids);

        // They do not make the first one that counts the second either.
        Assert.Equal(DiscoveryVerdict.AskAgain, Without(complete: true, encrypted: true));
    }

    [Fact]
    public void IphoneServicesClearTheSuspicion()
    {
        Without(complete: true, encrypted: true);
        _clock.Advance(TimeSpan.FromMinutes(2));

        Assert.Equal(DiscoveryVerdict.Keep, _exclusions.OnDiscovery(_phone, hasIphoneServices: true, complete: true, encrypted: true));
        Assert.Equal(DiscoveryVerdict.AskAgain, Without(complete: true, encrypted: true));
        Assert.Empty(_exclusions.Ids);
    }

    [Fact]
    public void ForgettingEmptiesTheListAndStartsOver()
    {
        _exclusions.OnAndroidHello(_phone);
        Without(complete: true, encrypted: true);
        _exclusions.Clear();

        Assert.Empty(_exclusions.Ids);

        _clock.Advance(TimeSpan.FromMinutes(2));
        Assert.Equal(DiscoveryVerdict.AskAgain, Without(complete: true, encrypted: true));
    }

    [Fact]
    public void ANewPairingTakesOnlyThatPhoneOffTheList()
    {
        _exclusions.OnAndroidHello(_phone);
        _exclusions.OnAndroidHello("other");
        _exclusions.Remove(_phone.ToUpperInvariant());

        Assert.Equal(["other"], _exclusions.Ids);
    }

    [Fact]
    public void AnUpdateEmptiesTheListOnce()
    {
        _settings.Update(s => s with { NonApplePhoneIds = [_phone] });
        _exclusions.CleanAfterUpdate();

        Assert.Empty(_exclusions.Ids);

        _exclusions.OnAndroidHello(_phone);
        _exclusions.CleanAfterUpdate();

        Assert.Equal([_phone], _exclusions.Ids);
    }

    private DiscoveryVerdict Without(bool complete, bool encrypted) => _exclusions.OnDiscovery(_phone, hasIphoneServices: false, complete, encrypted);

    private sealed class MemorySettings : ISettingsStore
    {
        public event EventHandler<AppSettings>? Changed;

        public AppSettings Current { get; private set; } = new();

        public void Update(Func<AppSettings, AppSettings> change)
        {
            Current = change(Current);
            Changed?.Invoke(this, Current);
        }
    }
}
