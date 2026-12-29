using System.Collections.ObjectModel;
using System.Runtime.InteropServices.WindowsRuntime;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Fenpo.App.Services;
using Fenpo.Bluetooth;
using Fenpo.Core.Channel;
using Fenpo.Core.Devices;
using Fenpo.Core.Network;
using Fenpo.Core.Pairing;
using Fenpo.Core.Settings;
using Fenpo.Protocol.V1;
using Fenpo.Transport;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using QRCoder;
using Windows.Storage.Streams;

namespace Fenpo.App.ViewModels;

/// <summary>
/// The pairing wizard (design "İlk kurulum"): one question per screen, with the app (QR code, DECISIONS #39) or, for an
/// iPhone, without it (Windows Bluetooth, #28). <see cref="PairingFlow"/> decides which screen comes next.
/// </summary>
public sealed partial class PairingViewModel : ObservableObject, IDisposable
{
    private const string _playStore = "https://play.google.com/store/apps/details?id=com.fenpo.android";
    private const string _website = "https://fenpo.milvasoft.com";

    // Without a scan for this long, something may keep the phone from reaching this PC.
    private static readonly TimeSpan _helpAfter = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan _stepHelpAfter = TimeSpan.FromSeconds(25);

    private readonly ControlServer _server;
    private readonly PairingTokens _tokens;
    private readonly IPhoneStatusSource _status;
    private readonly PhoneChannel _channel;
    private readonly PhoneActions _actions;
    private readonly BluetoothHostedService _bluetooth;
    private readonly ConnectionCheckService _check;
    private readonly LanWatcher _network;
    private readonly ISettingsStore _settings;
    private readonly LocalizationService _localization;
    private readonly DispatcherQueue _dispatcher = DispatcherQueue.GetForCurrentThread();
    private readonly DispatcherQueueTimer _poll;
    private readonly DispatcherQueueTimer _refresh;
    private PairingFlow _flow;
    private PairingApproval? _approval;
    private DateTimeOffset _askedUntil;
    private DateTimeOffset _pageSince = DateTimeOffset.UtcNow;
    private FailedPairing? _failure;
    private bool _pairedHere;
    private bool _linked;
    private bool _checking;
    private bool _codeShown;
    private bool _disposed;

    /// <summary>
    /// Initializes a new instance of the <see cref="PairingViewModel"/> class.
    /// </summary>
    /// <param name="server">Control server (makes the pairing URI, reports a finished pairing).</param>
    /// <param name="tokens">One-time tokens.</param>
    /// <param name="status">Phone status.</param>
    /// <param name="channel">Channels to the phone.</param>
    /// <param name="actions">Ring (the test at the end).</param>
    /// <param name="bluetooth">Bluetooth on this PC.</param>
    /// <param name="check">What stands in the way on this PC.</param>
    /// <param name="network">LAN addresses (they are in the code).</param>
    /// <param name="settings">Settings store (setup finished or put off).</param>
    /// <param name="localization">Texts.</param>
    public PairingViewModel(ControlServer server, PairingTokens tokens, IPhoneStatusSource status, PhoneChannel channel, PhoneActions actions, BluetoothHostedService bluetooth, ConnectionCheckService check, LanWatcher network, ISettingsStore settings, LocalizationService localization)
    {
        _server = server;
        _tokens = tokens;
        _status = status;
        _channel = channel;
        _actions = actions;
        _bluetooth = bluetooth;
        _check = check;
        _network = network;
        _settings = settings;
        _localization = localization;
        _flow = new PairingFlow(!settings.Current.SetupCompleted, settings.Current.PairingLeftAt);

        _poll = _dispatcher.CreateTimer();
        _poll.Interval = TimeSpan.FromSeconds(1);
        _poll.Tick += (sender, e) => Tick();
        _refresh = _dispatcher.CreateTimer();
        _refresh.IsRepeating = false;
        _refresh.Tick += (sender, e) => _ = DrawCodeAsync();

        _tokens.Rotated += OnTokenRotated;
        _server.Paired += OnPaired;
        _server.PairingFailed += OnPairingFailed;
        _server.PairingApprovalRequested += OnApprovalRequested;
        _status.Changed += OnStatusChanged;
        _channel.Changed += OnChannelChanged;
        _network.Changed += OnNetworkChanged;
        _poll.Start();
        ShowPage();
        _ = CheckPcAsync();
    }

