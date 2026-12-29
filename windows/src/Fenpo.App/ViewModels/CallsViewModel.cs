using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Fenpo.App.Helpers;
using Fenpo.App.Services;
using Fenpo.Core.Calls;
using Fenpo.Core.Contacts;
using Fenpo.Core.Devices;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Media;

namespace Fenpo.App.ViewModels;

/// <summary>
/// Calls page: calls that rang while Fenpo was running.
/// </summary>
public sealed partial class CallsViewModel : ObservableObject, IDisposable
{
    private readonly CallService _calls;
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
    public CallsViewModel(CallService calls, LocalizationService localization, PhoneActions actions, IContactSource contacts, IPhoneStatusSource status)
    {
        _actions = actions;
        _contacts = contacts;
        _status = status;
        _status.Changed += OnStatusChanged;
        _contacts.ContactsChanged += OnChanged;
        _calls = calls;
        _localization = localization;
        _calls.Log.Changed += OnChanged;
        Apply();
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

    /// <summary>Gets or sets what happened to the last number.</summary>
    [ObservableProperty]
    public partial string DialNotice { get; set; } = string.Empty;

    /// <inheritdoc/>
    public void Dispose()
    {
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
        DialNotice = _localization.GetString(await _actions.DialAsync(number, shown) ? "Dial_Sent" : "Dial_NotSent");
    }

    private void OnStatusChanged(object? sender, PhoneStatus status) => _dispatcher.Post(() =>
    {
        if (CanDial != _actions.CanDial)
        {
            Apply();
        }
    });

    private void OnChanged(object? sender, EventArgs e) => _dispatcher.Post(Apply);

    private void Apply()
    {
        CanDial = _actions.CanDial;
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
