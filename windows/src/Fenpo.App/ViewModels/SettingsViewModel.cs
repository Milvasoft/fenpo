using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Fenpo.App.Helpers;
using Fenpo.App.Services;
using Fenpo.Bluetooth;
using Fenpo.Core.Devices;
using Fenpo.Core.Proximity;
using Fenpo.Core.Settings;
using Microsoft.UI.Dispatching;
using Microsoft.Windows.AppLifecycle;
using StartupTask = Windows.ApplicationModel.StartupTask;
using StartupTaskState = Windows.ApplicationModel.StartupTaskState;

namespace Fenpo.App.ViewModels;

/// <summary>
/// A paired phone that is not in use.
/// </summary>
/// <param name="Id">Its id.</param>
/// <param name="Name">Its name.</param>
/// <param name="Hint">Connected or not.</param>
public sealed record PairedPhoneViewModel(string Id, string Name, string Hint);

/// <summary>
/// Settings page: appearance and language, features, proximity and focus, device.
/// </summary>
public sealed partial class SettingsViewModel : ObservableObject, IDisposable
{
    private const string _startupTaskId = "FenpoStartup";

    private readonly ISettingsStore _settings;
    private readonly LocalizationService _localization;
    private readonly IPhoneStatusSource _status;
    private readonly BluetoothHostedService _bluetooth;
    private readonly ProximityLockService _proximity;
    private readonly FileTransferService _transfers;
    private readonly PhoneChannel _channel;
    private readonly DispatcherQueue _dispatcher = DispatcherQueue.GetForCurrentThread();
    private bool _loadingStartup;

    /// <summary>
    /// Initializes a new instance of the <see cref="SettingsViewModel"/> class.
    /// </summary>
    /// <param name="settings">Settings store.</param>
    /// <param name="localization">Strings and the language restart state.</param>
    /// <param name="status">Phone status (device section).</param>
    /// <param name="bluetooth">Paired phones to choose the iPhone from.</param>
    /// <param name="proximity">Whether the proximity lock can work.</param>
    /// <param name="transfers">Where the photo backup goes.</param>
    /// <param name="channel">The Android phones.</param>
    public SettingsViewModel(ISettingsStore settings, LocalizationService localization, IPhoneStatusSource status, BluetoothHostedService bluetooth, ProximityLockService proximity, FileTransferService transfers, PhoneChannel channel)
    {
        _channel = channel;
        _channel.Changed += OnPhonesChanged;
        _transfers = transfers;
        _transfers.Changed += OnTransfersChanged;
        _proximity = proximity;
        _proximity.StateChanged += OnProximityChanged;
        _settings = settings;
        _localization = localization;
        _status = status;
        _bluetooth = bluetooth;
        _status.Changed += OnStatusChanged;
        _bluetooth.ChoicesChanged += OnChoicesChanged;
        ApplyStatus(status.Current);

        var current = settings.Current;
        ThemeIndex = (int)current.Theme;
        LanguageIndex = Math.Max(0, AppLanguages.All.Select(l => l.Tag).ToList().IndexOf(current.Language) + 1);
        ShowNotifications = current.ShowNotifications;
        ShowIncomingCalls = current.ShowIncomingCalls;
        RingForCalls = current.RingForCalls;
        ShareClipboard = current.ShareClipboard;
        MediaControl = current.MediaControl;
        PcInputEnabled = current.PcInputEnabled;
        TellsOpenPage = current.TellsOpenPage;
        ProximityLock = current.ProximityLock;
        FocusSync = current.FocusSync;
        PhotoBackup = current.PhotoBackup;
        ApplyProximity();
        ApplyBackup();
        RestartPending = localization.RestartPending;
        StartupHint = localization.GetString("Settings_StartupHint");
        IncomingFolder = current.IncomingFolder ?? DefaultIncomingFolder;
        _ = LoadStartupAsync();
    }

    /// <summary>
    /// Gets the label of the "System language" option, with the language it resolves to.
    /// </summary>
    public string SystemLanguageLabel => _localization.Format("Language_System", LocalizationService.SystemLanguageName);

    /// <summary>
    /// Gets the restart banner text naming the language Fenpo switches to.
    /// </summary>
    public string RestartMessage => _localization.Format("LanguageRestart_Message", LanguageIndex > 0 ? AppLanguages.All[LanguageIndex - 1].Name : LocalizationService.SystemLanguageName);