    /// <summary>
    /// Raised when the wizard should close.
    /// </summary>
    public event EventHandler? Closed;

    /// <summary>Gets the lines about this PC that stand in the way.</summary>
    public ObservableCollection<CheckLineViewModel> Problems { get; } = [];

    /// <summary>Gets what works with the phone.</summary>
    public ObservableCollection<FeatureRowViewModel> Features { get; } = [];

    /// <summary>Gets or sets the screen.</summary>
    [ObservableProperty]
    public partial PairingPage Page { get; set; }

    /// <summary>Gets or sets the screen's title.</summary>
    [ObservableProperty]
    public partial string Title { get; set; } = string.Empty;

    /// <summary>Gets or sets the text under the title.</summary>
    [ObservableProperty]
    public partial string Intro { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether there is a way back.</summary>
    [ObservableProperty]
    public partial bool CanGoBack { get; set; }

    /// <summary>Gets or sets a value indicating whether nothing on this PC is in the way any more.</summary>
    [ObservableProperty]
    public partial bool PcReady { get; set; }

    /// <summary>Gets or sets the pairing code.</summary>
    [ObservableProperty]
    public partial ImageSource? QrImage { get; set; }

    /// <summary>Gets or sets the code that leads to the app.</summary>
    [ObservableProperty]
    public partial ImageSource? StoreImage { get; set; }

    /// <summary>Gets or sets a value indicating whether the code that leads to the app shows instead of the pairing code.</summary>
    [ObservableProperty]
    public partial bool ShowsStore { get; set; }

    /// <summary>Gets or sets where to get the app.</summary>
    [ObservableProperty]
    public partial string StoreText { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether the pairing code shows.</summary>
    [ObservableProperty]
    public partial bool ShowsCode { get; set; }

    /// <summary>Gets or sets a value indicating whether the app's code shows.</summary>
    [ObservableProperty]
    public partial bool ShowsStoreCode { get; set; }

    /// <summary>Gets or sets a value indicating whether the PC has no network and so no code to show.</summary>
    [ObservableProperty]
    public partial bool ShowsNoNetwork { get; set; }

    /// <summary>Gets or sets a value indicating whether a phone waits for the user's answer.</summary>
    [ObservableProperty]
    public partial bool IsAsking { get; set; }

    /// <summary>Gets or sets a value indicating whether the phone is paired and about to connect.</summary>
    [ObservableProperty]
    public partial bool IsLinking { get; set; }

    /// <summary>Gets or sets the question ("Ayşe’nin telefonu eşleştirilsin mi?").</summary>
    [ObservableProperty]
    public partial string AskTitle { get; set; } = string.Empty;

    /// <summary>Gets or sets how long the question waits.</summary>
    [ObservableProperty]
    public partial string AskCountdown { get; set; } = string.Empty;

    /// <summary>Gets or sets the live line: what is awaited, on which device.</summary>
    [ObservableProperty]
    public partial string Waiting { get; set; } = string.Empty;

    /// <summary>Gets or sets why the last attempt failed and what to do, or empty.</summary>
    [ObservableProperty]
    public partial string FailureText { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether the old pairing can be replaced.</summary>
    [ObservableProperty]
    public partial bool CanReplaceOld { get; set; }

    /// <summary>Gets or sets the button's text, with the old phone's name.</summary>
    [ObservableProperty]
    public partial string ReplaceOldText { get; set; } = string.Empty;

    /// <summary>Gets or sets help for the step, once it takes long.</summary>
    [ObservableProperty]
    public partial string Help { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether the iPhone refuses this PC's pairing.</summary>
    [ObservableProperty]
    public partial bool BrokenBond { get; set; }

    /// <summary>Gets or sets a value indicating whether phones are paired in Windows and none was recognised.</summary>
    [ObservableProperty]
    public partial bool CanChoosePhone { get; set; }

    /// <summary>Gets or sets the result's text.</summary>
    [ObservableProperty]
    public partial string ResultText { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether to warn that an Android phone's sound may come to this PC
    /// (ANDROID.md A2).</summary>
    [ObservableProperty]
    public partial bool ShowsAudioNotice { get; set; }

    /// <summary>Gets or sets a value indicating whether the phone can be rung as a test.</summary>
    [ObservableProperty]
    public partial bool CanTest { get; set; }

    /// <summary>Gets or sets what became of the test, or empty.</summary>
    [ObservableProperty]
    public partial string TestText { get; set; } = string.Empty;

    /// <inheritdoc/>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _poll.Stop();
        _refresh.Stop();
        _tokens.Rotated -= OnTokenRotated;
        _server.Paired -= OnPaired;
        _server.PairingFailed -= OnPairingFailed;
        _server.PairingApprovalRequested -= OnApprovalRequested;
        _status.Changed -= OnStatusChanged;
        _channel.Changed -= OnChannelChanged;
        _network.Changed -= OnNetworkChanged;

        // Nobody can answer any more, and the code on a closed screen must not pair anyone.
        _approval?.Decide(false);
        _tokens.Invalidate();
    }

    /// <summary>
    /// Goes straight to the QR code: from a page that needs the app, for the phone in use.
    /// </summary>
    public void StartWithApp()
    {
        _flow = new PairingFlow(firstRun: false, new PairingPlace(PairingPage.Code, _status.Active, WithApp: true));
        ShowPage();
    }

    /// <summary>
    /// Goes straight to pairing an iPhone in Windows, after its broken pairing was removed.
    /// </summary>
    public void StartRepair()
    {
        _flow = new PairingFlow(firstRun: false, new PairingPlace(PairingPage.PhoneBluetooth, PhoneKind.Iphone));
        ShowPage();
    }

    /// <summary>
    /// Carries out a fix from the list about this PC.
    /// </summary>
    /// <param name="fix">Fix.</param>
    /// <returns>A task that completes when the list is current.</returns>
    public async Task FixAsync(CheckFix fix)
    {
        await _check.FixAsync(fix);
        await CheckPcAsync(fresh: true);
    }

    [RelayCommand]
    private void Begin() => Move(() => _flow.Begin());

    [RelayCommand]
    private void ChooseIphone() => Choose(PhoneKind.Iphone);

    [RelayCommand]
    private void ChooseAndroid() => Choose(PhoneKind.Android);

    [RelayCommand]
    private void Continue() => Move(() => _flow.Continue());

    [RelayCommand]
    private void WithApp() => Move(() => _flow.ChooseWay(withApp: true));

    [RelayCommand]
    private void WithoutApp() => Move(() => _flow.ChooseWay(withApp: false));

    [RelayCommand]
    private void PhonePageOpen() => Move(() => _flow.PhonePageOpen());

    [RelayCommand]
    private void SkipNotifications() => Move(() => _flow.SkipNotifications());

    [RelayCommand]
    private void Back() => Move(() => _flow.Back());

    [RelayCommand]
    private static async Task OpenBluetoothSettingsAsync() => await Windows.System.Launcher.LaunchUriAsync(new Uri("ms-settings:bluetooth"));

    [RelayCommand]
    private void Allow() => Answer(true);

    [RelayCommand]
    private void Deny() => Answer(false);

    // The user decides here, on the PC, with the old phone's name on the button (FNP-WIN-02).
    [RelayCommand]
    private async Task ReplaceOldAsync()
    {
        if (_failure?.KnownId is { } id)
        {
            await _channel.ForgetDeviceAsync(id);
            _tokens.Rotate();
            ShowFailure(null);
        }
    }

    [RelayCommand]
    private void NewCode()
    {
        _pairedHere = false;
        ShowFailure(null);
        _tokens.Rotate();
    }

    // Leaves it for later: the home page offers to go on from here.
    [RelayCommand]
    private void Later()
    {
        var connected = Page == PairingPage.Result;
        _settings.Update(s => s with { SetupCompleted = true, PairingLeftAt = connected ? null : _flow.Place });
        Closed?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private async Task TestAsync()
    {
        TestText = _localization.GetString(await _actions.RingAsync() ? "PairResult_TestSent" : "PairResult_TestFailed");
        await Task.Delay(TimeSpan.FromSeconds(5));
        await _actions.RingAsync(stop: true);
    }

    partial void OnShowsStoreChanged(bool value) => ApplyCode();

    private void Choose(PhoneKind kind) => Move(() =>
    {
        _pairedHere &= _flow.Kind == kind;
        _flow.Choose(kind, Problems.Count > 0 && !PcReady);
    });

    private void Move(Action step)
    {
        step();
        ShowPage();
    }

    private void Answer(bool allow)
    {
        _approval?.Decide(allow);
        _approval = null;
        ApplyCode();
        ApplyPhone();
    }

    private void OnTokenRotated(object? sender, EventArgs e) => _dispatcher.TryEnqueue(() => _ = DrawCodeAsync());

    private void OnStatusChanged(object? sender, PhoneStatus status) => _dispatcher.TryEnqueue(ApplyPhone);

    private void OnChannelChanged(object? sender, EventArgs e) => _dispatcher.TryEnqueue(ApplyPhone);

    // The code carries the PC's addresses.
    private void OnNetworkChanged(object? sender, IReadOnlyList<System.Net.IPAddress> addresses) => _dispatcher.TryEnqueue(() =>
    {
        ApplyCode();
        _ = DrawCodeAsync();
    });

    private void OnPairingFailed(object? sender, FailedPairing failure) => _dispatcher.TryEnqueue(() =>
    {
        _approval = null;
        ShowFailure(failure);
    });

    // Called on the connection's thread. The question takes the code's place on this screen; without an answer the
    // server times out and refuses the phone.
    private void OnApprovalRequested(object? sender, PairingApproval approval)
    {
        if (!_dispatcher.TryEnqueue(() => Ask(approval)))
        {
            approval.Decide(false);
        }
    }

    private void Ask(PairingApproval approval)
    {
        // Only while its code is on the screen; a second phone does not take the first one's place.
        if (_disposed || Page != PairingPage.Code || _approval is { Decision.IsCompleted: false })
        {
            approval.Decide(false);
            return;
        }

        ShowFailure(null);
        _approval = approval;
        _askedUntil = DateTimeOffset.UtcNow + ControlServer.ApprovalTimeout;
        AskTitle = _localization.Format("PairApprove_Title", approval.DeviceName);
        ApplyCode();
        _ = approval.Decision.ContinueWith(decision => _dispatcher.TryEnqueue(() => OnDecided(approval)), TaskScheduler.Default);
    }

    private void OnDecided(PairingApproval approval)
    {
        if (ReferenceEquals(_approval, approval))
        {
            _approval = null;
            ApplyCode();
        }
    }

    private void OnPaired(object? sender, (PairedAppDevice Device, DevicePlatform Platform) paired) => _dispatcher.TryEnqueue(() =>
    {
        ShowFailure(null);
        var kind = paired.Platform == DevicePlatform.Android ? PhoneKind.Android : PhoneKind.Iphone;

        // The code works for either phone, whatever was chosen before.
        if (_flow.Kind != kind)
        {
            _flow = new PairingFlow(firstRun: false, new PairingPlace(PairingPage.Code, kind, WithApp: true));
        }

        _pairedHere = true;
        ApplyCode();
        ApplyPhone();
    });

    private void ShowFailure(FailedPairing? failure)
    {
        _failure = failure;
        CanReplaceOld = failure is { Reason: PairingFailureReason.OtherKey, KnownId: not null };
        ReplaceOldText = CanReplaceOld ? _localization.Format("PairFail_ReplaceOld", failure!.KnownAs ?? failure.DeviceName) : string.Empty;
        FailureText = failure is null ? string.Empty : failure.Reason switch
        {
            PairingFailureReason.Refused => _localization.Format("PairFail_Refused", failure.DeviceName),
            PairingFailureReason.NoAnswer => _localization.Format("PairFail_NoAnswer", failure.DeviceName),
            PairingFailureReason.CodeExpired => _localization.Format("PairFail_CodeExpired", failure.DeviceName),
            PairingFailureReason.CodeUsed => _localization.Format("PairFail_CodeUsed", failure.DeviceName),
            PairingFailureReason.OtherKey => _localization.Format("PairFail_OtherKey", failure.DeviceName, failure.KnownAs ?? failure.DeviceName),
            _ => _localization.Format("PairFail_CodeForeign", failure.DeviceName),
        };
        ApplyCode();
    }

    private void ShowPage()
    {
        Page = _flow.Page;
        CanGoBack = _flow.CanGoBack;
        _pageSince = DateTimeOffset.UtcNow;
        Help = string.Empty;
        var name = PhoneStatusText.Name(_status.StatusOf(_flow.Kind ?? PhoneKind.Iphone), _localization);
        Title = Page == PairingPage.Result ? _localization.Format("PairPage_ResultTitle", name) : _localization.GetString($"PairPage_{Page}Title");
        Intro = Page == PairingPage.Result ? string.Empty : _localization.GetString($"PairPage_{Page}Intro");

        if (Page == PairingPage.Code)
        {
            StoreText = _localization.GetString(_flow.Kind == PhoneKind.Android ? "PairCode_StoreAndroid" : "PairCode_StoreIphone");
            _ = DrawStoreAsync(_flow.Kind == PhoneKind.Android ? _playStore : _website);

            if (!_codeShown)
            {
                // A fresh token whenever the code first shows.
                _codeShown = true;
                _tokens.Rotate();
            }
        }

        ApplyCode();
        ApplyPhone();
    }

    // Which of code, question and "about to connect" the code screen shows.
    private void ApplyCode()
    {
        var hasNetwork = _network.Addresses.Count > 0;
        IsAsking = _approval is { Decision.IsCompleted: false };
        IsLinking = !IsAsking && _pairedHere && !_linked;
        var free = !IsAsking && !IsLinking;
        ShowsStoreCode = free && ShowsStore;
        ShowsCode = free && !ShowsStore && hasNetwork;
        ShowsNoNetwork = free && !ShowsStore && !hasNetwork;
        Waiting = _localization.GetString(IsAsking ? "PairWait_Answer" : IsLinking ? "PairWait_Linking" : _flow.Kind == PhoneKind.Android ? "PairWait_ScanAndroid" : "PairWait_ScanIphone");
    }

    private void ApplyPhone()
    {
        if (_flow.Kind is not { } kind || _disposed)
        {
            return;
        }

        var status = _status.StatusOf(kind);
        var paired = _flow.WithApp ? _pairedHere : status.State != PhoneConnectionState.NotPaired;
        var steps = PairingSteps.For(new PairingSituation
        {
            Kind = kind,
            WithApp = _flow.WithApp,
            PhonePageOpen = Page > PairingPage.PhoneBluetooth,
            Paired = paired,
            Broken = kind == PhoneKind.Iphone && status.State == PhoneConnectionState.BrokenBond,
            AppConnected = status.AppConnected,
            BluetoothLinked = status.BluetoothConnected || _channel.OnBluetooth(kind),
            Notifications = status.NotificationsAvailable,
            Messages = status.MessagesAvailable,
            Bluetooth = _bluetooth.ChannelState,
        });
        _linked = steps.Stage == PairingStage.Connected;
        BrokenBond = steps.Stage == PairingStage.NeedsRepair && Page is PairingPage.PhoneBluetooth or PairingPage.PcBluetooth or PairingPage.Notifications;
        CanChoosePhone = Page == PairingPage.PcBluetooth && steps.Pair != PairingStepState.Done && !BrokenBond && _bluetooth.Choices.Count > 0;

        if (_linked && !_settings.Current.SetupCompleted)
        {
            _settings.Update(s => s with { SetupCompleted = true });
        }

        if (_flow.Update(steps, IsAsking))
        {
            ShowPage();
            return;
        }

        if (Page == PairingPage.Result)
        {
            ApplyResult(kind, status, steps);
        }
    }

    private void ApplyResult(PhoneKind kind, PhoneStatus status, PairingSteps steps)
    {
        if (_settings.Current.PairingLeftAt is not null)
        {
            _settings.Update(s => s with { PairingLeftAt = null });
        }

        Title = _localization.Format(_linked ? "PairPage_ResultTitle" : "PairPage_ResultPairedTitle", PhoneStatusText.Name(status, _localization));
        var confirm = _flow.WithApp && steps.Bluetooth == PairingStepState.StillPossible;
        ResultText = _localization.GetString(!_linked ? "PairResult_Waiting" : confirm ? $"PairResult_Confirm{kind}" : "PairResult_Ready");
        ShowsAudioNotice = kind == PhoneKind.Android && steps.Bluetooth == PairingStepState.Done && _pairedHere;
        CanTest = _status.Active == kind && _actions.CanRing;
        var rows = PhoneFeatures.Of(kind, status, _channel.Offered(kind), _bluetooth.ChannelState).Where(f => PhoneFeatures.PartOf(f.Feature) is not { } part || _settings.Current.IsOn(part)).Select(f => FeatureRowViewModel.Of(kind, f.Feature, f.State, _localization)).ToList();

        if (!rows.SequenceEqual(Features))
        {
            Features.Clear();
            rows.ForEach(Features.Add);
        }
    }

    private void Tick()
    {
        if (IsAsking)
        {
            AskCountdown = _localization.Format("PairApprove_Countdown", Math.Max(0, (int)(_askedUntil - DateTimeOffset.UtcNow).TotalSeconds));
        }

        // The status source only reports changes of the phone in use, which may be the other one.
        ApplyPhone();
        var here = DateTimeOffset.UtcNow - _pageSince;
        Help = Page switch
        {
            PairingPage.Code when !IsAsking && !_pairedHere && here > _helpAfter => _localization.GetString("PairHelp_Code"),
            PairingPage.PcBluetooth when here > _stepHelpAfter => _localization.GetString("PairHelp_PcBluetooth"),
            PairingPage.Notifications when here > _stepHelpAfter => _localization.GetString("PairHelp_Notifications"),
            _ => string.Empty,
        };

        if (!_checking && (int)here.TotalSeconds % 3 == 0 && Page != PairingPage.Result)
        {
            _ = CheckPcAsync();
        }
    }

    // Lines that were fixed stay with a tick, so the user sees that the click worked.
    private async Task CheckPcAsync(bool fresh = false)
    {
        if (_checking)
        {
            return;
        }

        _checking = true;

        try
        {
            var facts = await _check.ReadAsync(_flow.Kind ?? PhoneKind.Iphone, fresh);

            if (_disposed)
            {
                return;
            }

            var bad = ConnectionCheck.BeforePairing(facts);
            var known = Problems.Select(p => p.Subject).ToHashSet();
            var lines = ConnectionCheck.Lines(facts).Where(l => known.Contains(l.Subject) || bad.Any(b => b.Subject == l.Subject)).ToList();
            CheckLineViewModel.Update(Problems, lines, facts, _localization);
            PcReady = bad.Count == 0;
            ApplyCode();
        }
        finally
        {
            _checking = false;
        }
    }

    private async Task DrawCodeAsync()
    {
        if (_disposed || !_codeShown)
        {
            return;
        }

        // Level Q leaves room for the logo in the middle (design .qr .logo).
        QrImage = await DrawAsync(_server.PairingUri().ToString());
        _refresh.Stop();
        var left = _tokens.Expires - DateTimeOffset.UtcNow + TimeSpan.FromSeconds(1);
        _refresh.Interval = left > TimeSpan.FromSeconds(1) ? left : TimeSpan.FromSeconds(1);
        _refresh.Start();
    }

    private async Task DrawStoreAsync(string address) => StoreImage = await DrawAsync(address);

    private static async Task<ImageSource> DrawAsync(string text)
    {
        using var data = QRCodeGenerator.GenerateQrCode(text, QRCodeGenerator.ECCLevel.Q);
        var png = new PngByteQRCode(data).GetGraphic(12, [0x1B, 0x1F, 0x3B, 0xFF], [0xFF, 0xFF, 0xFF, 0xFF], drawQuietZones: false);
        using var stream = new InMemoryRandomAccessStream();
        await stream.WriteAsync(png.AsBuffer());
        stream.Seek(0);
        var image = new BitmapImage();
        await image.SetSourceAsync(stream);
        return image;
    }
}
