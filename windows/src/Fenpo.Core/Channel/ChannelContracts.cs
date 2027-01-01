using Fenpo.Protocol.V1;

namespace Fenpo.Core.Channel;

/// <summary>
/// A phone paired with the Fenpo app (Wi‑Fi pairing, S5): its id, name, the BLE channel key the PC gave it and the
/// fingerprint of the certificate it used, pinned for every later TLS connection.
/// </summary>
/// <param name="DeviceId">Phone's PairingRequest.device_id.</param>
/// <param name="Name">Phone's name.</param>
/// <param name="BleKey">PairingResult.ble_channel_key (32 bytes).</param>
/// <param name="CertificateSha256">SHA-256 of the phone's TLS certificate (DER), lower-case hex.</param>
/// <param name="Platform">The phone's platform from pairing or its Hello; unspecified for records from before.</param>
public sealed record PairedAppDevice(string DeviceId, string Name, byte[] BleKey, string CertificateSha256 = "", DevicePlatform Platform = DevicePlatform.Unspecified);

/// <summary>
/// Phones paired with the Fenpo app.
/// </summary>
public interface IPairedAppDevices
{
    /// <summary>
    /// Gets the paired phones.
    /// </summary>
    IReadOnlyList<PairedAppDevice> All { get; }

    /// <summary>
    /// Adds or replaces a paired phone.
    /// </summary>
    /// <param name="device">Phone.</param>
    void Save(PairedAppDevice device);

    /// <summary>
    /// Forgets a paired phone; its certificate and key no longer open anything.
    /// </summary>
    /// <param name="deviceId">Phone id.</param>
    void Remove(string deviceId);
}

/// <summary>
/// Counters for the BLE channel's nonces. The PC's send counter must never repeat for a key, across restarts too; the
/// last counter accepted from each phone guards against replays.
/// </summary>
public interface IBleCounters
{
    /// <summary>
    /// Gets the next send counter for a phone's key.
    /// </summary>
    /// <param name="deviceId">Phone id.</param>
    /// <returns>A counter never returned before for this phone.</returns>
    ulong NextSend(string deviceId);

    /// <summary>
    /// Accepts a received counter if it is newer than every one before.
    /// </summary>
    /// <param name="deviceId">Phone id.</param>
    /// <param name="counter">Counter from the nonce.</param>
    /// <returns>False for a replayed or old message.</returns>
    bool TryAcceptReceived(string deviceId, ulong counter);

    /// <summary>
    /// Starts both counters over for a phone that just got a new key (nonces only have to be unique per key).
    /// </summary>
    /// <param name="deviceId">Phone id.</param>
    void Reset(string deviceId);

    /// <summary>
    /// Gets a value indicating whether a phone's counters are lost: nothing more can be sent or accepted with its key, and
    /// the phone has to pair again.
    /// </summary>
    /// <param name="deviceId">Phone id.</param>
    /// <returns>True when it has to pair again.</returns>
    bool IsLost(string deviceId) => false;
}

/// <summary>
/// What the PC says about itself in Hello.
/// </summary>
/// <param name="DeviceId">Stable PC id.</param>
/// <param name="DeviceName">PC name.</param>
/// <param name="AppVersion">Fenpo version.</param>
/// <param name="OsVersion">Windows version.</param>
/// <param name="Model">Hardware model, if known.</param>
public sealed record PcIdentity(string DeviceId, string DeviceName, string AppVersion, string OsVersion, string Model)
{
    /// <summary>
    /// The PC's full name, written the way Bluetooth shows it. Android up to Fenpo 1.0.5 finds the PC only when upper
    /// and lower case agree too, and Windows uses its short name, in capitals, for Bluetooth.
    /// </summary>
    /// <param name="fullName">Full name (DNS host name).</param>
    /// <param name="shortName">Short name (NetBIOS), cut after 15 characters.</param>
    public static string NameLikeBluetooth(string fullName, string shortName) => string.Equals(fullName, shortName, StringComparison.OrdinalIgnoreCase) ? shortName : fullName;

    /// <summary>
    /// Gets or sets a value indicating whether the user lets the phone see this PC's screen; only then the PC offers it.
    /// </summary>
    public bool ScreenAllowed { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether a phone may ask the user to allow the screen (CAPABILITY_PC_SCREEN_ASK).
    /// </summary>
    public bool ScreenAskable { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the phone may be a game controller here (CAPABILITY_PAD).
    /// </summary>
    public bool PadAllowed { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the PC can add a screen for the phone (CAPABILITY_EXTRA_SCREEN).
    /// </summary>
    public bool ExtraScreen { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the phone may ask which page is open here (CAPABILITY_OPEN_ITEM).
    /// </summary>
    public bool PageAllowed { get; set; }
}

/// <summary>
/// Builds the PC's Hello, the same on the BLE and the Wi‑Fi channel.
/// </summary>
public static class PcHello
{
    /// <summary>
    /// Creates the PC's Hello.
    /// </summary>
    /// <param name="identity">PC identity.</param>
    /// <returns>The Hello message.</returns>
    public static Hello Create(PcIdentity identity)
    {
        var hello = Common(identity);

        if (identity.ScreenAllowed)
        {
            hello.Capabilities.Add(Capability.PcScreen);
            hello.Capabilities.Add(Capability.PcPointer);

            if (identity.ExtraScreen)
            {
                hello.Capabilities.Add(Capability.ExtraScreen);
            }
        }

        if (identity.ScreenAskable)
        {
            hello.Capabilities.Add(Capability.PcScreenAsk);
        }

        if (identity.PadAllowed)
        {
            hello.Capabilities.Add(Capability.Pad);
        }

        if (identity.PageAllowed)
        {
            hello.Capabilities.Add(Capability.OpenItem);
        }

        return hello;
    }

    /// <summary>
    /// Creates this PC's Hello for another PC of the user.
    /// </summary>
    /// <param name="identity">PC identity.</param>
    /// <returns>The Hello message.</returns>
    public static Hello CreateForPc(PcIdentity identity) => new()
    {
        DeviceId = identity.DeviceId,
        DeviceName = identity.DeviceName,
        Platform = DevicePlatform.Windows,
        AppVersion = identity.AppVersion,
        ProtocolVersions = { 1 },
        Capabilities = { Capability.PcLink, Capability.Clipboard, Capability.InputEdges },
        OsVersion = identity.OsVersion,
    };

    private static Hello Common(PcIdentity identity) => new()
    {
        DeviceId = identity.DeviceId,
        DeviceName = identity.DeviceName,
        Platform = DevicePlatform.Windows,
        AppVersion = identity.AppVersion,
        ProtocolVersions = { 1 },
        Capabilities =
        {
            Capability.DeviceState,
            Capability.Clipboard,
            Capability.OpenUrl,
            Capability.Ring,
            Capability.LockPc,
            Capability.FileTransfer,
            Capability.NotificationMirror,
            Capability.Media,
            Capability.ScreenMirror,
            Capability.Camera,
            Capability.PcInput,
            Capability.Messages,
            Capability.PcNotifications,
            Capability.FileProvider,
            Capability.PhoneFolders,
            Capability.Capture,
            Capability.Photos,
            Capability.Hotspot,
            Capability.PhotoAlbums,
            Capability.PhotoBackup,
            Capability.PcCommands,
            Capability.Notes,
            Capability.PcLoad,
            Capability.TransferPause,
            Capability.SessionResume,
            Capability.Throw,
        },
        OsVersion = identity.OsVersion,
        Model = identity.Model,
    };
}