    /// <summary>
    /// Gets what the language can be: the one of Windows, then each by its own name.
    /// </summary>
    public IReadOnlyList<string> LanguageNames => [SystemLanguageLabel, .. AppLanguages.All.Select(l => l.Name)];

    /// <summary>
    /// Gets or sets the selected theme: 0 System, 1 Light, 2 Dark.
    /// </summary>
    [ObservableProperty]
    public partial int ThemeIndex { get; set; }

    /// <summary>
    /// Gets or sets the selected language: 0 System, then as in <see cref="LanguageNames"/>.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RestartMessage))]
    public partial int LanguageIndex { get; set; }

    /// <summary>
    /// Gets the folder for received files when none is chosen.
    /// </summary>
    public static string DefaultIncomingFolder { get; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "Fenpo");

    /// <summary>
    /// Gets or sets a value indicating whether a phone is paired.
    /// </summary>
    [ObservableProperty]
    public partial bool IsPaired { get; set; }

    /// <summary>
    /// Gets or sets the device row title (phone name, or "No iPhone paired").
    /// </summary>
    [ObservableProperty]
    public partial string DeviceTitle { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the device row hint (model and state, or how to pair).
    /// </summary>
    [ObservableProperty]
    public partial string DeviceHint { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the other paired phone's name, or empty when there is only one.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasOtherPhone))]
    public partial string OtherDeviceTitle { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the other phone's model and state.
    /// </summary>
    [ObservableProperty]
    public partial string OtherDeviceHint { get; set; } = string.Empty;

    /// <summary>
    /// Gets a value indicating whether a second phone is paired.
    /// </summary>
    public bool HasOtherPhone => OtherDeviceTitle.Length > 0;

    /// <summary>
    /// Gets or sets a value indicating whether the phone in use is the Android phone (paired in Fenpo, not in Windows
    /// Bluetooth settings: "Remove pairing" instead of "Bluetooth settings").
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ActiveIsIphone))]
    public partial bool ActiveIsAndroid { get; set; }

    /// <summary>
    /// Gets a value indicating whether the phone in use is the iPhone (or none is paired).
    /// </summary>
    public bool ActiveIsIphone => !ActiveIsAndroid;

