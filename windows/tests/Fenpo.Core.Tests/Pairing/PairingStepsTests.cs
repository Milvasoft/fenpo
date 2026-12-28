using Fenpo.Core.Devices;
using Fenpo.Core.Pairing;
using static Fenpo.Core.Pairing.PairingStage;
using static Fenpo.Core.Pairing.PairingStepState;

namespace Fenpo.Core.Tests.Pairing;

public sealed class PairingStepsTests
{
    private static readonly PairingSituation _android = new() { Kind = PhoneKind.Android, WithApp = true, Bluetooth = BluetoothState.Running };
    private static readonly PairingSituation _iphoneApp = new() { Kind = PhoneKind.Iphone, WithApp = true, Bluetooth = BluetoothState.Running };
    private static readonly PairingSituation _iphone = new() { Kind = PhoneKind.Iphone, Bluetooth = BluetoothState.Running };

    [Fact]
    public void BeforeTheScanOnlyTheScanIsAsked()
    {
        Check(_android, Unavailable, Current, Pending, Unavailable, Pending, Waiting);
        Check(_iphoneApp, Unavailable, Current, Pending, Pending, Pending, Waiting);

        // Something else is connected already (the iPhone without the app): the scan is still what is missing.
        Check(_iphoneApp with { BluetoothLinked = true, Notifications = true, Messages = true }, Unavailable, Current, Pending, Pending, Pending, Waiting);
    }

    [Fact]
    public void AnAndroidPhoneIsDoneWhenItsAppIsConnected()
    {
        var paired = _android with { Paired = true };
        Check(paired, Unavailable, Done, Current, Unavailable, Pending, Waiting);

        // Over Wi‑Fi only: Bluetooth is offered, not waited for.
        var wifi = paired with { AppConnected = true };
        Check(wifi, Unavailable, Done, StillPossible, Unavailable, StillPossible, Connected);
        Assert.False(PairingSteps.For(wifi).IsComplete);

        var bluetooth = wifi with { BluetoothLinked = true };
        Check(bluetooth, Unavailable, Done, Done, Unavailable, StillPossible, Connected);
        Assert.True(PairingSteps.For(bluetooth).IsComplete);

        Check(bluetooth with { Messages = true }, Unavailable, Done, Done, Unavailable, Done, Connected);
    }

    [Theory]
    [InlineData(BluetoothState.NoAdapter)]
    [InlineData(BluetoothState.Unsuitable)]
    public void AnAndroidPhoneNeedsNoBluetooth(BluetoothState state)
    {
        var connected = _android with { Paired = true, AppConnected = true, Bluetooth = state };

        Check(connected, Unavailable, Done, Unavailable, Unavailable, StillPossible, Connected);
        Assert.True(PairingSteps.For(connected).IsComplete);
    }

    [Fact]
    public void BluetoothThatIsOffCanStillBeTurnedOn() =>
        Check(_android with { Paired = true, AppConnected = true, Bluetooth = BluetoothState.Off }, Unavailable, Done, StillPossible, Unavailable, StillPossible, Connected);

    [Fact]
    public void AnIphoneWithTheAppIsDoneWithTheAppOrNotifications()
    {
        var paired = _iphoneApp with { Paired = true };
        Check(paired, Unavailable, Done, Current, Pending, Pending, Waiting);
        Check(paired with { BluetoothLinked = true }, Unavailable, Done, Done, Current, Pending, Waiting);

        // "Don't allow" for notifications leaves a connected phone, not a waiting screen.
        var refused = paired with { BluetoothLinked = true, AppConnected = true };
        Check(refused, Unavailable, Done, Done, StillPossible, StillPossible, Connected);
        Assert.False(PairingSteps.For(refused).IsComplete);

        var notifications = paired with { BluetoothLinked = true, Notifications = true };
        Check(notifications, Unavailable, Done, Done, Done, StillPossible, Connected);
        Assert.True(PairingSteps.For(notifications).IsComplete);
    }

    [Fact]
    public void WithoutAnAdapterAnIphoneHasOnlyTheApp() =>
        Check(_iphoneApp with { Paired = true, AppConnected = true, Bluetooth = BluetoothState.NoAdapter }, Unavailable, Done, Unavailable, Unavailable, Unavailable, Connected);

    [Fact]
    public void ABrokenBluetoothPairingDoesNotUndoTheApp()
    {
        Check(_iphoneApp with { Paired = true, Broken = true, AppConnected = true }, Unavailable, Done, StillPossible, StillPossible, StillPossible, Connected);
        Check(_iphoneApp with { Paired = true, Broken = true }, Unavailable, Done, Current, Pending, Pending, NeedsRepair);
    }

    [Fact]
    public void WithoutTheAppOneStepComesAfterTheOther()
    {
        Check(_iphone, Current, Pending, Pending, Pending, Pending, Waiting);
        Check(_iphone with { PhonePageOpen = true }, Done, Current, Current, Pending, Pending, Waiting);

        var paired = _iphone with { Paired = true };
        Check(paired, Done, Done, Done, Current, Pending, Waiting);
        Check(paired with { Notifications = true }, Done, Done, Done, Done, StillPossible, Connected);
        Check(paired with { Notifications = true, Messages = true }, Done, Done, Done, Done, Done, Connected);
    }

    [Fact]
    public void ABrokenPairingIsNotAFoundPhone() =>
        Check(_iphone with { Paired = true, Broken = true, Notifications = true }, Done, Current, Current, Pending, Pending, NeedsRepair);

    private static void Check(PairingSituation now, PairingStepState phonePage, PairingStepState pair, PairingStepState bluetooth, PairingStepState notifications, PairingStepState messages, PairingStage stage) =>
        Assert.Equal(new PairingSteps(phonePage, pair, bluetooth, notifications, messages, stage), PairingSteps.For(now));
}
