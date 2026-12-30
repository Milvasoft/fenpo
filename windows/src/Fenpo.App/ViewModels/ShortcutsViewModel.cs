using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Fenpo.App.Controls;
using Fenpo.App.Helpers;
using Fenpo.App.Services;
using Fenpo.Core.Settings;
using Microsoft.UI.Dispatching;

namespace Fenpo.App.ViewModels;

/// <summary>
/// One button of the shortcuts on the home page.
/// </summary>
/// <param name="Id">What it does.</param>
/// <param name="Name">Its name.</param>
/// <param name="Glyph">Its icon.</param>
/// <param name="Tone">Its colour.</param>
public sealed partial record ShortcutTile(Shortcut Id, string Name, string Glyph, IconTone Tone) : INotifyPropertyChanged
{
    /// <inheritdoc/>
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>
    /// Gets a value indicating whether what it switches is on.
    /// </summary>
    public bool IsOn { get; private set; }

    /// <summary>
    /// Gets "On" or "Off"; empty for one that switches nothing.
    /// </summary>
    public string State { get; private set; } = string.Empty;

    /// <summary>
    /// Gets what a screen reader says.
    /// </summary>
    public string Spoken => State.Length > 0 ? $"{Name}, {State}" : Name;

    /// <summary>
    /// Shows whether it is on.
    /// </summary>
    /// <param name="on">On or off.</param>
    /// <param name="state">In words.</param>
    public void Apply(bool on, string state)
    {
        if (IsOn != on || State != state)
        {
            IsOn = on;
            State = state;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
        }
    }
}

/// <summary>
/// The shortcuts and the phone's controls on the home page.
/// </summary>
public sealed partial class ShortcutsViewModel : ObservableObject, IDisposable
{
    private readonly ISettingsStore _settings;
    private readonly LocalizationService _localization;
    private readonly DispatcherQueue _dispatcher = DispatcherQueue.GetForCurrentThread();
    private readonly Dictionary<Shortcut, ShortcutTile> _tiles;

    /// <summary>
    /// Initializes a new instance of the <see cref="ShortcutsViewModel"/> class.
    /// </summary>
    /// <param name="settings">Settings.</param>
    /// <param name="control">What the PC and the phone share.</param>
    /// <param name="localization">Strings.</param>
    public ShortcutsViewModel(ISettingsStore settings, ControlViewModel control, LocalizationService localization)
    {
        _settings = settings;
        _localization = localization;
        Control = control;
        _tiles = Enum.GetValues<Shortcut>().ToDictionary(s => s, s => new ShortcutTile(s, NameOf(s, localization), GlyphOf(s), ToneOf(s)));
        Order();
        Follow();
        _settings.Changed += OnSettingsChanged;
        Control.PropertyChanged += OnControlChanged;
    }

    /// <summary>Gets the switches and sliders the Control page has too.</summary>
    public ControlViewModel Control { get; }

    /// <summary>Gets the buttons.</summary>
    public ObservableCollection<ShortcutTile> Tiles { get; } = [];

    /// <summary>
    /// The name of a shortcut.
    /// </summary>
    /// <param name="shortcut">Shortcut.</param>
    /// <param name="localization">Strings.</param>
    /// <returns>Its name.</returns>
    public static string NameOf(Shortcut shortcut, LocalizationService localization) => localization.GetString($"Shortcut_{shortcut}");

    /// <summary>
    /// The icon of a shortcut.
    /// </summary>
    /// <param name="shortcut">Shortcut.</param>
    /// <returns>A glyph.</returns>
    public static string GlyphOf(Shortcut shortcut) => shortcut switch
    {
        Shortcut.PhoneSound => "\uE7F5",
        Shortcut.PcSound => "\uE7F6",
        Shortcut.Microphone => "\uE720",
        Shortcut.Photo => "\uE722",
        Shortcut.Scan => "\uE8FE",
        Shortcut.Call => "\uE717",
        Shortcut.Note => "\uE70B",
        Shortcut.Share => "\uED14",
        Shortcut.PcScreen => "\uE7F4",
        Shortcut.PhonePage => "\uE774",
        _ => "\uE8B7",
    };

    /// <summary>
    /// Turns what a button switches on or off.
    /// </summary>
    /// <param name="shortcut">Shortcut.</param>
    /// <returns>False when it is no switch, or cannot be switched now: the page opens where it is instead.</returns>
    public bool Switch(Shortcut shortcut)
    {
        switch (shortcut)
        {
            case Shortcut.PhoneSound when Control.CanSoundOnPc:
                Control.SoundOnPc = !Control.SoundOnPc;
                return true;
            case Shortcut.PcSound when Control.CanSoundOnPhone:
                Control.SoundOnPhone = !Control.SoundOnPhone;
                return true;
            case Shortcut.Microphone when Control.CanMic:
                Control.Mic = !Control.Mic;
                return true;
            case Shortcut.PcScreen:
                Control.ScreenAllowed = !Control.ScreenAllowed;
                return true;
            default:
                return false;
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        _settings.Changed -= OnSettingsChanged;
        Control.PropertyChanged -= OnControlChanged;
        Control.Dispose();
    }

    private static IconTone ToneOf(Shortcut shortcut) => shortcut switch
    {
        Shortcut.PhoneSound => IconTone.Leaf,
        Shortcut.PcSound => IconTone.Amber,
        Shortcut.Microphone => IconTone.Bloom,
        Shortcut.Photo => IconTone.Ink,
        Shortcut.Scan => IconTone.Slate,
        Shortcut.Call => IconTone.Sky,
        Shortcut.Note => IconTone.Orange,
        Shortcut.PcScreen => IconTone.Plum,
        Shortcut.PhonePage => IconTone.Sky,
        _ => IconTone.Dusk,
    };

    private void OnSettingsChanged(object? sender, AppSettings settings) => _dispatcher.Post(Order);

    private void OnControlChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ControlViewModel.SoundOnPc) or nameof(ControlViewModel.SoundOnPhone) or nameof(ControlViewModel.Mic) or nameof(ControlViewModel.ScreenAllowed))
        {
            Follow();
        }
    }

    private void Order()
    {
        var wanted = Arrangement.Shortcuts(_settings.Current).Select(s => _tiles[s]).ToList();

        if (!wanted.SequenceEqual(Tiles))
        {
            Tiles.Clear();
            wanted.ForEach(Tiles.Add);
        }
    }

    private void Follow()
    {
        Show(Shortcut.PhoneSound, Control.SoundOnPc);
        Show(Shortcut.PcSound, Control.SoundOnPhone);
        Show(Shortcut.Microphone, Control.Mic);
        Show(Shortcut.PcScreen, Control.ScreenAllowed);

        void Show(Shortcut shortcut, bool on) => _tiles[shortcut].Apply(on, _localization.GetString(on ? "Shortcut_On" : "Shortcut_Off"));
    }
}
