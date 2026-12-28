using System.Runtime.InteropServices.WindowsRuntime;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Fenpo.App.Services;
using Fenpo.Bluetooth;
using Fenpo.Core.Channel;
using Fenpo.Core.Devices;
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
/// Pairing with Fenpo on the phone (design "iPhone’unu bağla" with the QR code): the phone reads the QR, pairs over
/// Wi‑Fi (④), then bonds over Bluetooth, and an iPhone shares its notifications. Which step stands where comes from
/// <see cref="PairingSteps"/>.
/// </summary>
public sealed partial class AppPairingViewModel : ObservableObject, IDisposable
{
    private readonly ControlServer _server;
    private readonly PairingTokens _tokens;
    private readonly IPhoneStatusSource _status;
    private readonly PhoneChannel _channel;
    private readonly BluetoothHostedService _bluetooth;
    private readonly ISettingsStore _settings;
    private readonly LocalizationService _localization;
    private readonly DispatcherQueue _dispatcher = DispatcherQueue.GetForCurrentThread();
    private readonly DispatcherQueueTimer _refresh;

    // The status source only reports the phone in use; the one being paired may be the other one.
    private readonly DispatcherQueueTimer _poll;
    private bool _closing;

    // The phone that paired on this screen; until then no step after the scan is done, whatever other phone is connected.
    private PhoneKind? _pairedKind;

    /// <summary>
    /// Initializes a new instance of the <see cref="AppPairingViewModel"/> class.
    /// </summary>
    /// <param name="server">Control server (QR content, pairing events).</param>
    /// <param name="tokens">One-time tokens.</param>
    /// <param name="status">Phone status (Bluetooth and notification steps).</param>
    /// <param name="channel">Channels to the phone (which of them is up).</param>
    /// <param name="bluetooth">What Bluetooth on this PC can do.</param>
    /// <param name="settings">Settings store (setup finished).</param>
    /// <param name="localization">Texts.</param>
    public AppPairingViewModel(ControlServer server, PairingTokens tokens, IPhoneStatusSource status, PhoneChannel channel, BluetoothHostedService bluetooth, ISettingsStore settings, LocalizationService localization)
    {
        _bluetooth = bluetooth;
        _settings = settings;
        _server = server;
        _tokens = tokens;
        _status = status;
        _channel = channel;
        _localization = localization;
        BluetoothHint = _localization.GetString("AppPair_BluetoothHint");
        _poll = _dispatcher.CreateTimer();
        _poll.Interval = TimeSpan.FromSeconds(2);
        _poll.Tick += (sender, e) => ApplySteps();

        // A fresh token whenever the screen opens; redraw when it is used or runs out.
        _refresh = _dispatcher.CreateTimer();
        _refresh.Tick += (sender, e) => DrawQr();
        _tokens.Rotated += OnTokenRotated;
        _server.Paired += OnPaired;
        _server.PairingFailed += OnPairingFailed;
        _server.PairingApprovalRequested += OnApprovalRequested;
        _status.Changed += OnStatusChanged;
        _tokens.Rotate();
        ApplySteps();
    }

    /// <summary>
    /// Raised when Fenpo wants the user to allow a phone that presented the QR code. The view asks and calls
    /// <see cref="PairingApproval.Decide"/>.
    /// </summary>
    public event EventHandler<PairingApproval>? ApprovalRequested;

    /// <summary>
    /// Raised when the screen should close.
    /// </summary>
    public event EventHandler? Closed;

    /// <summary>Gets or sets the QR code.</summary>
    [ObservableProperty]
    public partial ImageSource? QrImage { get; set; }

    /// <summary>Gets or sets a value indicating whether the PC is on a network phones can reach.</summary>
    [ObservableProperty]
    public partial bool HasNetwork { get; set; } = true;

    /// <summary>Gets or sets the scan step.</summary>
    [ObservableProperty]
    public partial StepState ScanStep { get; set; } = StepState.Current;

    /// <summary>Gets or sets the Bluetooth step.</summary>
    [ObservableProperty]
    public partial StepState BluetoothStep { get; set; } = StepState.Pending;

