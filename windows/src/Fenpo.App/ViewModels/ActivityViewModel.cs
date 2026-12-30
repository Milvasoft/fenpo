using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Fenpo.App.Controls;
using Fenpo.App.Helpers;
using Fenpo.App.Services;
using Fenpo.Core.Activity;
using Microsoft.UI.Dispatching;

namespace Fenpo.App.ViewModels;

/// <summary>
/// One line of the Activity page.
/// </summary>
/// <param name="Glyph">Icon.</param>
/// <param name="Tone">Its colour.</param>
/// <param name="Text">What happened.</param>
/// <param name="Detail">Phone and file.</param>
/// <param name="Time">Time of day.</param>
public sealed record ActivityRow(string Glyph, IconTone Tone, string Text, string Detail, string Time);

/// <summary>
/// The lines of one day.
/// </summary>
/// <param name="Title">"Today", "Yesterday" or the date.</param>
/// <param name="Rows">Lines, newest first.</param>
public sealed record ActivityDay(string Title, IReadOnlyList<ActivityRow> Rows);

/// <summary>
/// The Activity page.
/// </summary>
public sealed partial class ActivityViewModel : ObservableObject, IDisposable
{
    private readonly ActivityLog _log;
    private readonly LocalizationService _localization;
    private readonly DispatcherQueue _dispatcher = DispatcherQueue.GetForCurrentThread();

    /// <summary>
    /// Initializes a new instance of the <see cref="ActivityViewModel"/> class.
    /// </summary>
    /// <param name="log">The list.</param>
    /// <param name="localization">Strings.</param>
    public ActivityViewModel(ActivityLog log, LocalizationService localization)
    {
        _log = log;
        _localization = localization;
        _log.Changed += OnChanged;
        Refresh();
    }

    /// <summary>Gets the days, newest first.</summary>
    public ObservableCollection<ActivityDay> Days { get; } = [];

    /// <summary>Gets or sets a value indicating whether nothing happened yet.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLines))]
    public partial bool IsEmpty { get; set; }

    /// <summary>Gets a value indicating whether there is something to clear.</summary>
    public bool HasLines => !IsEmpty;

    /// <inheritdoc/>
    public void Dispose() => _log.Changed -= OnChanged;

    [RelayCommand]
    private void Clear() => _log.Clear();

    private static (string Glyph, IconTone Tone) LookOf(ActivityKind kind) => kind switch
    {
        ActivityKind.Connected => ("\uE8EA", IconTone.Leaf),
        ActivityKind.Disconnected => ("\uE8EA", IconTone.Slate),
        ActivityKind.FilesSent => ("\uE898", IconTone.Sky),
        ActivityKind.FilesReceived => ("\uE896", IconTone.Leaf),
        ActivityKind.TransferFailed => ("\uE7BA", IconTone.Bloom),
        ActivityKind.CommandRun => ("\uE756", IconTone.Dusk),
        ActivityKind.PcLocked => ("\uE72E", IconTone.Ink),
        ActivityKind.PcScreenShown => ("\uE7F4", IconTone.Plum),
        ActivityKind.PhoneScreenShown => ("\uE8EA", IconTone.Plum),
        ActivityKind.PcSoundPlayed or ActivityKind.PhoneSoundPlayed => ("\uE767", IconTone.Amber),
        ActivityKind.MouseOnPhone => ("\uE962", IconTone.Dusk),
        ActivityKind.SharedByLink => ("\uE71B", IconTone.Sky),
        _ => ("\uE946", IconTone.Slate),
    };

    private void OnChanged(object? sender, EventArgs e) => _dispatcher.Post(Refresh);

    private void Refresh()
    {
        Days.Clear();

        foreach (var day in _log.Entries.GroupBy(e => e.At.ToLocalTime().Date))
        {
            var title = day.Key == DateTime.Today ? _localization.GetString("Activity_Today")
                : day.Key == DateTime.Today.AddDays(-1) ? _localization.GetString("Time_Yesterday")
                : day.Key.ToString("d MMMM dddd", CultureInfo.CurrentUICulture);
            Days.Add(new ActivityDay(title, [.. day.Select(RowOf)]));
        }

        IsEmpty = Days.Count == 0;
    }

    private ActivityRow RowOf(ActivityEntry entry)
    {
        var (glyph, tone) = LookOf(entry.Kind);
        var file = entry.Count > 1 ? _localization.Format("Files_AndMore", entry.Detail, entry.Count - 1) : entry.Detail;
        return new ActivityRow(glyph, tone, _localization.GetString($"Activity_{entry.Kind}"), string.Join(" · ", new[] { file, entry.Phone }.Where(t => t.Length > 0)), entry.At.ToLocalTime().ToString("t", CultureInfo.CurrentUICulture));
    }
}
