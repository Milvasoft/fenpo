using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Fenpo.App.Helpers;
using Fenpo.App.Services;
using Fenpo.Core.Notifications;
using Fenpo.Core.Settings;
using Microsoft.UI.Dispatching;

namespace Fenpo.App.ViewModels;

/// <summary>
/// One phone app in the notification rules.
/// </summary>
public sealed partial class PhoneAppRuleItem : ObservableObject
{
    private readonly Action<PhoneAppRuleItem>? _changed;

    /// <summary>
    /// Initializes a new instance of the <see cref="PhoneAppRuleItem"/> class.
    /// </summary>
    /// <param name="rule">The saved rule.</param>
    /// <param name="choices">Names of the choices, in the order of <see cref="NotificationShow"/>.</param>
    /// <param name="changed">Called when the user chooses.</param>
    public PhoneAppRuleItem(PhoneAppRule rule, IReadOnlyList<string> choices, Action<PhoneAppRuleItem> changed)
    {
        AppId = rule.AppId;
        Name = rule.Name;
        Choices = choices;
        ShowIndex = (int)rule.Show;
        _changed = changed;
    }

    /// <summary>Gets the app's bundle or package id.</summary>
    public string AppId { get; }

    /// <summary>Gets the app's name.</summary>
    public string Name { get; }

    /// <summary>Gets the names of the choices.</summary>
    public IReadOnlyList<string> Choices { get; }

    /// <summary>Gets or sets the choice, an index of <see cref="NotificationShow"/>.</summary>
    [ObservableProperty]
    public partial int ShowIndex { get; set; }

    // A combo box says -1 while its list goes away.
    partial void OnShowIndexChanged(int value)
    {
        if (value >= 0)
        {
            _changed?.Invoke(this);
        }
    }
}

/// <summary>
/// Settings › Notifications: which appear, when and with how much text, one-time codes, and alerts about the phone.
/// </summary>
public sealed partial class NotificationSettingsViewModel : ObservableObject, IDisposable
{
    private readonly ISettingsStore _settings;
    private readonly IReadOnlyList<string> _choices;
    private readonly DispatcherQueue _dispatcher = DispatcherQueue.GetForCurrentThread();
    private readonly bool _loading = true;

    /// <summary>
    /// Initializes a new instance of the <see cref="NotificationSettingsViewModel"/> class.
    /// </summary>
    /// <param name="settings">Settings.</param>
    /// <param name="localization">Strings.</param>
    public NotificationSettingsViewModel(ISettingsStore settings, LocalizationService localization)
    {
        _settings = settings;
        _choices = [localization.GetString("Rules_Show"), localization.GetString("Rules_WithoutText"), localization.GetString("Rules_ListOnly")];
        var current = settings.Current;
        HideText = current.HideNotificationText;
        QuietHours = current.QuietHours;
        QuietFrom = current.QuietFrom.ToTimeSpan();
        QuietTo = current.QuietTo.ToTimeSpan();
        CopyCodes = current.CopyCodes;
        LowBatteryAlert = current.LowBatteryAlert;
        AwayAlert = current.AwayAlert;
        HideFromCapture = current.HideFromCapture;
        Apply(current);
        _settings.Changed += OnSettingsChanged;
        _loading = false;
    }

    /// <summary>Gets the phone apps that showed a notification, by name.</summary>
    public ObservableCollection<PhoneAppRuleItem> Apps { get; } = [];

    /// <summary>Gets the clock of the time pickers: 24 hours, or 12 where the app's language counts so.</summary>
    public string Clock { get; } = System.Globalization.CultureInfo.CurrentUICulture.DateTimeFormat.ShortTimePattern.Contains('H', StringComparison.Ordinal) ? "24HourClock" : "12HourClock";

    /// <summary>Gets or sets a value indicating whether no app showed a notification yet.</summary>
    [ObservableProperty]
    public partial bool NoApps { get; set; }

    /// <summary>Gets or sets a value indicating whether Windows notifications only name the app.</summary>
    [ObservableProperty]
    public partial bool HideText { get; set; }

    /// <summary>Gets or sets a value indicating whether there are quiet hours.</summary>
    [ObservableProperty]
    public partial bool QuietHours { get; set; }

    /// <summary>Gets or sets when they start.</summary>
    [ObservableProperty]
    public partial TimeSpan QuietFrom { get; set; }

    /// <summary>Gets or sets when they end.</summary>
    [ObservableProperty]
    public partial TimeSpan QuietTo { get; set; }

    /// <summary>Gets or sets a value indicating whether one-time codes are copied by themselves.</summary>
    [ObservableProperty]
    public partial bool CopyCodes { get; set; }

    /// <summary>Gets or sets a value indicating whether a low battery is announced.</summary>
    [ObservableProperty]
    public partial bool LowBatteryAlert { get; set; }

    /// <summary>Gets or sets a value indicating whether a phone that stays away is announced.</summary>
    [ObservableProperty]
    public partial bool AwayAlert { get; set; }

    /// <summary>Gets or sets a value indicating whether Fenpo is left out of screen sharing.</summary>
    [ObservableProperty]
    public partial bool HideFromCapture { get; set; }

    /// <inheritdoc/>
    public void Dispose() => _settings.Changed -= OnSettingsChanged;

    partial void OnHideTextChanged(bool value) => Save(s => s with { HideNotificationText = value });

    partial void OnQuietHoursChanged(bool value) => Save(s => s with { QuietHours = value });

    partial void OnQuietFromChanged(TimeSpan value) => Save(s => s with { QuietFrom = TimeOnly.FromTimeSpan(value) });

    partial void OnQuietToChanged(TimeSpan value) => Save(s => s with { QuietTo = TimeOnly.FromTimeSpan(value) });

    partial void OnCopyCodesChanged(bool value) => Save(s => s with { CopyCodes = value });

    partial void OnLowBatteryAlertChanged(bool value) => Save(s => s with { LowBatteryAlert = value });

    partial void OnAwayAlertChanged(bool value) => Save(s => s with { AwayAlert = value });

    partial void OnHideFromCaptureChanged(bool value) => Save(s => s with { HideFromCapture = value });

    private void Save(Func<AppSettings, AppSettings> change)
    {
        if (!_loading)
        {
            _settings.Update(change);
        }
    }

    private void OnRuleChanged(PhoneAppRuleItem item) => _settings.Update(s => s with
    {
        PhoneApps = [.. s.PhoneApps.Select(a => a.AppId == item.AppId ? a with { Show = (NotificationShow)item.ShowIndex } : a)],
    });

    private void OnSettingsChanged(object? sender, AppSettings current) => _dispatcher.Post(() => Apply(current));

    // Apps come in while the page is open; rows that are there keep their place.
    private void Apply(AppSettings current)
    {
        foreach (var app in current.PhoneApps.Where(a => Apps.All(i => i.AppId != a.AppId)).OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            Apps.Add(new PhoneAppRuleItem(app, _choices, OnRuleChanged));
        }

        NoApps = Apps.Count == 0;
    }
}
