using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Fenpo.App.Helpers;
using Fenpo.App.Services;
using Fenpo.Core.Input;
using Fenpo.Core.Settings;
using Fenpo.Protocol.V1;
using Microsoft.UI.Dispatching;

namespace Fenpo.App.ViewModels;

/// <summary>
/// The Control page: sound in both directions, the PC's screen on the phone, the PC's mouse on the phone and the
/// phone's brightness and volumes.
/// </summary>
public sealed partial class ControlViewModel : ObservableObject, IDisposable
{
    private readonly PhoneChannel _channel;
    private readonly ISettingsStore _settings;
    private readonly SoundService _sound;
    private readonly PcScreenService _screen;
    private readonly PhonePointerService _pointer;
    private readonly PhoneSettingsService _phone;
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
    /// <param name="pointer">Mouse and keyboard.</param>
    /// <param name="phone">The phone's settings.</param>
    /// <param name="localization">Strings.</param>
    public ControlViewModel(PhoneChannel channel, ISettingsStore settings, SoundService sound, PcScreenService screen, PhonePointerService pointer, PhoneSettingsService phone, LocalizationService localization)
    {
        _channel = channel;
        _settings = settings;
        _sound = sound;
        _screen = screen;
        _pointer = pointer;
        _phone = phone;
        _localization = localization;

        // While a slider is held, the phone's answers must not pull it back.
        _settle = _dispatcher.CreateTimer();
        _settle.Interval = TimeSpan.FromMilliseconds(900);
        _settle.IsRepeating = false;
        _settle.OnTick(Follow);
        _channel.Changed += OnChanged;
        _sound.Changed += OnChanged;
        _screen.Changed += OnChanged;
        _pointer.Changed += OnChanged;
        _phone.Changed += OnChanged;
        Follow();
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

    /// <summary>Gets or sets a value indicating whether the phone may look at the PC's screen.</summary>
    [ObservableProperty]
    public partial bool ScreenAllowed { get; set; }

    /// <summary>Gets or sets who looks at it now.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsWatched))]
    public partial string Watching { get; set; } = string.Empty;

    /// <summary>Gets a value indicating whether somebody looks at it now.</summary>
    public bool IsWatched => Watching.Length > 0;

    /// <summary>Gets or sets where the phone lies: 0 nowhere, 1 left, 2 right.</summary>
    [ObservableProperty]
    public partial int Side { get; set; }

    /// <summary>Gets or sets a value indicating whether the mouse can go to the phone.</summary>
    [ObservableProperty]
    public partial bool CanPoint { get; set; }

    /// <summary>Gets or sets a value indicating whether it can go right now.</summary>
    [ObservableProperty]
    public partial bool CanGo { get; set; }

    /// <summary>Gets or sets the line under it.</summary>
    [ObservableProperty]
    public partial string PointHint { get; set; } = string.Empty;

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
        _pointer.Changed -= OnChanged;
        _phone.Changed -= OnChanged;
    }

    partial void OnSoundOnPhoneChanged(bool value) => _ = _following ? Task.CompletedTask : SwitchAsync(value, _sound.PlayOnPhoneAsync);

    partial void OnSoundOnPcChanged(bool value) => _ = _following ? Task.CompletedTask : SwitchAsync(value, _sound.PlayOnPcAsync);

    partial void OnQuietChanged(bool value) => Save(s => s with { QuietWhileOnPhone = value });

    partial void OnScreenAllowedChanged(bool value) => Save(s => s with { PcScreenOnPhone = value });

    partial void OnSideChanged(int value)
    {
        if (value >= 0)
        {
            Save(s => s with { PhoneSide = (PhoneSide)value });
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

    [RelayCommand]
    private Task StopWatchingAsync() => _screen.StopShowingAsync();

    [RelayCommand]
    private Task GoAsync() => _pointer.GoAsync();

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
            ScreenAllowed = settings.PcScreenOnPhone;
            Watching = _screen.Viewer is { } viewer ? _localization.Format("Control_Watching", viewer) : string.Empty;
            Side = (int)settings.PhoneSide;
            CanPoint = _pointer.Available;
            CanGo = CanPoint && settings.PhoneSide != PhoneSide.None && !_pointer.Active;
            PointHint = Hint(CanPoint, onIphone: false, _localization.GetString("Control_PointHint"));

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

        string SoundText(bool mine, string text) => mine && _sound.Running ? _localization.GetString("Control_SoundPlays")
            : mine ? _localization.GetString("Control_SoundWaits")
            : _sound.Failed ? _localization.GetString("Control_SoundFailed")
            : _localization.GetString(text);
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
