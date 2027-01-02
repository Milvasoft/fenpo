using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Fenpo.App.Helpers;
using Fenpo.App.Services;
using Fenpo.Core.Channel;
using Fenpo.Core.Input;
using Fenpo.Core.Settings;
using Fenpo.Protocol.V1;
using Microsoft.UI.Dispatching;

namespace Fenpo.App.ViewModels;

/// <summary>
/// The Control page: sound in both directions, the PC's screen on the phone and the
/// phone's brightness and volumes.
/// </summary>
public sealed partial class ControlViewModel : ObservableObject, IDisposable
{
    private readonly PhoneChannel _channel;
    private readonly ISettingsStore _settings;
    private readonly SoundService _sound;
    private readonly PcScreenService _screen;
    private readonly PhoneSettingsService _phone;
    private readonly PhoneMicService _microphone;
    private readonly ExtraScreenService _extra;
    private readonly PadService _pad;
    private readonly DriverSetup _setup;
    private readonly SystemWindowsService _system;
    private readonly IPairedAppDevices _paired;
    private readonly IphoneScreenService _iphone;
    private readonly LocalizationService _localization;
    private readonly DispatcherQueue _dispatcher = DispatcherQueue.GetForCurrentThread();
    private readonly DispatcherQueueTimer _settle;

    // Set while the page follows the phone, so that this is not taken for the user's hand.
    private bool _following;

    /// <summary>
    /// Initializes a new instance of the <see cref="ControlViewModel"/> class.
    /// </summary>
    /// <param name="channel">Channel to the phone.</param>
    /// <param name="settings">Settings.</param>
    /// <param name="sound">Sound.</param>
    /// <param name="screen">The PC's screen.</param>
    /// <param name="phone">The phone's settings.</param>
    /// <param name="microphone">The phone as a microphone.</param>
    /// <param name="extra">The phone as a screen of its own.</param>
    /// <param name="pad">The phone as a game controller.</param>
    /// <param name="setup">Sets drivers up.</param>
    /// <param name="system">The lock screen and Windows' own questions.</param>
    /// <param name="paired">The paired phones.</param>
    /// <param name="iphone">The iPhone's screen mirroring.</param>
    /// <param name="localization">Strings.</param>
    public ControlViewModel(PhoneChannel channel, ISettingsStore settings, SoundService sound, PcScreenService screen, PhoneSettingsService phone, PhoneMicService microphone, ExtraScreenService extra, PadService pad, DriverSetup setup, SystemWindowsService system, IPairedAppDevices paired, IphoneScreenService iphone, LocalizationService localization)
    {
        _channel = channel;
        _settings = settings;
        _sound = sound;
        _screen = screen;
        _phone = phone;
        _microphone = microphone;
        _extra = extra;
        _pad = pad;
        _setup = setup;
        _system = system;
        _paired = paired;
        _iphone = iphone;
        _localization = localization;

        // While a slider is held, the phone's answers must not pull it back.
        _settle = _dispatcher.CreateTimer();
        _settle.Interval = TimeSpan.FromMilliseconds(900);
        _settle.IsRepeating = false;
        _settle.OnTick(Follow);
        _channel.Changed += OnChanged;
        _sound.Changed += OnChanged;
        _screen.Changed += OnChanged;
        _phone.Changed += OnChanged;
        _microphone.Changed += OnChanged;
        _extra.Changed += OnChanged;
        _pad.Changed += OnChanged;
        _iphone.Changed += OnChanged;
        _system.Changed += OnChanged;
        _channel.PhonesChanged += OnChanged;
        Follow();
        _ = _microphone.LookForCableAsync();
    }

    /// <summary>Gets or sets a value indicating whether the PC's sound plays on the phone.</summary>
    [ObservableProperty]
    public partial bool SoundOnPhone { get; set; }

    /// <summary>Gets or sets a value indicating whether the phone can play it.</summary>
    [ObservableProperty]
    public partial bool CanSoundOnPhone { get; set; }

