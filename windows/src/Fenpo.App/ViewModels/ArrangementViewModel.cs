using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Fenpo.App.Helpers;
using Fenpo.App.Services;
using Fenpo.Core.Settings;
using Microsoft.UI.Dispatching;

namespace Fenpo.App.ViewModels;

/// <summary>
/// A menu entry or a home page card in the lists the user arranges.
/// </summary>
public sealed partial class ArrangedRow : ObservableObject
{
    private readonly Action<ArrangedRow>? _switched;
    private readonly Action<ArrangedRow, bool> _move;
    private bool _applying = true;

    /// <summary>
    /// Initializes a new instance of the <see cref="ArrangedRow"/> class.
    /// </summary>
    /// <param name="id">Name of the part or card.</param>
    /// <param name="name">Its name for the user.</param>
    /// <param name="glyph">Its icon.</param>
    /// <param name="localization">Strings.</param>
    /// <param name="switched">Called when the user turns it on or off.</param>
    /// <param name="move">Moves it; true for up.</param>
    public ArrangedRow(string id, string name, string glyph, LocalizationService localization, Action<ArrangedRow> switched, Action<ArrangedRow, bool> move)
    {
        Id = id;
        Name = name;
        Glyph = glyph;
        UpName = localization.Format("Layout_Up", name);
        DownName = localization.Format("Layout_Down", name);
        _switched = switched;
        _move = move;
    }

    /// <summary>Gets the name of the part or card in the settings.</summary>
    public string Id { get; }

    /// <summary>Gets the name for the user.</summary>
    public string Name { get; }

    /// <summary>Gets the icon.</summary>
    public string Glyph { get; }

    /// <summary>Gets what a screen reader calls the button that moves it up.</summary>
    public string UpName { get; }

    /// <summary>Gets what a screen reader calls the button that moves it down.</summary>
    public string DownName { get; }

    /// <summary>Gets or sets a value indicating whether it is on.</summary>
    [ObservableProperty]
    public partial bool IsOn { get; set; }

    /// <summary>Gets or sets a value indicating whether it can be turned on or off: a card cannot while its part is off.</summary>
    [ObservableProperty]
    public partial bool CanSwitch { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether there is a place above it.</summary>
    [ObservableProperty]
    public partial bool CanMoveUp { get; set; }

    /// <summary>Gets or sets a value indicating whether there is a place below it.</summary>
    [ObservableProperty]
    public partial bool CanMoveDown { get; set; }

    /// <summary>
    /// Moves it one place.
    /// </summary>
    /// <param name="up">True for up.</param>
    public void Move(bool up) => _move(this, up);

    /// <summary>
    /// Shows what is saved.
    /// </summary>
    /// <param name="on">Whether it is on.</param>
    /// <param name="canSwitch">Whether the user can change that.</param>
    /// <param name="index">Its place.</param>
    /// <param name="count">How many places there are.</param>
    public void Apply(bool on, bool canSwitch, int index, int count)
    {
        _applying = true;
        IsOn = on;
        CanSwitch = canSwitch;
        CanMoveUp = index > 0;
        CanMoveDown = index < count - 1;
        _applying = false;
    }

    partial void OnIsOnChanged(bool value)
    {
        if (!_applying)
        {
            _switched?.Invoke(this);
        }
    }
}

/// <summary>
/// The menu, the home page's cards and its shortcuts: their order, what shows, and which parts of Fenpo are off altogether.
/// </summary>
public sealed partial class ArrangementViewModel : ObservableObject, IDisposable
{
    private readonly ISettingsStore _settings;
    private readonly DispatcherQueue _dispatcher = DispatcherQueue.GetForCurrentThread();
    private readonly Dictionary<AppPart, ArrangedRow> _parts;
    private readonly Dictionary<HomeCard, ArrangedRow> _cards;
    private readonly Dictionary<Shortcut, ArrangedRow> _shortcuts;

    /// <summary>
    /// Initializes a new instance of the <see cref="ArrangementViewModel"/> class.
    /// </summary>
    /// <param name="settings">Settings.</param>
    /// <param name="localization">Strings.</param>
    public ArrangementViewModel(ISettingsStore settings, LocalizationService localization)
    {
        _settings = settings;
        _parts = Enum.GetValues<AppPart>().ToDictionary(part => part, part => new ArrangedRow(part.ToString(), localization.GetString($"Nav_{part}/Content"), GlyphOf(part), localization, SwitchPart, Move));
        _cards = Enum.GetValues<HomeCard>().ToDictionary(card => card, card => new ArrangedRow(card.ToString(), localization.GetString(card switch
        {
            HomeCard.Notifications => "Home_RecentNotifications/Text",
            HomeCard.Transfers => "Home_RecentTransfers/Text",
            HomeCard.Shortcuts => "Home_Shortcuts/Text",
            HomeCard.PhoneControls => "Home_PhoneControls/Text",
            HomeCard.Clipboard => "Home_Copied/Text",
            HomeCard.SendFiles => "Home_Drop/Text",
            _ => "Layout_Media",
        }), card switch
        {
            HomeCard.Shortcuts => "\uE8FC",
            HomeCard.SendFiles => "\uE896",
            _ => Arrangement.PartOf(card) is { } part ? GlyphOf(part) : "\uE768",
        }, localization, SwitchCard, Move));
        _shortcuts = Enum.GetValues<Shortcut>().ToDictionary(shortcut => shortcut, shortcut => new ArrangedRow(shortcut.ToString(), ShortcutsViewModel.NameOf(shortcut, localization), ShortcutsViewModel.GlyphOf(shortcut), localization, SwitchShortcut, Move));
        Apply(settings.Current);
        _settings.Changed += OnSettingsChanged;
    }