    /// <summary>Gets or sets the messages step.</summary>
    [ObservableProperty]
    public partial StepState MessagesStep { get; set; } = StepState.Pending;

    /// <summary>
    /// Gets or sets a value indicating whether to warn that the phone's sound may come to this PC: Android turns on
    /// the headset and A2DP connections by itself once the Bluetooth bond exists, and Fenpo cannot change that
    /// (ANDROID.md A2).
    /// </summary>
    [ObservableProperty]
    public partial bool ShowAudioNotice { get; set; }

    /// <summary>Gets or sets a value indicating whether the phone paired over Wi‑Fi.</summary>
    [ObservableProperty]
    public partial bool IsPaired { get; set; }

    /// <summary>Gets or sets a value indicating whether the phone is connected; what is left can be done later.</summary>
    [ObservableProperty]
    public partial bool IsConnected { get; set; }

    /// <summary>Gets or sets the result's title, with the phone's name.</summary>
    [ObservableProperty]
    public partial string ResultTitle { get; set; } = string.Empty;

    /// <summary>Gets or sets what the result means for the open steps.</summary>
    [ObservableProperty]
    public partial string ResultText { get; set; } = string.Empty;

    /// <summary>Gets or sets what to do on the phone for the Bluetooth step; the two platforms ask different things.</summary>
    [ObservableProperty]
    public partial string BluetoothHint { get; set; } = string.Empty;

    /// <summary>Gets or sets the last attempt that failed, until a phone asks again.</summary>
    [ObservableProperty]
    public partial FailedPairing? Failure { get; set; }

    /// <summary>Gets or sets why the last attempt failed and what to do, or an empty text.</summary>
    [ObservableProperty]
    public partial string FailureText { get; set; } = string.Empty;

    /// <summary>Gets or sets the steps as the model has them.</summary>
    [ObservableProperty]
    public partial PairingSteps? Steps { get; set; }

    /// <inheritdoc/>
    public void Dispose()
    {
        _refresh.Stop();
        _poll.Stop();
        _tokens.Rotated -= OnTokenRotated;
        _server.PairingFailed -= OnPairingFailed;
        _server.Paired -= OnPaired;
        _server.PairingApprovalRequested -= OnApprovalRequested;
        _status.Changed -= OnStatusChanged;

        // The QR code on a closed screen must not pair anyone any more.
        _tokens.Invalidate();
    }

    [RelayCommand]
    private void Later() => Closed?.Invoke(this, EventArgs.Empty);

    [RelayCommand]
    private static async Task OpenBluetoothSettingsAsync() => await Windows.System.Launcher.LaunchUriAsync(new Uri("ms-settings:bluetooth"));

    private void OnTokenRotated(object? sender, EventArgs e) => _dispatcher.TryEnqueue(DrawQr);

    // Called on the connection's thread; the view answers on the UI thread. Without an answer the server times out and
    // refuses the phone.
    private void OnApprovalRequested(object? sender, PairingApproval approval) => _dispatcher.TryEnqueue(() =>
    {
        ShowFailure(null);
        ApprovalRequested?.Invoke(this, approval);
    });

    private void OnPairingFailed(object? sender, FailedPairing failure) => _dispatcher.TryEnqueue(() => ShowFailure(failure));

    private void OnPaired(object? sender, (PairedAppDevice Device, DevicePlatform Platform) paired) => _dispatcher.TryEnqueue(() =>
    {
        var android = paired.Platform == DevicePlatform.Android;
        ShowFailure(null);
        IsPaired = true;
        ShowAudioNotice = android;
        BluetoothHint = _localization.GetString(android ? "AppPair_BluetoothHintAndroid" : "AppPair_BluetoothHintIphone");
        ResultTitle = _localization.Format("AppPair_ResultTitle", paired.Device.Name);
        _pairedKind = android ? PhoneKind.Android : PhoneKind.Iphone;
        ApplySteps();
        _poll.Start();
    });