    /// <summary>Gets or sets the line under it.</summary>
    [ObservableProperty]
    public partial string SoundOnPhoneHint { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether the PC's speakers are silent meanwhile.</summary>
    [ObservableProperty]
    public partial bool Quiet { get; set; }

    /// <summary>Gets or sets a value indicating whether the phone's sound plays on the PC.</summary>
    [ObservableProperty]
    public partial bool SoundOnPc { get; set; }

    /// <summary>Gets or sets a value indicating whether the phone can send it.</summary>
    [ObservableProperty]
    public partial bool CanSoundOnPc { get; set; }

    /// <summary>Gets or sets the line under it.</summary>
    [ObservableProperty]
    public partial string SoundOnPcHint { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether the phone may control this PC.</summary>
    [ObservableProperty]
    public partial bool ScreenAllowed { get; set; }

    /// <summary>Gets or sets how far, as the number of a <see cref="PhoneControl"/>.</summary>
    [ObservableProperty]
    public partial int ScreenMode { get; set; }

    /// <summary>Gets or sets who looks at it now.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsWatched))]
    public partial string Watching { get; set; } = string.Empty;

    /// <summary>Gets a value indicating whether somebody looks at it now.</summary>
    public bool IsWatched => Watching.Length > 0;

    /// <summary>Gets or sets a value indicating whether the phone is the PC's microphone.</summary>
    [ObservableProperty]
    public partial bool Mic { get; set; }

    /// <summary>Gets or sets a value indicating whether it can be.</summary>
    [ObservableProperty]
    public partial bool CanMic { get; set; }

    /// <summary>Gets or sets the line under it.</summary>
    [ObservableProperty]
    public partial string MicHint { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether the PC has no virtual cable for it.</summary>
    [ObservableProperty]
    public partial bool NeedsCable { get; set; }

    /// <summary>Gets or sets the line under the lock screen and administrator questions.</summary>
    [ObservableProperty]
    public partial string SystemHint { get; set; } = string.Empty;

    /// <summary>Gets or sets what its button does.</summary>
    [ObservableProperty]
    public partial string SystemAction { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether the phones to pick are shown.</summary>
    [ObservableProperty]
    public partial bool PicksSystemPhones { get; set; }

    /// <summary>Gets the phones that can be allowed there.</summary>
    public ObservableCollection<SystemPhoneRow> SystemPhones { get; } = [];

    /// <summary>Gets a value indicating whether the button removes the system helper.</summary>
    public bool RemovesSystem => _system.IsInstalled && !_system.NeedsUpdate;

    /// <summary>Gets or sets the line under the screen of its own.</summary>
    [ObservableProperty]
    public partial string OwnScreenHint { get; set; } = string.Empty;

    /// <summary>Gets or sets what its button does.</summary>
    [ObservableProperty]
    public partial string OwnScreenAction { get; set; } = string.Empty;

    /// <summary>Gets a value indicating whether the driver of it is there.</summary>
    public bool HasOwnScreen => _extra.IsInstalled;

    /// <summary>Gets or sets a value indicating whether a driver is being set up.</summary>
    [ObservableProperty]
    public partial bool SettingUp { get; set; }

    /// <summary>Gets or sets a value indicating whether the PC waits for the iPhone's screen.</summary>
    [ObservableProperty]
    public partial bool Iphone { get; set; }

    /// <summary>Gets or sets a value indicating whether the program for it is there.</summary>
    [ObservableProperty]
    public partial bool CanIphone { get; set; }

    /// <summary>Gets or sets the line under it.</summary>
    [ObservableProperty]
    public partial string IphoneHint { get; set; } = string.Empty;

    /// <summary>Gets where the program comes from.</summary>
    public Uri IphonePage => IphoneScreenService.Page;

    /// <summary>Gets a value indicating whether the iPhone's screen is offered in this build.</summary>
    public bool OffersIphone => IphoneScreenService.IsOffered;

    /// <summary>Gets or sets the line under the game controller.</summary>
    [ObservableProperty]
    public partial string PadHint { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether the phone is one now.</summary>
    [ObservableProperty]
    public partial bool PadPlays { get; set; }

    /// <summary>Gets or sets a value indicating whether the user has not allowed input from the phone.</summary>
    [ObservableProperty]
    public partial bool PadForbidden { get; set; }

    /// <summary>Gets or sets how games see it: 0 as a controller, 1 as a keyboard and mouse.</summary>
    [ObservableProperty]
    public partial int PadHow { get; set; }

    /// <summary>Gets or sets the line under it.</summary>
    [ObservableProperty]
    public partial string PadHowHint { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether the driver of a real controller is missing.</summary>
    [ObservableProperty]
    public partial bool NeedsPadDriver { get; set; }

    /// <summary>Gets or sets a value indicating whether the phone says how bright and loud it is.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NoPhoneSettings))]
    public partial bool HasPhoneSettings { get; set; }

    /// <summary>Gets a value indicating whether it does not.</summary>
    public bool NoPhoneSettings => !HasPhoneSettings;

    /// <summary>Gets or sets why not.</summary>
    [ObservableProperty]
    public partial string PhoneSettingsHint { get; set; } = string.Empty;

    /// <summary>Gets or sets the phone's brightness.</summary>
    [ObservableProperty]
    public partial double Brightness { get; set; }

    /// <summary>Gets or sets a value indicating whether it can be set.</summary>
    [ObservableProperty]
    public partial bool CanBrightness { get; set; }

    /// <summary>Gets or sets the line under it.</summary>
    [ObservableProperty]
    public partial string BrightnessHint { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether the phone sets it by the light around it.</summary>
    [ObservableProperty]
    public partial bool BrightnessAuto { get; set; }

    /// <summary>Gets or sets the volume of the ringtone.</summary>
    [ObservableProperty]
    public partial double RingVolume { get; set; }

    /// <summary>Gets or sets a value indicating whether it can be set.</summary>
    [ObservableProperty]
    public partial bool CanRing { get; set; }

    /// <summary>Gets or sets the volume of alarms.</summary>
    [ObservableProperty]
    public partial double AlarmVolume { get; set; }

    /// <summary>Gets or sets a value indicating whether it can be set.</summary>
    [ObservableProperty]
    public partial bool CanAlarm { get; set; }

    /// <summary>Gets or sets what the phone does for a call: 0 rings, 1 vibrates, 2 nothing.</summary>
    [ObservableProperty]
    public partial int RingModeIndex { get; set; } = -1;

    /// <summary>Gets or sets the line under it.</summary>
    [ObservableProperty]
    public partial string RingModeHint { get; set; } = string.Empty;

    /// <inheritdoc/>
    public void Dispose()
    {
        _settle.Stop();
        _channel.Changed -= OnChanged;
        _sound.Changed -= OnChanged;
        _screen.Changed -= OnChanged;
        _phone.Changed -= OnChanged;
        _microphone.Changed -= OnChanged;
        _extra.Changed -= OnChanged;
        _pad.Changed -= OnChanged;
        _iphone.Changed -= OnChanged;
        _system.Changed -= OnChanged;
        _channel.PhonesChanged -= OnChanged;
    }

    partial void OnSoundOnPhoneChanged(bool value) => _ = _following ? Task.CompletedTask : SwitchAsync(value, _sound.PlayOnPhoneAsync);

    partial void OnSoundOnPcChanged(bool value) => _ = _following ? Task.CompletedTask : SwitchAsync(value, _sound.PlayOnPcAsync);

    partial void OnQuietChanged(bool value) => Save(s => s with { QuietWhileOnPhone = value });

    partial void OnScreenAllowedChanged(bool value)
    {
        Save(s => s.WithPhone(value ? PhoneControl.SeeAndUse : PhoneControl.Off));
        Follow();
    }

    partial void OnScreenModeChanged(int value)
    {
        if (value >= 0)
        {
            Save(s => s.WithPhone((PhoneControl)value));
        }
    }

    partial void OnBrightnessChanged(double value) => Tell(new PhoneSettingsChange { BrightnessPercent = (uint)value });

    partial void OnBrightnessAutoChanged(bool value) => Tell(new PhoneSettingsChange { BrightnessAuto = value });

    partial void OnRingVolumeChanged(double value) => Tell(new PhoneSettingsChange { RingPercent = (uint)value });

    partial void OnAlarmVolumeChanged(double value) => Tell(new PhoneSettingsChange { AlarmPercent = (uint)value });

    partial void OnRingModeIndexChanged(int value)
    {
        if (value >= 0)
        {
            Tell(new PhoneSettingsChange { RingMode = (RingMode)(value + 1) });
        }
    }

    partial void OnMicChanged(bool value) => _ = _following ? Task.CompletedTask : SwitchMicAsync(value);

    partial void OnPadHowChanged(int value)
    {
        if (value >= 0)
        {
            Save(s => s with { PadAsKeys = value == 1 });
        }
    }

    partial void OnIphoneChanged(bool value)
    {
        if (_following)
        {
            return;
        }

        if (value)
        {
            _iphone.Begin();
        }
        else
        {
            _iphone.End();
        }

        _dispatcher.Post(Follow);
    }

    /// <summary>
    /// Takes the program the user pointed at.
    /// </summary>
    /// <param name="path">The file.</param>
    /// <returns>False when it is another program.</returns>
    public bool UseReceiver(string path)
    {
        if (!Core.Media.ScreenReceiver.IsKnown(path))
        {
            return false;
        }

        _settings.Update(s => s with { ScreenReceiver = path });
        Follow();
        return true;
    }

    /// <summary>
    /// Sets the driver of a real controller up. The user has said yes.
    /// </summary>
    /// <returns>What to tell the user.</returns>
    public Task<string> SetUpPadAsync() => SetUpAsync(() => _setup.InstallAsync(DriverPackage.Controller), "Setup_PadDone");

    /// <summary>
    /// Sets the screen of its own up, or takes it away. The user has said yes.
    /// </summary>
    /// <returns>What to tell the user.</returns>
    public Task<string> SetUpOwnScreenAsync() => HasOwnScreen ? SetUpAsync(_extra.UninstallAsync, "Setup_ScreenGone") : SetUpAsync(_extra.InstallAsync, "Setup_ScreenDone");

    /// <summary>
    /// Installs, updates or removes the system helper. The user has said yes.
    /// </summary>
    /// <returns>What to tell the user.</returns>
    public Task<string> SetUpSystemAsync() => RemovesSystem ? SetUpAsync(_system.UninstallAsync, "Setup_SystemGone", "Setup_SystemFailed") : SetUpAsync(_system.InstallAsync, "Setup_SystemDone", "Setup_SystemFailed");

    [RelayCommand]
    private Task LookForCableAsync() => _microphone.LookForCableAsync();

    [RelayCommand]
    private void AllowPad()
    {
        _settings.Update(s => s with { PcInputEnabled = true });
        Follow();
    }

    [RelayCommand]
    private Task StopPadAsync() => _pad.StopPlayingAsync();

    [RelayCommand]
    private Task StopWatchingAsync() => _screen.StopShowingAsync();

    private async Task<string> SetUpAsync(Func<Task<SetupResult>> work, string done, string? failed = null)
    {
        SettingUp = true;

        try
        {
            var result = await work();
            return result == SetupResult.NotApproved ? string.Empty : _localization.GetString(result == SetupResult.Done ? done : failed ?? $"Setup_{result}");
        }
        finally
        {
            SettingUp = false;
            Follow();
        }
    }

    private async Task SwitchMicAsync(bool on)
    {
        if (on)
        {
            await _microphone.ListenAsync();
        }
        else
        {
            await _microphone.StopListeningAsync();
        }

        _dispatcher.Post(Follow);
    }

    private async Task SwitchAsync(bool on, Func<Task<bool>> start)
    {
        if (on)
        {
            await start();
        }
        else
        {
            await _sound.StopSoundAsync();
        }

        _dispatcher.Post(Follow);
    }

    private void Tell(PhoneSettingsChange change)
    {
        if (!_following)
        {
            _phone.Set(change);
            _settle.Stop();
            _settle.Start();
        }
    }

    private void Save(Func<AppSettings, AppSettings> change)
    {
        if (!_following)
        {
            _settings.Update(change);
        }
    }

    private void OnChanged(object? sender, EventArgs e) => _dispatcher.Post(Follow);

    private void Follow()
    {
        _following = true;

        try
        {
            var settings = _settings.Current;
            var connected = _channel.IsConnected;
            var iphone = connected && _channel.Phone?.Platform == DevicePlatform.Ios;
            var direction = _sound.Direction;
            CanSoundOnPhone = _sound.CanPlayOnPhone;
            SoundOnPhone = direction == SoundDirection.ToPhone;
            SoundOnPhoneHint = Hint(CanSoundOnPhone, onIphone: true, SoundText(direction == SoundDirection.ToPhone, "Control_SoundOnPhoneHint"));
            Quiet = settings.QuietWhileOnPhone;
            CanSoundOnPc = _sound.CanPlayOnPc;
            SoundOnPc = direction == SoundDirection.ToPc;
            SoundOnPcHint = Hint(CanSoundOnPc, onIphone: false, SoundText(direction == SoundDirection.ToPc, "Control_SoundOnPcHint"));
            var control = settings.OfPhone();
            ScreenAllowed = control != PhoneControl.Off;
            ScreenMode = control == PhoneControl.Off ? ScreenMode : (int)control;
            Watching = _screen.Viewer is { } viewer ? _localization.Format("Control_Watching", viewer) : string.Empty;
            FollowSystem(settings);
            CanMic = _microphone.Available;
            Mic = _microphone.Active;
            NeedsCable = _microphone.Cable is null;
            MicHint = Hint(CanMic, onIphone: true, MicText());
            OwnScreenHint = _localization.GetString(!_extra.IsInstalled ? "Control_OwnScreenOff" : _screen.ViewerHasOwnScreen ? "Control_OwnScreenOn" : settings.PcScreenOnPhone ? "Control_OwnScreenReady" : "Control_OwnScreenNotAllowed");
            OwnScreenAction = _localization.GetString(_extra.IsInstalled ? "Control_OwnScreenRemove" : "Control_OwnScreenSetUp");
            var receiver = _iphone.Program;
            CanIphone = receiver is not null;
            Iphone = _iphone.Running;
            IphoneHint = receiver is null ? _localization.GetString("Control_IphoneNone")
                : !Iphone ? _localization.GetString("Control_IphoneHint")
                : receiver.Name is { } shown ? _localization.Format("Control_IphoneOn", shown)
                : _localization.GetString("Control_IphoneOnTray");
            PadPlays = _pad.Mode != PadMode.Unspecified;
            PadForbidden = !settings.PcInputEnabled;
            PadHint = _localization.GetString(PadPlays ? _pad.Mode == PadMode.Controller ? "Control_PadIsController" : "Control_PadIsKeys" : settings.PcInputEnabled ? "Control_PadReady" : "Control_PadNotAllowed");
            NeedsPadDriver = !PadService.HasDriver;
            PadHow = settings.PadAsKeys || NeedsPadDriver ? 1 : 0;
            PadHowHint = _localization.GetString(NeedsPadDriver ? "Control_PadNeedsDriver" : settings.PadAsKeys ? "Control_PadHowKeys" : "Control_PadHowController");

            if (!_settle.IsRunning)
            {
                FollowPhone(iphone);
            }
        }
        finally
        {
            _following = false;
        }

        string Hint(bool can, bool onIphone, string text) => (can, _channel.IsConnected, _channel.Phone?.Platform) switch
        {
            (true, _, _) or (_, false, _) => text,
            (_, _, DevicePlatform.Ios) when !onIphone => _localization.GetString("Control_NotOnIphone"),
            _ => _localization.GetString("Control_OldPhoneApp"),
        };

        string MicText() => _microphone switch
        {
            { Active: true, Cable: null } => _localization.GetString("Control_MicNoCable"),
            { Running: true, Muted: true } => _localization.GetString("Control_MicMuted"),
            { Running: true, Cable: { } cable } => _localization.Format("Control_MicOn", cable.Microphone.Name),
            { Active: true } => _localization.GetString("Control_MicWaits"),
            { Failed: true } => _localization.GetString("Control_MicFailed"),
            { Cable: null } => _localization.GetString("Control_MicNeedsCable"),
            _ => _localization.GetString("Control_MicHint"),
        };

        string SoundText(bool mine, string text) => mine && _sound.Running ? _localization.GetString("Control_SoundPlays")
            : mine ? _localization.GetString("Control_SoundWaits")
            : _sound.Failed ? _localization.GetString("Control_SoundFailed")
            : _localization.GetString(text);
    }

    private void FollowSystem(AppSettings settings)
    {
        SystemAction = _localization.GetString(!_system.IsInstalled ? "Control_SystemSetUp" : _system.NeedsUpdate ? "Control_SystemUpdate" : "Control_SystemRemove");
        var phones = _paired.All;
        PicksSystemPhones = ScreenAllowed && _system.IsInstalled && phones.Count > 0;
        SystemHint = _localization.GetString(!_system.IsInstalled ? "Control_SystemOff" : _system.NeedsUpdate ? "Control_SystemOld" : phones.Count == 0 ? "Control_SystemNoPhone" : "Control_SystemPick");

        if (!SystemPhones.Select(p => (p.Id, p.Name)).SequenceEqual(phones.Select(p => (p.DeviceId, p.Name))))
        {
            SystemPhones.Clear();

            foreach (var phone in phones)
            {
                SystemPhones.Add(new SystemPhoneRow(phone.DeviceId, phone.Name, _settings));
            }
        }

        foreach (var row in SystemPhones)
        {
            row.Follow(settings);
        }
    }

    private void FollowPhone(bool iphone)
    {
        var phone = _phone.Current;
        HasPhoneSettings = phone is not null;
        PhoneSettingsHint = _localization.GetString(!_channel.IsConnected ? "Control_PhoneAway" : iphone ? "Control_NotOnIphone" : "Control_OldPhoneApp");

        if (phone is null)
        {
            return;
        }

        CanBrightness = phone.HasBrightnessPercent && !phone.BrightnessNeedsPermission;
        Brightness = phone.BrightnessPercent;
        BrightnessAuto = phone.BrightnessAuto;
        BrightnessHint = phone.BrightnessNeedsPermission ? _localization.GetString("Control_BrightnessPermission") : string.Empty;
        CanRing = phone.HasRingPercent;
        RingVolume = phone.RingPercent;
        CanAlarm = phone.HasAlarmPercent;
        AlarmVolume = phone.AlarmPercent;
        RingModeIndex = (int)phone.RingMode - 1;
        RingModeHint = _localization.GetString(phone.SilentNeedsPermission ? "Control_SilentPermission" : "Control_RingModeHint");
    }
}
