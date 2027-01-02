using System.Text.Json.Serialization;
using Fenpo.Core.Commands;
using Fenpo.Core.Devices;
using Fenpo.Core.Sync;

namespace Fenpo.Core.Settings;

/// <summary>
/// Appearance choice shared by the main window, the tray flyout and the island.
/// </summary>
public enum AppTheme
{
    /// <summary>
    /// Follow the Windows light or dark setting.
    /// </summary>
    System,

    /// <summary>
    /// Always light.
    /// </summary>
    Light,

    /// <summary>
    /// Always dark.
    /// </summary>
    Dark,
}

/// <summary>
/// User settings, persisted as JSON in the package's local folder.
/// </summary>
public sealed record AppSettings
{
    /// <summary>
    /// Language tag used when <see cref="Language"/> follows the system.
    /// </summary>
    public const string SystemLanguage = "system";

    /// <summary>
    /// Gets the appearance.
    /// </summary>
    public AppTheme Theme { get; init; } = AppTheme.System;

    /// <summary>
    /// Gets the user interface language: <see cref="SystemLanguage"/> or a tag of <see cref="AppLanguages"/>.
    /// </summary>
    public string Language { get; init; } = SystemLanguage;

    /// <summary>
    /// Gets a value indicating whether iPhone notifications appear as Windows notifications.
    /// </summary>
    public bool ShowNotifications { get; init; } = true;

    /// <summary>
    /// Gets the phone apps that showed a notification, and how each one's appear.
    /// </summary>
    public IReadOnlyList<Notifications.PhoneAppRule> PhoneApps { get; init; } = [];

    /// <summary>
    /// Gets a value indicating whether Windows notifications only name the app, for screens others can see.
    /// </summary>
    public bool HideNotificationText { get; init; }

    /// <summary>
    /// Gets a value indicating whether no Windows notifications appear between <see cref="QuietFrom"/> and <see cref="QuietTo"/>.
    /// </summary>
    public bool QuietHours { get; init; }

    /// <summary>
    /// Gets when the quiet hours start.
    /// </summary>
    public TimeOnly QuietFrom { get; init; } = new(22, 0);

    /// <summary>
    /// Gets when the quiet hours end.
    /// </summary>
    public TimeOnly QuietTo { get; init; } = new(8, 0);

    /// <summary>
    /// Gets a value indicating whether a one-time code goes to the clipboard by itself; otherwise a button copies it.
    /// </summary>
    public bool CopyCodes { get; init; }

    /// <summary>
    /// Gets a value indicating whether the notifications of the last days are kept on this PC after they were cleared.
    /// </summary>
    public bool KeepNotificationHistory { get; init; }

    /// <summary>
    /// Gets a value indicating whether Fenpo says when the phone's battery is low.
    /// </summary>
    public bool LowBatteryAlert { get; init; } = true;

    /// <summary>
    /// Gets a value indicating whether Fenpo says when the phone has been away for a while.
    /// </summary>
    public bool AwayAlert { get; init; }

    /// <summary>
    /// Gets a value indicating whether Fenpo's windows are left out of screen sharing and screenshots.
    /// </summary>
    public bool HideFromCapture { get; init; }

    /// <summary>
    /// Gets a value indicating whether incoming calls appear in the island.
    /// </summary>
    public bool ShowIncomingCalls { get; init; } = true;

    /// <summary>
    /// Gets a value indicating whether the PC rings while the phone rings for a call.
    /// </summary>
    public bool RingForCalls { get; init; } = true;

    /// <summary>
    /// Gets a value indicating whether the Windows clipboard is shared with the phone.
    /// </summary>
    public bool ShareClipboard { get; init; } = true;

    /// <summary>
    /// Gets a value indicating whether keyboard media keys control the phone.
    /// </summary>
    public bool MediaControl { get; init; } = true;

    /// <summary>
    /// Gets a value indicating whether the PC locks when the phone moves away.
    /// </summary>
    public bool ProximityLock { get; init; } = true;

    /// <summary>
    /// Gets the averaged signal strength below which the phone counts as away.
    /// </summary>
    public int ProximityThresholdDbm { get; init; } = -80;

