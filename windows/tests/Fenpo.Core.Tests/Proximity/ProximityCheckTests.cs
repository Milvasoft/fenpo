using Fenpo.Core.Devices;
using Fenpo.Core.Proximity;

namespace Fenpo.Core.Tests.Proximity;

public sealed class ProximityCheckTests
{
    private static readonly PhoneStatus _away = new() { State = PhoneConnectionState.Disconnected };
    private static readonly PhoneStatus _wifi = new() { State = PhoneConnectionState.Connected, WifiConnected = true };

    [Fact]
    public void NamesTheFirstThingInTheWay()
    {
        Assert.Equal(ProximityReadiness.NoPhone, ProximityCheck.Read(PhoneStatus.Unknown, bluetoothOn: false, onBluetooth: false, hasSignal: false));
        Assert.Equal(ProximityReadiness.BluetoothOff, ProximityCheck.Read(_wifi, bluetoothOn: false, onBluetooth: false, hasSignal: false));
        Assert.Equal(ProximityReadiness.WifiOnly, ProximityCheck.Read(_wifi, bluetoothOn: true, onBluetooth: false, hasSignal: true));
        Assert.Equal(ProximityReadiness.NotConnected, ProximityCheck.Read(_away, bluetoothOn: true, onBluetooth: false, hasSignal: false));
        Assert.Equal(ProximityReadiness.NoSignal, ProximityCheck.Read(_wifi, bluetoothOn: true, onBluetooth: true, hasSignal: false));
        Assert.Equal(ProximityReadiness.Ready, ProximityCheck.Read(_wifi, bluetoothOn: true, onBluetooth: true, hasSignal: true));
    }
}
