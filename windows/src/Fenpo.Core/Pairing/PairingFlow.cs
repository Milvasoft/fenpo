using Fenpo.Core.Devices;

namespace Fenpo.Core.Pairing;

/// <summary>
/// A screen of the pairing wizard. Each asks one thing.
/// </summary>
public enum PairingPage
{
    /// <summary>What Fenpo does (first run only).</summary>
    Welcome,

    /// <summary>iPhone or Android.</summary>
    PhoneType,

    /// <summary>What on this PC stands in the way; shown only when something does.</summary>
    Ready,

    /// <summary>iPhone: with or without the app.</summary>
    IphoneWay,

    /// <summary>The QR code, the question about the phone that read it, and why it failed.</summary>
    Code,

    /// <summary>iPhone without the app: open its Bluetooth page.</summary>
    PhoneBluetooth,

    /// <summary>iPhone without the app: pair in Windows.</summary>
    PcBluetooth,

    /// <summary>iPhone without the app: allow notification sharing.</summary>
    Notifications,

    /// <summary>What works now.</summary>
    Result,
}

/// <summary>
/// Where the user stopped, kept so the wizard opens there again.
/// </summary>
/// <param name="Page">Screen.</param>
/// <param name="Kind">Chosen phone, if any.</param>
/// <param name="WithApp">Whether the app is used.</param>
public sealed record PairingPlace(PairingPage Page, PhoneKind? Kind = null, bool WithApp = false)
{
    /// <summary>
    /// Whether the phone got connected without the wizard. Before a phone was chosen, any connected phone is the one.
    /// </summary>
    /// <param name="isConnected">Whether a phone of a kind is connected.</param>
    /// <returns>True when nothing is left to finish.</returns>
    public bool IsFinished(Func<PhoneKind, bool> isConnected) => Kind is { } kind ? isConnected(kind) : isConnected(PhoneKind.Iphone) || isConnected(PhoneKind.Android);
}

/// <summary>
/// The order of the pairing wizard's screens. The user goes from screen to screen; what is seen of the phone moves it on
/// by itself, and never back.
/// </summary>
/// <param name="firstRun">Whether to start with the welcome.</param>
/// <param name="resume">Where the user stopped before, or null.</param>
public sealed class PairingFlow(bool firstRun, PairingPlace? resume = null)
{
    private readonly Stack<PairingPage> _back = new();
    private bool _readySeen;

    /// <summary>
    /// Gets the screen to show.
    /// </summary>
    public PairingPage Page { get; private set; } = Start(firstRun, resume);

    /// <summary>
    /// Gets the chosen phone.
    /// </summary>
    public PhoneKind? Kind { get; private set; } = Start(firstRun, resume) > PairingPage.PhoneType ? resume?.Kind : null;

    /// <summary>
    /// Gets a value indicating whether Fenpo on the phone is used.
    /// </summary>
    public bool WithApp { get; private set; } = resume is { Kind: PhoneKind.Android } or { WithApp: true };

    /// <summary>
    /// Gets a value indicating whether there is a screen before this one. The result has none: it is done.
    /// </summary>
    public bool CanGoBack => Page != PairingPage.Result && Page != PairingPage.Welcome && (_back.Count > 0 || Page > PairingPage.PhoneType);

    /// <summary>
    /// Gets the place to come back to.
    /// </summary>
    public PairingPlace Place => new(Page, Kind, WithApp);

    /// <summary>
    /// Leaves the welcome.
    /// </summary>
    public void Begin() => Go(PairingPage.PhoneType);

    /// <summary>
    /// Chooses the phone.
    /// </summary>
    /// <param name="kind">Which.</param>
    /// <param name="problems">Whether something on this PC stands in the way.</param>
    public void Choose(PhoneKind kind, bool problems)
    {
        Kind = kind;
        WithApp = kind == PhoneKind.Android;

        if (problems && !_readySeen)
        {
            _readySeen = true;
            Go(PairingPage.Ready);
            return;
        }

        Go(AfterReady());
    }

    /// <summary>
    /// Goes on from the ready check.
    /// </summary>
    public void Continue() => Go(AfterReady());

    /// <summary>
    /// Chooses how to connect an iPhone.
    /// </summary>
    /// <param name="withApp">Whether with the app.</param>
    public void ChooseWay(bool withApp)
    {
        WithApp = withApp;
        Go(withApp ? PairingPage.Code : PairingPage.PhoneBluetooth);
    }

    /// <summary>
    /// The iPhone shows its Bluetooth page; Fenpo cannot see that itself.
    /// </summary>
    public void PhonePageOpen() => Go(PairingPage.PcBluetooth);

    /// <summary>
    /// Goes to the result without the notifications.
    /// </summary>
    public void SkipNotifications() => Go(PairingPage.Result);

    /// <summary>
    /// Goes one screen back.
    /// </summary>
    public void Back()
    {
        if (CanGoBack)
        {
            Page = _back.Count > 0 ? _back.Pop() : PairingPage.PhoneType;
        }
    }

    /// <summary>
    /// Moves on when the phone got further than the screen asks for.
    /// </summary>
    /// <param name="steps">The steps as they are now.</param>
    /// <param name="asking">Whether a phone waits for the user's answer; the question stays until then.</param>
    /// <returns>True when the screen changed.</returns>
    public bool Update(PairingSteps steps, bool asking = false)
    {
        var next = Page switch
        {
            PairingPage.Code when !asking && steps.Stage == PairingStage.Connected => PairingPage.Result,
            PairingPage.PhoneBluetooth or PairingPage.PcBluetooth when steps.Stage == PairingStage.Connected => PairingPage.Result,
            PairingPage.PhoneBluetooth or PairingPage.PcBluetooth when steps.Pair == PairingStepState.Done => PairingPage.Notifications,
            PairingPage.Notifications when steps.Stage == PairingStage.Connected => PairingPage.Result,
            _ => Page,
        };

        if (next == Page)
        {
            return false;
        }

        Go(next);
        return true;
    }

    // A place from an older version, or one that makes no sense without its phone, starts over.
    private static PairingPage Start(bool firstRun, PairingPlace? resume) => resume switch
    {
        { Page: PairingPage.Ready or PairingPage.IphoneWay or PairingPage.PhoneBluetooth or PairingPage.PcBluetooth or PairingPage.Notifications, Kind: PhoneKind.Iphone } => resume.Page == PairingPage.Ready ? PairingPage.IphoneWay : resume.Page,
        { Page: PairingPage.Ready or PairingPage.Code, Kind: PhoneKind.Android } => PairingPage.Code,
        { Page: PairingPage.Code, Kind: PhoneKind.Iphone, WithApp: true } => PairingPage.Code,
        null when firstRun => PairingPage.Welcome,
        _ => PairingPage.PhoneType,
    };

    private PairingPage AfterReady() => Kind == PhoneKind.Iphone ? PairingPage.IphoneWay : PairingPage.Code;

    private void Go(PairingPage page)
    {
        // The ready check is not a place to come back to: it is only there while something is wrong.
        if (Page != PairingPage.Ready)
        {
            _back.Push(Page);
        }

        Page = page;
    }
}
