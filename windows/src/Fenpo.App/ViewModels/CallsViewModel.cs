using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Fenpo.App.Helpers;
using Fenpo.App.Services;
using Fenpo.Core.Calls;
using Fenpo.Core.Contacts;
using Fenpo.Core.Devices;
using Fenpo.Core.Settings;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Media;

namespace Fenpo.App.ViewModels;

/// <summary>
/// Calls page: calls that rang while Fenpo was running.
/// </summary>
public sealed partial class CallsViewModel : ObservableObject, IDisposable
{
    private readonly CallService _calls;
    private readonly CallSoundService _sound;
    private readonly ISettingsStore _settings;
    private readonly DispatcherQueueTimer _clock;
    private bool _following;
    private readonly LocalizationService _localization;
    private readonly PhoneActions _actions;
    private readonly IContactSource _contacts;
    private readonly IPhoneStatusSource _status;
    private readonly DispatcherQueue _dispatcher = DispatcherQueue.GetForCurrentThread();

    /// <summary>
    /// Initializes a new instance of the <see cref="CallsViewModel"/> class.
    /// </summary>
    /// <param name="calls">Call service with the recent calls.</param>
    /// <param name="localization">Strings.</param>
    /// <param name="actions">Sends the number to the phone.</param>
    /// <param name="contacts">Numbers of the phone's contacts.</param>
    /// <param name="status">Says when the phone comes and goes.</param>
    /// <param name="sound">The sound of calls on this PC.</param>
    /// <param name="settings">Settings.</param>
    public CallsViewModel(CallService calls, LocalizationService localization, PhoneActions actions, IContactSource contacts, IPhoneStatusSource status, CallSoundService sound, ISettingsStore settings)
    {
        _actions = actions;
        _contacts = contacts;
        _status = status;
        _status.Changed += OnStatusChanged;
        _contacts.ContactsChanged += OnChanged;
        _calls = calls;
        _localization = localization;
        _calls.Log.Changed += OnChanged;
        _sound = sound;
        _settings = settings;
        _sound.Changed += OnSoundChanged;
        _clock = _dispatcher.CreateTimer();
        _clock.Interval = TimeSpan.FromSeconds(1);
        _clock.OnTick(FollowSound);
        Apply();
        FollowSound();
    }

    /// <summary>Gets the recent calls, newest first.</summary>
    public ObservableCollection<CallRowViewModel> Calls { get; } = [];

    /// <summary>Gets or sets a value indicating whether there are no calls yet.</summary>
    [ObservableProperty]
    public partial bool IsEmpty { get; set; }

    /// <summary>Gets or sets a value indicating whether the phone takes numbers from the PC.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CannotDial))]
    public partial bool CanDial { get; set; }

    /// <summary>Gets a value indicating whether the number box is off.</summary>
    public bool CannotDial => !CanDial;
    /// <summary>Gets or sets a value indicating whether calls come to the PC.</summary>
    [ObservableProperty]
    public partial bool CallsHere { get; set; }

    /// <summary>Gets or sets a value indicating whether this copy of Fenpo can take calls.</summary>
    [ObservableProperty]
    public partial bool CanCallsHere { get; set; }

