using Fenpo.Core.Devices;

namespace Fenpo.Core.Pairing;

/// <summary>
/// State of one step on the way to a connected phone.
/// </summary>
public enum PairingStepState
{
    /// <summary>Not reached yet.</summary>
    Pending,

    /// <summary>What the user has to do now. At most one step is current.</summary>
    Current,

    /// <summary>Seen to be done.</summary>
    Done,

    /// <summary>The phone is connected without it; it can be done now or later.</summary>
    StillPossible,

    /// <summary>Not part of this pairing: this kind of phone does not have it or this PC cannot do it.</summary>
    Unavailable,
}

/// <summary>
/// Where a pairing stands as a whole.
/// </summary>
public enum PairingStage
{
    /// <summary>A step still has to be done before the phone is of use.</summary>
    Waiting,

    /// <summary>The phone is connected. Steps may still be possible.</summary>
    Connected,

    /// <summary>The phone's Bluetooth pairing exists on one side only and has to be made again.</summary>
    NeedsRepair,
}

/// <summary>
/// What is known about the phone being connected and about this PC.
/// </summary>
public sealed record PairingSituation
{
    /// <summary>Gets which phone is being connected. Its own status counts, not that of the phone in use.</summary>
    public required PhoneKind Kind { get; init; }

    /// <summary>Gets a value indicating whether Fenpo on the phone is used (QR code), not only Windows Bluetooth.</summary>
    public bool WithApp { get; init; }

    /// <summary>Gets a value indicating whether the user said that the phone shows its Bluetooth page. Fenpo cannot see
    /// that itself; only the way without the app has this step.</summary>
    public bool PhonePageOpen { get; init; }

    /// <summary>Gets a value indicating whether the phone is paired: through the QR code with the app, in Windows
    /// without it.</summary>
    public bool Paired { get; init; }

    /// <summary>Gets a value indicating whether the phone refuses the Bluetooth pairing this PC still has.</summary>
    public bool Broken { get; init; }

    /// <summary>Gets a value indicating whether Fenpo on the phone is connected, on any path.</summary>
    public bool AppConnected { get; init; }

    /// <summary>Gets a value indicating whether the phone is connected over Bluetooth.</summary>
    public bool BluetoothLinked { get; init; }

    /// <summary>Gets a value indicating whether the iPhone shares its notifications.</summary>
    public bool Notifications { get; init; }

    /// <summary>Gets a value indicating whether messages are accessible.</summary>
    public bool Messages { get; init; }

    /// <summary>Gets what Bluetooth on this PC can do.</summary>
    public BluetoothState Bluetooth { get; init; }
}

/// <summary>
/// The steps of connecting a phone and what they add up to. An Android phone is connected as soon as Fenpo on it is,
/// over Wi‑Fi or Bluetooth; an iPhone when Fenpo on it is or it shares its notifications. What is left then is offered,
/// not waited for: a screen that waits for something the phone never does cannot be finished.
/// </summary>
/// <param name="PhonePage">Open the Bluetooth page on the phone (without the app only).</param>
/// <param name="Pair">Pair: scan the code, or pair in Windows.</param>
/// <param name="Bluetooth">Confirm the Bluetooth pairing. Without the app the same as <paramref name="Pair"/>.</param>
/// <param name="Notifications">Share notifications (iPhone; an Android phone asks for it in its own app).</param>
/// <param name="Messages">Allow messages.</param>
/// <param name="Stage">The whole.</param>
public sealed record PairingSteps(
    PairingStepState PhonePage,
    PairingStepState Pair,
    PairingStepState Bluetooth,
    PairingStepState Notifications,
    PairingStepState Messages,
    PairingStage Stage)
{
    /// <summary>
    /// Works out the steps.
    /// </summary>
    /// <param name="now">What is known.</param>
    /// <returns>The steps.</returns>
    public static PairingSteps For(PairingSituation now)
    {
        var iphone = now.Kind == PhoneKind.Iphone;
        var hasRadio = now.Bluetooth != BluetoothState.NoAdapter;

        // With the app the QR code pairs, and works over Wi‑Fi whatever Bluetooth does.
        var paired = now.Paired && (now.WithApp || !now.Broken);
        var connected = paired && (now.AppConnected || (iphone && now.Notifications));

        var phonePage = now.WithApp ? PairingStepState.Unavailable
            : paired || now.PhonePageOpen || now.Broken ? PairingStepState.Done
            : PairingStepState.Current;
        var pair = paired ? PairingStepState.Done
            : phonePage == PairingStepState.Current ? PairingStepState.Pending
            : PairingStepState.Current;
        var bluetooth = !now.WithApp ? pair
            : !paired ? PairingStepState.Pending
            : now.BluetoothLinked ? PairingStepState.Done
            : !hasRadio || now.Bluetooth == BluetoothState.Unsuitable ? PairingStepState.Unavailable
            : connected ? PairingStepState.StillPossible
            : PairingStepState.Current;
        var notifications = !iphone ? PairingStepState.Unavailable
            : paired && now.Notifications ? PairingStepState.Done
            : !hasRadio ? PairingStepState.Unavailable
            : connected ? PairingStepState.StillPossible
            : bluetooth == PairingStepState.Done ? PairingStepState.Current
            : PairingStepState.Pending;
        var messages = paired && now.Messages ? PairingStepState.Done
            : iphone && !hasRadio ? PairingStepState.Unavailable
            : connected ? PairingStepState.StillPossible
            : PairingStepState.Pending;
        var stage = connected ? PairingStage.Connected : now.Broken ? PairingStage.NeedsRepair : PairingStage.Waiting;

        return new PairingSteps(phonePage, pair, bluetooth, notifications, messages, stage);
    }

    /// <summary>
    /// Gets a value indicating whether nothing worth staying for is left: only messages, which are optional, may be
    /// open.
    /// </summary>
    public bool IsComplete => Stage == PairingStage.Connected && Bluetooth != PairingStepState.StillPossible && Notifications != PairingStepState.StillPossible;
}