    private void ShowFailure(FailedPairing? failure)
    {
        Failure = failure;

        if (failure is null)
        {
            FailureText = string.Empty;
            return;
        }

        var reason = failure.Reason switch
        {
            PairingFailureReason.Refused => _localization.Format("PairFail_Refused", failure.DeviceName),
            PairingFailureReason.NoAnswer => _localization.Format("PairFail_NoAnswer", failure.DeviceName),
            PairingFailureReason.CodeExpired => _localization.Format("PairFail_CodeExpired", failure.DeviceName),
            PairingFailureReason.CodeUsed => _localization.Format("PairFail_CodeUsed", failure.DeviceName),
            PairingFailureReason.OtherKey => _localization.Format("PairFail_OtherKey", failure.DeviceName, failure.KnownAs ?? failure.DeviceName),
            _ => _localization.Format("PairFail_CodeForeign", failure.DeviceName),
        };

        // With another key a new code alone does not help; its text says what does.
        FailureText = failure.Reason == PairingFailureReason.OtherKey ? reason : $"{reason} {_localization.GetString("PairFail_NewCode")}";
    }

    private void OnStatusChanged(object? sender, PhoneStatus status) => _dispatcher.TryEnqueue(ApplySteps);

    private void ApplySteps()
    {
        var kind = _pairedKind ?? PhoneKind.Iphone;
        var status = _status.StatusOf(kind);
        var steps = PairingSteps.For(new PairingSituation
        {
            Kind = kind,
            WithApp = true,
            Paired = _pairedKind is not null,
            Broken = kind == PhoneKind.Iphone && status.State == PhoneConnectionState.BrokenBond,
            AppConnected = status.AppConnected,
            BluetoothLinked = status.BluetoothConnected || _channel.OnBluetooth(kind),
            Notifications = status.NotificationsAvailable,
            Messages = status.MessagesAvailable,
            Bluetooth = _bluetooth.ChannelState,
        });
        Steps = steps;
        ScanStep = StepStates.Of(steps.Pair);
        MessagesStep = StepStates.Of(steps.Messages);

        // The iPhone's notification question comes with the Bluetooth pairing; this screen has one row for both.
        BluetoothStep = steps.Bluetooth == PairingStepState.Done && steps.Notifications is PairingStepState.Current or PairingStepState.StillPossible
            ? StepStates.Of(steps.Notifications)
            : StepStates.Of(steps.Bluetooth);

        IsConnected = steps.Stage == PairingStage.Connected;

        // A phone connected here is a finished setup too: the first-run wizard does not come back at the next start.
        if (IsConnected && !_settings.Current.SetupCompleted)
        {
            _settings.Update(s => s with { SetupCompleted = true });
        }

        ResultText = _localization.GetString(steps.IsComplete ? "AppPair_ResultReady" : "AppPair_ResultOpen");

        // An Android phone's screen stays for the sound notice, any other until everything but messages is done.
        if (steps.IsComplete && !ShowAudioNotice && !_closing)
        {
            _closing = true;
            var close = _dispatcher.CreateTimer();
            close.Interval = TimeSpan.FromSeconds(3);
            close.IsRepeating = false;
            close.Tick += (sender, e) => Closed?.Invoke(this, EventArgs.Empty);
            close.Start();
        }
    }

    private void DrawQr()
    {
        var uri = _server.PairingUri();
        HasNetwork = uri.Addresses.Count > 0;

        // Level Q leaves room for the logo in the middle (design .qr .logo).
        using var data = QRCodeGenerator.GenerateQrCode(uri.ToString(), QRCodeGenerator.ECCLevel.Q);
        var png = new PngByteQRCode(data).GetGraphic(12, [0x1B, 0x1F, 0x3B, 0xFF], [0xFF, 0xFF, 0xFF, 0xFF], drawQuietZones: false);
        _ = ShowAsync(png);

        _refresh.Stop();
        _refresh.Interval = (_tokens.Expires - DateTimeOffset.UtcNow) + TimeSpan.FromSeconds(1);
        _refresh.IsRepeating = false;
        _refresh.Start();
    }

    private async Task ShowAsync(byte[] png)
    {
        using var stream = new InMemoryRandomAccessStream();
        await stream.WriteAsync(png.AsBuffer());
        stream.Seek(0);
        var image = new BitmapImage();
        await image.SetSourceAsync(stream);
        QrImage = image;
    }
}