    /// <summary>
    /// Gets or sets a value indicating whether the other paired phone is the Android phone.
    /// </summary>
    [ObservableProperty]
    public partial bool OtherIsAndroid { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the iPhone refuses this PC's pairing.
    /// </summary>
    [ObservableProperty]
    public partial bool NeedsRepair { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the user may pick the iPhone among the paired phones.
    /// </summary>
    [ObservableProperty]
    public partial bool CanChoosePhone { get; set; }

    /// <summary>
    /// Gets the Android phone's name, for the confirmation.
    /// </summary>
    public string AndroidName => PhoneStatusText.Name(_status.StatusOf(PhoneKind.Android), _localization);

    /// <summary>
    /// Gets or sets the folder for received files.
    /// </summary>
    [ObservableProperty]
    public partial string IncomingFolder { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets a value indicating whether Fenpo starts with Windows (the packaged startup task).
    /// </summary>
    [ObservableProperty]
    public partial bool StartWithWindows { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether Fenpo may change the startup task (not when the user or a policy
    /// turned it off in Task Manager).
    /// </summary>
    [ObservableProperty]
    public partial bool StartupChangeable { get; set; }

    /// <summary>
    /// Gets or sets the hint under the startup row.
    /// </summary>
    [ObservableProperty]
    public partial string StartupHint { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets a value indicating whether the restart banner is visible.
    /// </summary>
    [ObservableProperty]
    public partial bool RestartPending { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether iPhone notifications appear in Windows.
    /// </summary>
    [ObservableProperty]
    public partial bool ShowNotifications { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether incoming calls appear in the island.
    /// </summary>
    [ObservableProperty]
    public partial bool ShowIncomingCalls { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the PC rings for calls.
    /// </summary>
    [ObservableProperty]
    public partial bool RingForCalls { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the clipboard is shared.
    /// </summary>
    [ObservableProperty]
    public partial bool ShareClipboard { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether media keys control the phone.
    /// </summary>
    [ObservableProperty]
    public partial bool MediaControl { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether a paired phone may move the pointer and type on this PC (off by default).
    /// </summary>
    [ObservableProperty]
    public partial bool PcInputEnabled { get; set; }

    /// <summary>Gets or sets a value indicating whether the phone may ask which page is open here.</summary>
    [ObservableProperty]
    public partial bool TellsOpenPage { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the PC locks when the phone moves away.
    /// </summary>
    [ObservableProperty]
    public partial bool ProximityLock { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the PC takes the phone's photo backup.
    /// </summary>
    [ObservableProperty]
    public partial bool PhotoBackup { get; set; }

    /// <summary>
    /// Gets or sets where the backup goes and what came since Fenpo started.
    /// </summary>
    [ObservableProperty]
    public partial string BackupDetail { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets why the PC would not lock right now, or empty.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasProximityNotice))]
    public partial string ProximityNotice { get; set; } = string.Empty;

    /// <summary>
    /// Gets a value indicating whether <see cref="ProximityNotice"/> shows.
    /// </summary>
    public bool HasProximityNotice => ProximityNotice.Length > 0;

    /// <summary>
    /// Gets or sets a value indicating whether Fenpo goes quiet during a phone Focus.
    /// </summary>
    [ObservableProperty]
    public partial bool FocusSync { get; set; }

    partial void OnThemeIndexChanged(int value) => _settings.Update(s => s with { Theme = (AppTheme)value });

    partial void OnLanguageIndexChanged(int value)
    {
        _settings.Update(s => s with { Language = value > 0 ? AppLanguages.All[value - 1].Tag : AppSettings.SystemLanguage });
        RestartPending = _localization.RestartPending;
    }

    partial void OnShowNotificationsChanged(bool value) => _settings.Update(s => s with { ShowNotifications = value });

    partial void OnShowIncomingCallsChanged(bool value) => _settings.Update(s => s with { ShowIncomingCalls = value });

    partial void OnRingForCallsChanged(bool value) => _settings.Update(s => s with { RingForCalls = value });

    partial void OnShareClipboardChanged(bool value) => _settings.Update(s => s with { ShareClipboard = value });

    partial void OnMediaControlChanged(bool value) => _settings.Update(s => s with { MediaControl = value });

    partial void OnTellsOpenPageChanged(bool value) => _settings.Update(s => s with { TellsOpenPage = value });

    partial void OnPcInputEnabledChanged(bool value) => _settings.Update(s => s with { PcInputEnabled = value });

    partial void OnProximityLockChanged(bool value)
    {
        _settings.Update(s => s with { ProximityLock = value });
        ApplyProximity();
    }

    partial void OnFocusSyncChanged(bool value) => _settings.Update(s => s with { FocusSync = value });

    [RelayCommand]
    private static void Restart() => AppInstance.Restart(string.Empty);

    [RelayCommand]
    private void DismissRestart() => RestartPending = false;

    partial void OnStartWithWindowsChanged(bool value)
    {
        if (!_loadingStartup)
        {
            _ = SetStartupAsync(value);
        }
    }

    private async Task LoadStartupAsync()
    {
        var task = await StartupTask.GetAsync(_startupTaskId);
        ApplyStartup(task.State);
    }

    private async Task SetStartupAsync(bool enabled)
    {
        var task = await StartupTask.GetAsync(_startupTaskId);

        if (enabled)
        {
            ApplyStartup(await task.RequestEnableAsync());
        }
        else
        {
            task.Disable();
            ApplyStartup(task.State);
        }
    }

    private void ApplyStartup(StartupTaskState state)
    {
        _loadingStartup = true;
        StartWithWindows = state is StartupTaskState.Enabled or StartupTaskState.EnabledByPolicy;
        StartupChangeable = state is StartupTaskState.Enabled or StartupTaskState.Disabled;
        StartupHint = _localization.GetString(state switch
        {
            StartupTaskState.DisabledByUser => "Settings_StartupHintDisabledByUser",
            StartupTaskState.DisabledByPolicy or StartupTaskState.EnabledByPolicy => "Settings_StartupHintPolicy",
            _ => "Settings_StartupHint",
        });
        _loadingStartup = false;
    }

    /// <summary>
    /// Stops following the phone status.
    /// </summary>
    public void Dispose()
    {
        _status.Changed -= OnStatusChanged;
        _bluetooth.ChoicesChanged -= OnChoicesChanged;
        _proximity.StateChanged -= OnProximityChanged;
        _transfers.Changed -= OnTransfersChanged;
        _channel.Changed -= OnPhonesChanged;
    }

    /// <summary>
    /// Saves the folder of the photo backup.
    /// </summary>
    /// <param name="path">Folder path.</param>
    public void SetBackupFolder(string path)
    {
        _settings.Update(s => s with { PhotoBackupFolder = path });
        ApplyBackup();
    }

    /// <summary>
    /// Saves the folder for received files.
    /// </summary>
    /// <param name="path">Folder path.</param>
    public void SetIncomingFolder(string path)
    {
        IncomingFolder = path;
        _settings.Update(s => s with { IncomingFolder = path });
    }

    [RelayCommand]
    private void UseOtherPhone() => _status.Use(_status.Active == PhoneKind.Iphone ? PhoneKind.Android : PhoneKind.Iphone);

    private void OnStatusChanged(object? sender, PhoneStatus status) => _dispatcher.Post(() => ApplyStatus(status));

    /// <summary>
    /// Gets the further Android phones that are paired.
    /// </summary>
    public ObservableCollection<PairedPhoneViewModel> MorePhones { get; } = [];

    /// <summary>
    /// Uses one of the further phones.
    /// </summary>
    /// <param name="phone">The phone.</param>
    public void UsePhone(PairedPhoneViewModel phone)
    {
        _channel.UseAndroid(phone.Id);
        _status.Use(PhoneKind.Android);
    }

    /// <summary>
    /// Unpairs one of the further phones.
    /// </summary>
    /// <param name="phone">The phone.</param>
    /// <returns>A task.</returns>
    public Task ForgetPhoneAsync(PairedPhoneViewModel phone) => _channel.ForgetDeviceAsync(phone.Id);

    private void OnPhonesChanged(object? sender, EventArgs e) => _dispatcher.Post(ApplyMorePhones);

    private void ApplyMorePhones()
    {
        var phones = _channel.OtherAndroids.Select(d => new PairedPhoneViewModel(d.DeviceId, d.Name, _localization.GetString(_channel.IsPresent(d.DeviceId) ? "Settings_PhonePresent" : "Settings_PhoneAway"))).ToList();

        if (!phones.SequenceEqual(MorePhones))
        {
            MorePhones.Clear();
            phones.ForEach(MorePhones.Add);
        }
    }

    // The status source reports only the phone in use; the iPhone may be the other one.
    private void OnChoicesChanged(object? sender, EventArgs e) => _dispatcher.Post(() => ApplyStatus(_status.Current));

    private string Hint(PhoneStatus status) => status.ModelName is { } model
        ? _localization.Format("Settings_DeviceModelState", model, PhoneStatusText.State(status, _localization))
        : PhoneStatusText.State(status, _localization);

    partial void OnPhotoBackupChanged(bool value) => _settings.Update(s => s with { PhotoBackup = value });

    private void OnTransfersChanged(object? sender, EventArgs e) => _dispatcher.Post(ApplyBackup);

    private void ApplyBackup() => BackupDetail = _transfers.BackedUpCount is > 0 and var count ? _localization.Format("Backup_Came", _transfers.BackupFolder, count) : _transfers.BackupFolder;

    private void OnProximityChanged(object? sender, ProximityState state) => _dispatcher.Post(ApplyProximity);

    private void ApplyProximity()
    {
        var readiness = ProximityLock ? _proximity.Check(_bluetooth.ChannelState) : ProximityReadiness.Ready;
        ProximityNotice = readiness == ProximityReadiness.Ready ? string.Empty : _localization.GetString($"Proximity_{readiness}");
    }

    private void ApplyStatus(PhoneStatus status)
    {
        ApplyProximity();
        ApplyMorePhones();
        IsPaired = status.State != PhoneConnectionState.NotPaired;
        var other = _status.StatusOf(_status.Active == PhoneKind.Iphone ? PhoneKind.Android : PhoneKind.Iphone);
        var twoPhones = IsPaired && other.State != PhoneConnectionState.NotPaired;
        DeviceTitle = IsPaired ? PhoneStatusText.Name(status, _localization) : _localization.GetString("Settings_NoDevice");
        DeviceHint = !IsPaired
            ? _localization.GetString("Settings_NoDeviceHint")
            : twoPhones ? _localization.Format("Settings_InUse", Hint(status)) : Hint(status);
        OtherDeviceTitle = twoPhones ? PhoneStatusText.Name(other, _localization) : string.Empty;
        ActiveIsAndroid = IsPaired && _status.Active == PhoneKind.Android;
        OtherIsAndroid = twoPhones && _status.Active == PhoneKind.Iphone;
        OtherDeviceHint = twoPhones ? Hint(other) : string.Empty;
        NeedsRepair = _status.StatusOf(PhoneKind.Iphone).State == PhoneConnectionState.BrokenBond;
        CanChoosePhone = _bluetooth.Choices.Count > 0;
    }
}
