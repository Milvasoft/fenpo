namespace Fenpo.Core.Devices;

/// <summary>
/// What Bluetooth on this PC can do for Fenpo right now: whether phones find the Fenpo channel, and if not, why.
/// </summary>
public enum BluetoothState
{
    /// <summary>Not known yet: Fenpo just started or asks again.</summary>
    Starting,

    /// <summary>The Fenpo channel is up and phones can find this PC.</summary>
    Running,

    /// <summary>The Fenpo channel is up, but Windows keeps stopping its advertisement, for example because another program
    /// advertises. New phones cannot find this PC; one that is connected stays.</summary>
    Hidden,

    /// <summary>Bluetooth is turned off.</summary>
    Off,

    /// <summary>This PC has no Bluetooth adapter.</summary>
    NoAdapter,

    /// <summary>The adapter cannot act as a peripheral, so Fenpo on the phone has no Bluetooth channel. What the iPhone
    /// offers without the app still works.</summary>
    Unsuitable,

    /// <summary>Starting the channel failed; Fenpo keeps trying.</summary>
    Retrying,

    /// <summary>The user ended the connection on purpose; Fenpo does not try until they connect again.</summary>
    Paused,
}