    /// <summary>Gets or sets what to do, or how it stands.</summary>
    [ObservableProperty]
    public partial string CallsHereHint { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether the phone can be asked again.</summary>
    [ObservableProperty]
    public partial bool CanRetry { get; set; }

    /// <summary>Gets or sets a value indicating whether a call goes on.</summary>
    [ObservableProperty]
    public partial bool HasCall { get; set; }

    /// <summary>Gets or sets a value indicating whether the phone rings.</summary>
    [ObservableProperty]
    public partial bool IsRinging { get; set; }

    /// <summary>Gets or sets a value indicating whether the call is past ringing.</summary>
    [ObservableProperty]
    public partial bool IsTalking { get; set; }

    /// <summary>Gets or sets who it is.</summary>
    [ObservableProperty]
    public partial string CallName { get; set; } = string.Empty;

    /// <summary>Gets or sets how the call stands.</summary>
    [ObservableProperty]
    public partial string CallDetail { get; set; } = string.Empty;

    /// <summary>Gets or sets what the microphone's button does.</summary>
    [ObservableProperty]
    public partial string MuteText { get; set; } = string.Empty;

    /// <summary>Gets or sets what the button for the other device does.</summary>
    [ObservableProperty]
    public partial string MoveText { get; set; } = string.Empty;

    /// <summary>Gets or sets what happened to the last number.</summary>
    [ObservableProperty]
    public partial string DialNotice { get; set; } = string.Empty;

    /// <inheritdoc/>
    public void Dispose()
    {
        _clock.Stop();
        _sound.Changed -= OnSoundChanged;
        _calls.Log.Changed -= OnChanged;
        _status.Changed -= OnStatusChanged;
        _contacts.ContactsChanged -= OnChanged;
    }

    /// <summary>
    /// Finds people for the number box.
    /// </summary>
    /// <param name="text">Typed text.</param>
    /// <returns>Matches.</returns>
    public IReadOnlyList<ContactNumber> Suggest(string text) => DialText.Suggest(text, _contacts.Numbers);

    /// <summary>
    /// Sends a number to the phone, which asks before it calls.
    /// </summary>
    /// <param name="text">Number, or the name of somebody with one number.</param>
    /// <param name="name">Name to show on the phone.</param>
    /// <returns>A task that completes when it was sent.</returns>
    public async Task DialAsync(string text, string name = "")
    {
        if (DialText.NumberOf(text.Trim(), _contacts.Numbers) is not { } number)
        {
            DialNotice = _localization.GetString("Dial_NotANumber");
            return;
        }

        var shown = name.Length > 0 ? name : _contacts.Numbers.FirstOrDefault(c => DialText.Clean(c.Number) == number)?.Name ?? string.Empty;

        // Over the phone's own line the call starts at once; otherwise the phone asks first.
        if (_sound.CanDial && await _sound.DialAsync(number, shown))
        {
            DialNotice = string.Empty;
            return;
        }

        DialNotice = _localization.GetString(await _actions.DialAsync(number, shown) ? "Dial_Sent" : "Dial_NotSent");
    }

    /// <summary>
    /// Presses a key of the keypad during a call.
    /// </summary>
    /// <param name="key">0 to 9, * or #.</param>
    public void Press(char key) => _ = _sound.PressAsync(key);

    partial void OnCallsHereChanged(bool value)
    {
        if (!_following)
        {
            _settings.Update(s => s with { CallsOnPc = value });
        }
    }

    [RelayCommand]
    private void Retry() => _sound.LookNow();

    [RelayCommand]
    private Task AnswerAsync() => _sound.AnswerAsync();

    [RelayCommand]
    private Task EndAsync() => _sound.EndAsync();

    [RelayCommand]
    private Task MuteAsync() => _sound.MuteAsync(_sound.Call is not { Muted: true });

    [RelayCommand]
    private Task MoveAsync() => _sound.MoveAsync(_sound.Call is not { Here: true });

    private void OnSoundChanged(object? sender, EventArgs e) => _dispatcher.Post(() =>
    {
        OnStatusChanged(null, _status.Current);
        FollowSound();
    });

    private void FollowSound()
    {
        _following = true;
        CallsHere = _settings.Current.CallsOnPc && CallSoundService.IsOffered;
        _following = false;
        CanCallsHere = CallSoundService.IsOffered;
        CallsHereHint = _localization.GetString($"Calls_Here{(CallSoundService.IsOffered ? _sound.State : CallSoundState.NotOffered)}");
        CanRetry = CallsHere && _sound.State is CallSoundState.Waiting or CallSoundState.TakenElsewhere or CallSoundState.NoPhone;
        var call = _sound.Call;
        HasCall = call is not null;
        IsRinging = call is { Stage: CallStage.Ringing };
        IsTalking = call is not null && !IsRinging;

        if (call is null)
        {
            _clock.Stop();
            return;
        }

        CallName = call.Name.Length > 0 ? call.Name : _localization.GetString("Calls_Unknown");
        var place = _localization.GetString(call.Here ? "Calls_SoundHere" : "Calls_SoundOnPhone");
        CallDetail = call.Stage switch
        {
            CallStage.Ringing => _localization.GetString("Calls_Incoming"),
            CallStage.Dialing => _localization.GetString("Island_Calling"),
            CallStage.Held => _localization.GetString("Calls_Held"),
            _ => $"{CallSound.Length(DateTimeOffset.Now - (call.Since ?? DateTimeOffset.Now))} · {place}",
        };
        MuteText = _localization.GetString(call.Muted ? "Calls_Unmute" : "Calls_Mute");
        MoveText = _localization.GetString(call.Here ? "Calls_ToPhone" : "Calls_ToPc");
        _clock.Start();
    }

    private void OnStatusChanged(object? sender, PhoneStatus status) => _dispatcher.Post(() =>
    {
        if (CanDial != (_actions.CanDial || _sound.CanDial))
        {
            Apply();
        }
    });

    private void OnChanged(object? sender, EventArgs e) => _dispatcher.Post(Apply);

    private void Apply()
    {
        CanDial = _actions.CanDial || _sound.CanDial;
        Calls.Clear();

        foreach (var entry in _calls.Log.Entries)
        {
            Calls.Add(new CallRowViewModel(entry, _localization, CanDial ? DialText.NumberOf(entry.Name, _contacts.Numbers) : null));
        }

        IsEmpty = Calls.Count == 0;
    }
}

/// <summary>
/// One recent call.
/// </summary>
public sealed class CallRowViewModel(CallEntry entry, LocalizationService localization, string? number)
{
    /// <summary>Gets the number to call back; null when it is not known.</summary>
    public string? Number { get; } = number;

    /// <summary>Gets a value indicating whether the call button shows.</summary>
    public bool CanCallBack => Number is not null;

    /// <summary>Gets the call button's name for screen readers.</summary>
    public string CallBackText { get; } = localization.Format("Dial_CallName", entry.Name);

    /// <summary>Gets the caller.</summary>
    public string Name { get; } = entry.Name;

    /// <summary>Gets the avatar letter.</summary>
    public string Initial { get; } = Avatar.Initial(entry.Name);

    /// <summary>Gets the avatar fill.</summary>
    public Brush Fill { get; } = Avatar.Fill(entry.Name);

    /// <summary>Gets "Incoming call" or "Missed call".</summary>
    public string Detail { get; } = localization.GetString(entry.Kind == CallKind.Missed ? "Calls_Missed" : "Calls_Incoming");

    /// <summary>Gets when it rang.</summary>
    public string Time { get; } = NotificationRowViewModel.RelativeTime(entry.Time, localization);

    /// <summary>Gets a value indicating whether it was missed (name in red, as in the design).</summary>
    public bool IsMissed { get; } = entry.Kind == CallKind.Missed;

    /// <summary>Gets a value indicating whether it was not missed.</summary>
    public bool IsNotMissed => !IsMissed;
}
