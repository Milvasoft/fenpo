using Fenpo.Core.Devices;
using Fenpo.Core.Network;
using Fenpo.Core.Pairing;
using Fenpo.Protocol.V1;

namespace Fenpo.Core.Tests.Pairing;

public sealed class PairingFlowTests
{
    private static readonly PairingSteps _waiting = Steps(paired: false);
    private static readonly PairingSteps _paired = Steps(paired: true);
    private static readonly PairingSteps _connected = PairingSteps.For(new PairingSituation { Kind = PhoneKind.Iphone, Paired = true, BluetoothLinked = true, Notifications = true, Bluetooth = BluetoothState.Running });

    [Fact]
    public void AndroidGoesFromTheChoiceToTheCodeAndEndsWhenConnected()
    {
        var flow = new PairingFlow(firstRun: true);
        Assert.Equal(PairingPage.Welcome, flow.Page);
        Assert.False(flow.CanGoBack);

        flow.Begin();
        flow.Choose(PhoneKind.Android, problems: false);
        Assert.Equal(PairingPage.Code, flow.Page);
        Assert.True(flow.WithApp);

        var android = PairingSteps.For(new PairingSituation { Kind = PhoneKind.Android, WithApp = true, Paired = true, AppConnected = true });
        Assert.True(flow.Update(android));
        Assert.Equal(PairingPage.Result, flow.Page);
        Assert.False(flow.CanGoBack);
    }

    [Fact]
    public void IphoneWithoutTheAppGoesOneStepAtATime()
    {
        var flow = new PairingFlow(firstRun: false);
        flow.Choose(PhoneKind.Iphone, problems: false);
        Assert.Equal(PairingPage.IphoneWay, flow.Page);
        flow.ChooseWay(withApp: false);
        Assert.Equal(PairingPage.PhoneBluetooth, flow.Page);
        flow.PhonePageOpen();
        Assert.False(flow.Update(_waiting));
        Assert.True(flow.Update(_paired));
        Assert.Equal(PairingPage.Notifications, flow.Page);
        Assert.True(flow.Update(_connected));
        Assert.Equal(PairingPage.Result, flow.Page);
        Assert.False(flow.Update(_waiting));
    }

    [Fact]
    public void ReadyCheckShowsOnceAndIsSkippedOnTheWayBack()
    {
        var flow = new PairingFlow(firstRun: false);
        flow.Choose(PhoneKind.Iphone, problems: true);
        Assert.Equal(PairingPage.Ready, flow.Page);
        flow.Continue();
        Assert.Equal(PairingPage.IphoneWay, flow.Page);
        flow.Back();
        Assert.Equal(PairingPage.PhoneType, flow.Page);
        flow.Choose(PhoneKind.Android, problems: true);
        Assert.Equal(PairingPage.Code, flow.Page);
    }

    [Fact]
    public void AQuestionIsNotTakenAway()
    {
        var flow = new PairingFlow(firstRun: false);
        flow.Choose(PhoneKind.Iphone, problems: false);
        flow.ChooseWay(withApp: true);

        Assert.False(flow.Update(_connected, asking: true));
        Assert.True(flow.Update(_connected));
    }

    [Theory]
    [InlineData(PairingPage.Code, PhoneKind.Android, true, PairingPage.Code)]
    [InlineData(PairingPage.PcBluetooth, PhoneKind.Iphone, false, PairingPage.PcBluetooth)]
    [InlineData(PairingPage.Ready, PhoneKind.Iphone, false, PairingPage.IphoneWay)]
    [InlineData(PairingPage.Code, PhoneKind.Iphone, false, PairingPage.PhoneType)]
    [InlineData(PairingPage.Notifications, PhoneKind.Android, true, PairingPage.PhoneType)]
    [InlineData(PairingPage.Result, PhoneKind.Iphone, true, PairingPage.PhoneType)]
    public void ComesBackWhereTheUserStopped(PairingPage page, PhoneKind kind, bool withApp, PairingPage expected)
    {
        var flow = new PairingFlow(firstRun: false, new PairingPlace(page, kind, withApp));

        Assert.Equal(expected, flow.Page);

        if (expected != PairingPage.PhoneType)
        {
            Assert.Equal(kind, flow.Kind);
            Assert.True(flow.CanGoBack);
            flow.Back();
            Assert.Equal(PairingPage.PhoneType, flow.Page);
        }
    }