    /// <summary>
    /// Gets how long the phone has to stay away before the PC locks.
    /// </summary>
    public int ProximityDelaySeconds { get; init; } = 30;

    /// <summary>
    /// Gets a value indicating whether Fenpo notifications go quiet while the phone is in a Focus mode.
    /// </summary>
    public bool FocusSync { get; init; } = true;

    /// <summary>
    /// Gets a value indicating whether incoming calls pause media playing on the PC.
    /// </summary>
    public bool PauseMediaDuringCalls { get; init; } = true;

    /// <summary>
    /// Gets the iPhone lens Fenpo Camera uses.
    /// </summary>
    public CameraLens CameraLens { get; init; } = CameraLens.Wide;

    /// <summary>
    /// Gets a value indicating whether Fenpo Kamera and the Camera page's preview show the picture mirrored (flipped
    /// horizontally). The PC flips it, so it works the same for both phones.
    /// </summary>
    public bool CameraMirrored { get; init; }

    /// <summary>
    /// Gets a value indicating whether the phone's camera sends a 4K picture where it can. Off until the user turns it on:
    /// it warms the phone and needs a good Wi‑Fi.
    /// </summary>
    public bool CameraIn4K { get; init; }

    /// <summary>
    /// Gets the folder for files received from the phone, or null for Downloads\Fenpo.
    /// </summary>
    public string? IncomingFolder { get; init; }

    /// <summary>
    /// Gets how a photo thrown from the phone comes in (<see cref="Motion.ThrowAnimations"/>). A text, so an id this version
    /// does not know costs only the animation and not the whole file.
    /// </summary>
    public string ThrowAnimation { get; init; } = Motion.ThrowAnimations.Default;

    /// <summary>
    /// Gets a value indicating whether the PC takes the photos and videos the phone backs up. The switch that starts it
    /// is on the phone.
    /// </summary>
    public bool PhotoBackup { get; init; } = true;

    /// <summary>
    /// Gets the folder of the photo backup, or null for Pictures\Fenpo.
    /// </summary>
    public string? PhotoBackupFolder { get; init; }

    /// <summary>
    /// Gets the Bluetooth LE device id of the phone Fenpo uses, or null to pick the paired iPhone by itself.
    /// </summary>
    public string? PhoneDeviceId { get; init; }

    /// <summary>
    /// Gets which phone the pages show when both an iPhone and an Android phone are paired; null picks the iPhone first.
    /// </summary>
    public PhoneKind? ActivePhone { get; init; }

    /// <summary>
    /// Gets the id of the Android phone the pages show when several are paired; null means the one paired last.
    /// </summary>
    public string? AndroidInUse { get; init; }

    /// <summary>
    /// Gets the id of the phone the user carries, for the lock and the alert when it leaves; null picks the first.
    /// </summary>
    public string? CarriedPhone { get; init; }

    /// <summary>
    /// Gets the Bluetooth LE ids of phones that said Hello as Android on the Fenpo channel or proved twice to have no
    /// iPhone services. The iPhone link (ANCS, AMS) never picks them, even though they are paired phones too. A phone
    /// leaves the list when it is paired in Windows again, and all do when the iPhone is forgotten.
    /// </summary>
    public IReadOnlyList<string> NonApplePhoneIds { get; init; } = [];

    /// <summary>
    /// Gets a value indicating whether <see cref="NonApplePhoneIds"/> was emptied once, since versions up to 1.0.14
    /// could put an iPhone on it for good.
    /// </summary>
    public bool PhoneListsCleaned { get; init; }

    /// <summary>
    /// Gets the Bluetooth LE ids of paired iPhones that no longer have this PC's bond. Connecting to one makes it ask its
    /// user to pair again every time, so Fenpo leaves it alone for the rest of the run, until Windows forgets it, it is
    /// forgotten in Fenpo, or its Fenpo app says hello over an encrypted channel.
    /// </summary>
    public IReadOnlyList<string> BrokenPhoneIds { get; init; } = [];

    /// <summary>
    /// Gets a value indicating whether the PC's notifications from the picked apps go to the phone.
    /// </summary>
    public bool PcNotificationsToPhone { get; init; }

