using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Fenpo.App.Services;
using Fenpo.Core.Commands;
using Fenpo.Core.Settings;

namespace Fenpo.App.ViewModels;

/// <summary>
/// One command in the settings.
/// </summary>
/// <param name="Entry">The saved command.</param>
/// <param name="Detail">What it starts, for the line under its name.</param>
public sealed record PcCommandItem(PcCommandEntry Entry, string Detail)
{
    /// <summary>Gets the name.</summary>
    public string Name => Entry.Name;

    /// <summary>
    /// Gets its picture.
    /// </summary>
    public string Glyph => Views.CommandIcon.GlyphOf(Entry.Icon);

    /// <summary>
    /// Gets its colour.
    /// </summary>
    public Controls.IconTone Tone => Entry.Color is >= 1 and <= 8 ? Views.CommandIcon.Tones[(int)Entry.Color - 1] : Controls.IconTone.Slate;
}

/// <summary>
/// Settings › Commands from the phone: what the phone may start on this PC.
/// </summary>
public sealed partial class PcCommandsViewModel : ObservableObject
{
    private readonly ISettingsStore _settings;
    private readonly PcCommandService _commands;
    private readonly LocalizationService _localization;

    /// <summary>
    /// Initializes a new instance of the <see cref="PcCommandsViewModel"/> class.
    /// </summary>
    /// <param name="settings">Settings.</param>
    /// <param name="commands">Starts commands, for "Try it".</param>
    /// <param name="localization">Strings.</param>
    public PcCommandsViewModel(ISettingsStore settings, PcCommandService commands, LocalizationService localization)
    {
        _settings = settings;
        _commands = commands;
        _localization = localization;
        Apply();
    }

    /// <summary>Gets the commands.</summary>
    public ObservableCollection<PcCommandItem> Items { get; } = [];

    /// <summary>Gets or sets a value indicating whether there are none.</summary>
    [ObservableProperty]
    public partial bool IsEmpty { get; set; }

    /// <summary>Gets or sets a value indicating whether another one fits.</summary>
    [ObservableProperty]
    public partial bool CanAdd { get; set; }

    /// <summary>
    /// Gets a ready-made command to start from.
    /// </summary>
    /// <param name="kind">"sleep", "shutdown" or "restart".</param>
    /// <returns>The command; not saved yet.</returns>
    public PcCommandEntry Ready(string kind) => kind switch
    {
        "sleep" => new(NewId(), _localization.GetString("Commands_Sleep"), PcCommands.Sleep, WhenLocked: true, Icon: "moon", Color: 5),
        "shutdown" => new(NewId(), _localization.GetString("Commands_Shutdown"), "shutdown.exe", "/s /t 20", Confirm: true, WhenLocked: true, Icon: "power", Color: 1),
        _ => new(NewId(), _localization.GetString("Commands_Restart"), "shutdown.exe", "/r /t 20", Confirm: true, WhenLocked: true, Icon: "power", Color: 2),
    };

    /// <summary>
    /// Adds a command, or replaces the one with its id.
    /// </summary>
    /// <param name="entry">Command.</param>
    public void Save(PcCommandEntry entry)
    {
        _settings.Update(s => s with
        {
            PcCommands = s.PcCommands.Any(c => c.Id == entry.Id) ? [.. s.PcCommands.Select(c => c.Id == entry.Id ? entry : c)] : [.. s.PcCommands, entry],
        });
        Apply();
    }

    /// <summary>
    /// Removes a command.
    /// </summary>
    /// <param name="item">Command.</param>
    public void Remove(PcCommandItem item)
    {
        _settings.Update(s => s with { PcCommands = [.. s.PcCommands.Where(c => c.Id != item.Entry.Id)] });
        Apply();
    }

    /// <summary>
    /// Starts a command here, to see that it works.
    /// </summary>
    /// <param name="entry">Command.</param>
    /// <returns>False when Windows could not start it.</returns>
    public bool Try(PcCommandEntry entry) => _commands.Start(entry);

    private static string NewId() => Guid.NewGuid().ToString("N");

    private void Apply()
    {
        Items.Clear();

        foreach (var entry in _settings.Current.PcCommands)
        {
            var what = entry.Target switch
            {
                PcCommands.Sleep => _localization.GetString("Commands_SleepDetail"),
                PcCommands.Keys => _localization.Format("Commands_KeysDetail", entry.Arguments),
                PcCommands.Text => _localization.GetString("Commands_TextDetail"),
                PcCommands.PlayPause => _localization.GetString("CommandDialog_KindPlay/Content"),
                PcCommands.Mute => _localization.GetString("CommandDialog_KindMute/Content"),
                PcCommands.Lock => _localization.GetString("CommandDialog_KindLock/Content"),
                _ => $"{entry.Target} {entry.Arguments}".TrimEnd(),
            };
            Items.Add(new PcCommandItem(entry, entry.Confirm ? _localization.Format("Commands_WithConfirm", what) : what));
        }

        IsEmpty = Items.Count == 0;
        CanAdd = Items.Count < PcCommands.Most;
    }
}
