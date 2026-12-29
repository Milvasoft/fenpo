using Fenpo.Core.Devices;

namespace Fenpo.Core.Proximity;

/// <summary>
/// Whether locking when the phone leaves can work right now.
/// </summary>
public enum ProximityReadiness
{
    /// <summary>It works.</summary>
    Ready,

    /// <summary>No phone is paired.</summary>
    NoPhone,

    /// <summary>The PC's Bluetooth is off or missing; distance is only known over Bluetooth.</summary>
    BluetoothOff,

    /// <summary>The Android phone is connected over Wi‑Fi only, which reaches the whole home.</summary>
    WifiOnly,

    /// <summary>The phone is not connected, so there is nothing to measure until it comes back.</summary>
    NotConnected,

    /// <summary>The phone is connected but no signal strength has come in yet.</summary>
    NoSignal,
}

/// <summary>
/// Finds out why the proximity lock would not work.
/// </summary>
public static class ProximityCheck
{
    /// <summary>
    /// Reads the state.
    /// </summary>
    /// <param name="phone">Status of the phone in use.</param>
    /// <param name="bluetoothOn">Whether the PC's Bluetooth is on.</param>
    /// <param name="onBluetooth">Whether the phone is connected over Bluetooth in any way.</param>
    /// <param name="hasSignal">Whether a signal strength came in lately.</param>
    /// <returns>The first thing in the way.</returns>
    public static ProximityReadiness Read(PhoneStatus phone, bool bluetoothOn, bool onBluetooth, bool hasSignal)
    {
        if (phone.State == PhoneConnectionState.NotPaired)
        {
            return ProximityReadiness.NoPhone;
        }

        if (!bluetoothOn)
        {
            return ProximityReadiness.BluetoothOff;
        }

        if (!onBluetooth)
        {
            return phone.WifiConnected ? ProximityReadiness.WifiOnly : ProximityReadiness.NotConnected;
        }

        return hasSignal ? ProximityReadiness.Ready : ProximityReadiness.NoSignal;
    }
}