    /// <summary>
    /// Gets a value indicating whether the PC's notifications that come while the phone is away go to it once it is back.
    /// </summary>
    public bool PcNotificationsHeld { get; init; }

    /// <summary>
    /// Gets the apps that showed notifications on the PC, and whether each one's go to the phone.
    /// </summary>
    public IReadOnlyList<PcNotificationApp> PcNotificationApps { get; init; } = [];

    /// <summary>
    /// Gets what the phone in use can start on this PC. Empty until the user adds something.
    /// </summary>
    public IReadOnlyList<PcCommandEntry> PcCommands { get; init; } = [];

    /// <summary>
    /// Gets the PC folders the phone can browse (its Files app, Android's file picker).
    /// </summary>
    public IReadOnlyList<SharedFolder> SharedFolders { get; init; } = [];

    /// <summary>
    /// Gets a value indicating whether LocalSend apps on the network see this PC and can send it files.
    /// </summary>
    public bool LocalSendVisible { get; init; } = true;

    /// <summary>
    /// Gets a value indicating whether paired phones may connect through the user's own VPN (Tailscale, WireGuard...), so
    /// from anywhere.
    /// </summary>
    public bool VpnConnections { get; init; } = true;

    /// <summary>
    /// Gets what the phone's controller presses on the keyboard while the PC has no driver for a real one. Empty for
    /// Fenpo's own choice.
    /// </summary>
    public IReadOnlyList<Input.PadKeyChoice> PadKeys { get; init; } = [];

    /// <summary>
    /// Gets a value indicating whether the phone's controller is always a keyboard and mouse here, even with the driver.
    /// </summary>
    public bool PadAsKeys { get; init; }

    /// <summary>
    /// Gets the program that receives the iPhone's screen mirroring, when the user pointed at one (DECISIONS #84).
    /// </summary>
    public string ScreenReceiver { get; init; } = string.Empty;

    /// <summary>
    /// Gets a value indicating whether the sound of the phone's calls comes to the PC (DECISIONS #80). Off until the user
    /// turns it on.
    /// </summary>
    public bool CallsOnPc { get; init; }

    /// <summary>
    /// Gets a value indicating whether a paired phone may move the pointer, press keys and type text on this PC
    /// (touchpad and keyboard). Off until the user allows it; with <see cref="PcScreenOnPhone"/> it is one <see cref="PhoneControl"/>.
    /// </summary>
    public bool PcInputEnabled { get; init; }

    /// <summary>
    /// Gets a value indicating whether the phone may ask which page is open in the browser here. It only learns it when its
    /// user asks, and never of a private window.
    /// </summary>
    public bool TellsOpenPage { get; init; } = true;

    /// <summary>
    /// Gets a value indicating whether the phone may show this PC's screen. Off until the user allows it.
    /// </summary>
    public bool PcScreenOnPhone { get; init; }

    /// <summary>
    /// Gets the phones that may also use the lock screen, Windows Hello and Windows' question for administrator rights
    /// (DECISIONS #102), by their id. Each one is allowed on its own, and only while the system helper is installed.
    /// </summary>
    public IReadOnlyList<string> SystemWindowsPhones { get; init; } = [];

    /// <summary>
    /// Gets a value indicating whether the PC's speakers are quiet while the phone plays the PC's sound.
    /// </summary>
    public bool QuietWhileOnPhone { get; init; } = true;

    /// <summary>
    /// Gets the speakers Fenpo muted for that; turned on again at the next start when Fenpo ended in between.
    /// </summary>
    public string? MutedSpeakers { get; init; }

    /// <summary>
    /// Gets where the user's phones, tablets and other PCs stand around this PC's screens; the mouse goes over where they
    /// touch. Null until <see cref="PhoneSide"/> and <see cref="PcRow"/> were taken over.
    /// </summary>
    public IReadOnlyList<Input.DevicePlace>? DeviceLayout { get; init; }

    /// <summary>
    /// Gets the phone's side from before <see cref="DeviceLayout"/>; only read once.
    /// </summary>
    public Input.ScreenSide PhoneSide { get; init; }

    /// <summary>
    /// Gets the row of PCs from before <see cref="DeviceLayout"/>, from the left; only read once.
    /// </summary>
    public IReadOnlyList<string> PcRow { get; init; } = [];