    [Theory]
    [InlineData(null, PhoneKind.Iphone, true)]
    [InlineData(null, PhoneKind.Android, true)]
    [InlineData(null, null, false)]
    [InlineData(PhoneKind.Iphone, PhoneKind.Iphone, true)]
    [InlineData(PhoneKind.Android, PhoneKind.Iphone, false)]
    public void NothingIsLeftOnceThePhoneConnected(PhoneKind? chosen, PhoneKind? connected, bool expected)
    {
        var place = new PairingPlace(PairingPage.PhoneType, chosen);

        Assert.Equal(expected, place.IsFinished(kind => kind == connected));
    }

    [Fact]
    public void FeaturesOfAnIphoneWithoutTheApp()
    {
        var status = new PhoneStatus { State = PhoneConnectionState.Connected, BluetoothConnected = true, NotificationsAvailable = true };
        var features = PhoneFeatures.Of(PhoneKind.Iphone, status, [], BluetoothState.Running).ToDictionary(f => f.Feature, f => f.State);

        Assert.Equal(FeatureState.Works, features[PhoneFeature.Notifications]);
        Assert.Equal(FeatureState.NeedsStep, features[PhoneFeature.Messages]);
        Assert.Equal(FeatureState.Works, features[PhoneFeature.Media]);
        Assert.Equal(FeatureState.NeedsApp, features[PhoneFeature.Files]);
    }

    [Fact]
    public void FeaturesFollowWhatTheAppOffers()
    {
        var status = new PhoneStatus { State = PhoneConnectionState.Connected, AppConnected = true };
        var features = PhoneFeatures.Of(PhoneKind.Android, status, [Capability.FileTransfer, Capability.Clipboard, Capability.NotificationMirror], BluetoothState.NoAdapter).ToDictionary(f => f.Feature, f => f.State);

        Assert.Equal(FeatureState.Works, features[PhoneFeature.Notifications]);
        Assert.Equal(FeatureState.NeedsStep, features[PhoneFeature.Messages]);
        Assert.Equal(FeatureState.Works, features[PhoneFeature.Files]);
        Assert.Equal(FeatureState.NotPossible, features[PhoneFeature.Camera]);
        Assert.Equal(FeatureState.NotPossible, PhoneFeatures.Of(PhoneKind.Iphone, status, [], BluetoothState.NoAdapter)[0].State);
    }

    [Fact]
    public void LastGoodIsTheMomentItStopped()
    {
        var time = new Clock();
        var log = new LastGoodLog(time);
        log.Note(PhoneKind.Android, new PhoneStatus { AppConnected = true });
        time.Now += TimeSpan.FromMinutes(30);
        log.Note(PhoneKind.Android, new PhoneStatus());
        time.Now += TimeSpan.FromMinutes(5);
        log.Note(PhoneKind.Android, new PhoneStatus());

        var seen = log.Of(PhoneKind.Android);
        Assert.Equal(TimeSpan.FromMinutes(5), time.GetUtcNow() - seen[CheckSubject.PhoneApp]);
        Assert.False(seen.ContainsKey(CheckSubject.PhoneBluetooth));
        Assert.Empty(log.Of(PhoneKind.Iphone));
    }

    private static PairingSteps Steps(bool paired) => PairingSteps.For(new PairingSituation { Kind = PhoneKind.Iphone, PhonePageOpen = true, Paired = paired, BluetoothLinked = paired, Bluetooth = BluetoothState.Running });

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 29, 8, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => Now;
    }
}
