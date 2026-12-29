using Fenpo.Core.Devices;
using Fenpo.Core.Settings;
using Fenpo.Protocol.V1;

namespace Fenpo.Core.Pairing;

/// <summary>
/// Something Fenpo does with a phone, as the list after pairing names it.
/// </summary>
public enum PhoneFeature
{
    /// <summary>Notifications.</summary>
    Notifications,

    /// <summary>Messages.</summary>
    Messages,

    /// <summary>Calls on the PC's screen.</summary>
    Calls,

    /// <summary>Music and what plays.</summary>
    Media,

    /// <summary>Files both ways.</summary>
    Files,

    /// <summary>Shared clipboard.</summary>
    Clipboard,

    /// <summary>The phone's photos.</summary>
    Photos,

    /// <summary>The phone as a camera.</summary>
    Camera,

    /// <summary>The phone's screen.</summary>
    Screen,
}

/// <summary>
/// Whether a feature works.
/// </summary>
public enum FeatureState
{
    /// <summary>Works.</summary>
    Works,

    /// <summary>Needs a step on the phone.</summary>
    NeedsStep,

    /// <summary>Needs Fenpo on the phone.</summary>
    NeedsApp,

    /// <summary>This phone or this PC cannot do it.</summary>
    NotPossible,
}

/// <summary>
/// Works out what a phone can do, from what it announced and what is seen to work.
/// </summary>
public static class PhoneFeatures
{
    /// <summary>
    /// Gets the part of Fenpo a feature belongs to; it is of no use while that is off.
    /// </summary>
    /// <param name="feature">Feature.</param>
    /// <returns>The part, or null for a feature without one.</returns>
    public static AppPart? PartOf(PhoneFeature feature) => feature switch
    {
        PhoneFeature.Notifications => AppPart.Notifications,
        PhoneFeature.Messages => AppPart.Messages,
        PhoneFeature.Calls => AppPart.Calls,
        PhoneFeature.Files or PhoneFeature.Photos => AppPart.Files,
        PhoneFeature.Clipboard => AppPart.Clipboard,
        PhoneFeature.Camera => AppPart.Camera,
        _ => null,
    };

    /// <summary>
    /// Gets every feature with its state, in the order they are shown.
    /// </summary>
    /// <param name="kind">Phone.</param>
    /// <param name="status">Its status.</param>
    /// <param name="offered">What Fenpo on it announced; empty without the app.</param>
    /// <param name="bluetooth">Bluetooth on this PC.</param>
    /// <returns>The features.</returns>
    public static IReadOnlyList<(PhoneFeature Feature, FeatureState State)> Of(PhoneKind kind, PhoneStatus status, IReadOnlyCollection<Capability> offered, BluetoothState bluetooth)
    {
        FeatureState ByApp(Capability capability, FeatureState otherwise = FeatureState.NotPossible) => !status.AppConnected ? FeatureState.NeedsApp : offered.Contains(capability) ? FeatureState.Works : otherwise;

        var radio = bluetooth != BluetoothState.NoAdapter;
        var fromIphone = !radio ? FeatureState.NotPossible : status.NotificationsAvailable ? FeatureState.Works : FeatureState.NeedsStep;
        var iphone = kind == PhoneKind.Iphone;

        return
        [
            (PhoneFeature.Notifications, iphone ? fromIphone : ByApp(Capability.NotificationMirror, FeatureState.NeedsStep)),
            (PhoneFeature.Messages, status.MessagesAvailable ? FeatureState.Works : iphone ? (radio ? FeatureState.NeedsStep : FeatureState.NotPossible) : ByApp(Capability.Messages, FeatureState.NeedsStep)),
            (PhoneFeature.Calls, iphone ? fromIphone : ByApp(Capability.NotificationMirror, FeatureState.NeedsStep)),
            (PhoneFeature.Media, iphone ? (radio && status.BluetoothConnected ? FeatureState.Works : fromIphone) : ByApp(Capability.Media, FeatureState.NeedsStep)),
            (PhoneFeature.Files, ByApp(Capability.FileTransfer)),
            (PhoneFeature.Clipboard, ByApp(Capability.Clipboard)),
            (PhoneFeature.Photos, ByApp(Capability.Photos)),
            (PhoneFeature.Camera, ByApp(Capability.Camera)),
            (PhoneFeature.Screen, ByApp(Capability.ScreenMirror)),
        ];
    }
}