    /// <summary>
    /// Gets the TLS port of the Fenpo control server, kept so paired phones find it again; 0 until first start.
    /// </summary>
    public int ControlPort { get; init; }

    /// <summary>
    /// Gets this PC's stable id for the Fenpo protocol (Hello.device_id, the QR's id), created on first run.
    /// </summary>
    public string? PcId { get; init; }

    /// <summary>
    /// Gets a value indicating whether the first-run pairing wizard has been completed or skipped.
    /// </summary>
    public bool SetupCompleted { get; init; }

    /// <summary>
    /// Gets where the user put off connecting a phone; the home page offers to go on from there. Null when nothing was
    /// put off.
    /// </summary>
    public Pairing.PairingPlace? PairingLeftAt { get; init; }

    /// <summary>
    /// Gets the Fenpo version this PC first ran, kept so that people who used Fenpo while it was free keep what they
    /// had if features become paid later.
    /// </summary>
    public string? FirstVersion { get; init; }

    /// <summary>
    /// Gets when this PC first ran Fenpo (see <see cref="FirstVersion"/>).
    /// </summary>
    public DateTimeOffset? FirstRunAt { get; init; }

    /// <summary>
    /// Gets the last news the user closed (<see cref="WhatsNew.Edition"/>).
    /// </summary>
    public int NewsSeen { get; init; }

    /// <summary>
    /// Gets a value indicating whether the box for dropping files stays on the desktop.
    /// </summary>
    public bool DropBox { get; init; }

    /// <summary>
    /// Gets where the user put the box, from the left; null for the corner.
    /// </summary>
    public int? DropBoxX { get; init; }

    /// <summary>
    /// Gets where the user put the box, from the top; null for the corner.
    /// </summary>
    public int? DropBoxY { get; init; }

    /// <summary>
    /// Gets the folders that are kept the same on an Android phone and here.
    /// </summary>
    public IReadOnlyList<SyncedPair> SyncedFolders { get; init; } = [];

    /// <summary>
    /// Gets the parts of the menu in the user's order and which are off; empty until the user arranges them. Read it
    /// through <see cref="Arrangement"/>.
    /// </summary>
    public IReadOnlyList<ArrangedItem> MenuParts { get; init; } = [];

    /// <summary>
    /// Gets the cards of the home page in the user's order and which are hidden; empty until the user arranges them.
    /// </summary>
    public IReadOnlyList<ArrangedItem> HomeCards { get; init; } = [];

    /// <summary>
    /// Gets the buttons of the home page's shortcuts in the user's order and which are hidden; empty until the user arranges them.
    /// </summary>
    public IReadOnlyList<ArrangedItem> Shortcuts { get; init; } = [];

    /// <summary>
    /// Gets a value indicating whether the clipboard is shared: its switch and its part are on.
    /// </summary>
    [JsonIgnore]
    public bool ClipboardShared => ShareClipboard && IsOn(AppPart.Clipboard);

    /// <summary>
    /// Gets a value indicating whether LocalSend apps see this PC: its switch and the files are on.
    /// </summary>
    [JsonIgnore]
    public bool LocalSendOn => LocalSendVisible && IsOn(AppPart.Files);

    /// <summary>
    /// Gets a value indicating whether the PC takes the phone's photo backup: its switch and the files are on.
    /// </summary>
    [JsonIgnore]
    public bool TakesPhotoBackup => PhotoBackup && IsOn(AppPart.Files);

    /// <summary>
    /// Whether a part of Fenpo works. One that is off has no place in the menu and does nothing.
    /// </summary>
    /// <param name="part">Part.</param>
    /// <returns>True unless the user turned it off.</returns>
    public bool IsOn(AppPart part) => MenuParts.All(i => i.Shown || i.Id != part.ToString());
}

/// <summary>
/// iPhone lenses for Fenpo Camera.
/// </summary>
public enum CameraLens
{
    /// <summary>Main (wide) lens.</summary>
    Wide,

    /// <summary>Ultra wide lens.</summary>
    UltraWide,

    /// <summary>Front camera.</summary>
    Front,
}