    /// <summary>Gets the menu's entries in the user's order.</summary>
    public ObservableCollection<ArrangedRow> Parts { get; } = [];

    /// <summary>Gets the home page's cards in the user's order.</summary>
    public ObservableCollection<ArrangedRow> Cards { get; } = [];

    /// <summary>Gets the home page's shortcuts in the user's order.</summary>
    public ObservableCollection<ArrangedRow> Shortcuts { get; } = [];

    /// <summary>Gets or sets a value indicating whether a part is off, so that some settings are dimmed.</summary>
    [ObservableProperty]
    public partial bool SomeOff { get; set; }

    /// <summary>Gets or sets a value indicating whether notifications are on.</summary>
    [ObservableProperty]
    public partial bool NotificationsOn { get; set; }

    /// <summary>Gets or sets a value indicating whether calls are on.</summary>
    [ObservableProperty]
    public partial bool CallsOn { get; set; }

    /// <summary>Gets or sets a value indicating whether files are on.</summary>
    [ObservableProperty]
    public partial bool FilesOn { get; set; }

    /// <summary>Gets or sets a value indicating whether the clipboard is on.</summary>
    [ObservableProperty]
    public partial bool ClipboardOn { get; set; }

    /// <inheritdoc/>
    public void Dispose() => _settings.Changed -= OnSettingsChanged;

    private static string GlyphOf(AppPart part) => part switch
    {
        AppPart.Notifications => "\uEA8F",
        AppPart.Messages => "\uE8BD",
        AppPart.Calls => "\uE717",
        AppPart.Files => "\uE8B7",
        AppPart.Clipboard => "\uF0E3",
        AppPart.Control => "\uE9E9",
        AppPart.Computers => "\uE977",
        AppPart.Notes => "\uE70B",
        AppPart.Activity => "\uE81C",
        _ => "\uE722",
    };

    private static void Order(ObservableCollection<ArrangedRow> shown, IReadOnlyList<ArrangedRow> wanted)
    {
        for (var i = 0; i < wanted.Count; i++)
        {
            var at = shown.IndexOf(wanted[i]);

            if (at < 0)
            {
                shown.Insert(i, wanted[i]);
            }
            else if (at != i)
            {
                shown.Move(at, i);
            }
        }
    }

    private void Move(ArrangedRow row, bool up)
    {
        if (Parts.Contains(row))
        {
            _settings.Update(s => s with { MenuParts = Arrangement.Move(Arrangement.Of<AppPart>(s.MenuParts), row.Id, up) });
        }
        else if (Shortcuts.Contains(row))
        {
            _settings.Update(s => s with { Shortcuts = Arrangement.Move(Arrangement.Of<Shortcut>(s.Shortcuts), row.Id, up) });
        }
        else
        {
            _settings.Update(s => s with { HomeCards = Arrangement.Move(Arrangement.Of<HomeCard>(s.HomeCards), row.Id, up) });
        }

        Apply(_settings.Current);
    }

    private void SwitchPart(ArrangedRow row) => _settings.Update(s => s with { MenuParts = Arrangement.Show(Arrangement.Of<AppPart>(s.MenuParts), row.Id, row.IsOn) });

    private void SwitchCard(ArrangedRow row) => _settings.Update(s => s with { HomeCards = Arrangement.Show(Arrangement.Of<HomeCard>(s.HomeCards), row.Id, row.IsOn) });

    private void SwitchShortcut(ArrangedRow row) => _settings.Update(s => s with { Shortcuts = Arrangement.Show(Arrangement.Of<Shortcut>(s.Shortcuts), row.Id, row.IsOn) });

    private void OnSettingsChanged(object? sender, AppSettings current) => _dispatcher.Post(() => Apply(_settings.Current));

    private void Apply(AppSettings current)
    {
        var parts = Arrangement.Of<AppPart>(current.MenuParts);
        var cards = Arrangement.Of<HomeCard>(current.HomeCards);
        var shortcuts = Arrangement.Of<Shortcut>(current.Shortcuts);
        Order(Parts, [.. parts.Select(i => _parts[Enum.Parse<AppPart>(i.Id)])]);
        Order(Cards, [.. cards.Select(i => _cards[Enum.Parse<HomeCard>(i.Id)])]);
        Order(Shortcuts, [.. shortcuts.Select(i => _shortcuts[Enum.Parse<Shortcut>(i.Id)])]);

        for (var i = 0; i < parts.Count; i++)
        {
            Parts[i].Apply(parts[i].Shown, true, i, parts.Count);
        }

        for (var i = 0; i < cards.Count; i++)
        {
            var possible = Arrangement.PartOf(Enum.Parse<HomeCard>(cards[i].Id)) is not { } part || current.IsOn(part);
            Cards[i].Apply(cards[i].Shown && possible, possible, i, cards.Count);
        }

        for (var i = 0; i < shortcuts.Count; i++)
        {
            var possible = current.IsOn(Arrangement.PartOf(Enum.Parse<Shortcut>(shortcuts[i].Id)));
            Shortcuts[i].Apply(shortcuts[i].Shown && possible, possible, i, shortcuts.Count);
        }

        SomeOff = parts.Any(i => !i.Shown);
        NotificationsOn = current.IsOn(AppPart.Notifications);
        CallsOn = current.IsOn(AppPart.Calls);
        FilesOn = current.IsOn(AppPart.Files);
        ClipboardOn = current.IsOn(AppPart.Clipboard);
    }
}
