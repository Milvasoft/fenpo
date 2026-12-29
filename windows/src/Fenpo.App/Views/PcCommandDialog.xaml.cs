using Fenpo.App.Controls;
using Fenpo.App.Services;
using Fenpo.App.ViewModels;
using Fenpo.Core.Commands;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.Storage.Pickers;
using Windows.System;
using Windows.UI.Core;

namespace Fenpo.App.Views;

/// <summary>
/// A picture a command can have.
/// </summary>
/// <param name="Id">Its name in the protocol.</param>
/// <param name="Glyph">How Windows draws it.</param>
/// <param name="Name">What a screen reader says.</param>
public sealed record CommandIcon(string Id, string Glyph, string Name)
{
    /// <summary>
    /// Gets the colours a command can have, in the protocol's order (protocol/README.md, PC commands).
    /// </summary>
    public static IReadOnlyList<IconTone> Tones { get; } = [IconTone.Bloom, IconTone.Orange, IconTone.Leaf, IconTone.Sky, IconTone.Dusk, IconTone.Plum, IconTone.Slate, IconTone.Amber];

    /// <summary>
    /// Gets how Windows draws a picture of the protocol's list.
    /// </summary>
    /// <param name="id">Its name, or empty for none.</param>
    /// <returns>A Segoe Fluent Icons character.</returns>
    public static string GlyphOf(string id) => id switch
    {
        "play" => "\uE768",
        "stop" => "\uE71A",
        "folder" => "\uE8B7",
        "globe" => "\uE774",
        "music" => "\uE8D6",
        "volume" => "\uE767",
        "mic" => "\uE720",
        "screen" => "\uE7F4",
        "lock" => "\uE72E",
        "moon" => "\uE708",
        "power" => "\uE7E8",
        "camera" => "\uE722",
        "game" => "\uE7FC",
        "mail" => "\uE715",
        "chat" => "\uE8BD",
        "code" => "\uE943",
        "print" => "\uE749",
        "star" => "\uE734",
        "home" => "\uE80F",
        "light" => "\uE82F",
        "keyboard" => "\uE765",
        _ => "\uE756",
    };
}

/// <summary>
/// Adds or changes a command the phone can start.
/// </summary>
public sealed partial class PcCommandDialog : ContentDialog
{
    private readonly PcCommandsViewModel _commands;
    private readonly string? _id;
    private readonly bool _loaded;
    private string _suggested = string.Empty;

    /// <summary>
    /// Initializes a new instance of the <see cref="PcCommandDialog"/> class.
    /// </summary>
    /// <param name="commands">The list it saves to.</param>
    /// <param name="entry">Command to start from, or null for an empty one.</param>
    public PcCommandDialog(PcCommandsViewModel commands, PcCommandEntry? entry)
    {
        _commands = commands;
        _id = entry?.Id;
        InitializeComponent();
        NameBox.Text = entry?.Name ?? string.Empty;
        var kind = KindBox.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == entry?.Target);
        KindBox.SelectedItem = kind ?? KindBox.Items[0];
        TargetBox.Text = kind is null ? entry?.Target ?? string.Empty : string.Empty;
        ArgumentsBox.Text = kind is null ? entry?.Arguments ?? string.Empty : string.Empty;
        KeysBox.Text = entry?.Target == PcCommands.Keys ? entry.Arguments : string.Empty;
        TypedBox.Text = entry?.Target == PcCommands.Text ? entry.Arguments : string.Empty;
        var localization = App.GetService<LocalizationService>();
        CommandIcon[] icons = [.. PcCommands.Icons.Select(i => new CommandIcon(i, CommandIcon.GlyphOf(i), localization.GetString($"CommandIcon_{i}")))];
        IconBox.ItemsSource = icons;
        IconBox.SelectedItem = icons.FirstOrDefault(i => i.Id == entry?.Icon);
        ColorBox.ItemsSource = CommandIcon.Tones.Cast<object>().ToArray();
        ColorBox.SelectedIndex = (int)(entry?.Color ?? 0) - 1;
        ConfirmBox.IsChecked = entry?.Confirm ?? false;
        LockedBox.IsChecked = entry?.WhenLocked ?? false;
        _loaded = true;
        ShowKind();
    }

    private string Kind => (KindBox.SelectedItem as ComboBoxItem)?.Tag as string ?? string.Empty;

    // Windows takes no keys from programs while it is locked.
    private bool NeedsDesktop => Kind is PcCommands.Keys or PcCommands.Text;

    private PcCommandEntry? Entry => PcCommands.Create(
        _id,
        NameBox.Text,
        Kind.Length == 0 ? TargetBox.Text : Kind,
        Kind switch { "" => ArgumentsBox.Text, PcCommands.Keys => KeysBox.Text, PcCommands.Text => TypedBox.Text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n'), _ => string.Empty },
        ConfirmBox.IsChecked == true,
        LockedBox.IsChecked == true && !NeedsDesktop,
        (IconBox.SelectedItem as CommandIcon)?.Id ?? string.Empty,
        (uint)(ColorBox.SelectedIndex + 1));

    private static bool IsDown(VirtualKey key) => InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(CoreVirtualKeyStates.Down);

    private void OnLookChanged(object sender, SelectionChangedEventArgs e) => Check();

    private void OnKindChanged(object sender, SelectionChangedEventArgs e) => ShowKind();

    private void ShowKind()
    {
        if (!_loaded)
        {
            return;
        }

        TargetRow.Visibility = ArgumentsBox.Visibility = Shown(Kind.Length == 0);
        KeysBox.Visibility = Shown(Kind == PcCommands.Keys);
        TypedBox.Visibility = Shown(Kind == PcCommands.Text);
        LockedBox.Visibility = Shown(!NeedsDesktop && Kind != PcCommands.Lock);

        // The kind names itself, until the user writes a name.
        if (NameBox.Text == _suggested)
        {
            NameBox.Text = _suggested = Kind is PcCommands.PlayPause or PcCommands.Mute or PcCommands.Lock or PcCommands.Sleep ? (string)((ComboBoxItem)KindBox.SelectedItem).Content : string.Empty;
        }

        Check();

        static Visibility Shown(bool shown) => shown ? Visibility.Visible : Visibility.Collapsed;
    }

    // The keys are pressed, not written. Tab goes on to the next field.
    private void OnKeysKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Tab && !IsDown(VirtualKey.Control) && !IsDown(VirtualKey.Menu))
        {
            return;
        }

        e.Handled = true;

        if (CommandKeys.Write(IsDown(VirtualKey.Control), IsDown(VirtualKey.Shift), IsDown(VirtualKey.Menu), IsDown(VirtualKey.LeftWindows) || IsDown(VirtualKey.RightWindows), (ushort)e.Key) is { } keys)
        {
            KeysBox.Text = keys;
        }
    }

    private void OnTextChanged(object sender, TextChangedEventArgs e) => Check();

    // The boxes report while they are being filled.
    private void Check()
    {
        if (!_loaded)
        {
            return;
        }

        IsPrimaryButtonEnabled = Entry is not null;
        IsSecondaryButtonEnabled = Entry is not null;
    }

    private void OnSaveClick(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        if (Entry is { } entry)
        {
            _commands.Save(entry);
        }
    }

    // The dialog stays open: what does not start can be put right.
    private void OnTryClick(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        args.Cancel = true;
        Notice.Text = App.GetService<LocalizationService>().GetString("CommandDialog_Failed");
        Notice.Visibility = Entry is { } entry && !_commands.Try(entry) ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void OnBrowseClick(object sender, RoutedEventArgs e)
    {
        var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.Desktop };
        picker.FileTypeFilter.Add("*");
        WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(App.GetService<MainWindow>()));

        if (await picker.PickSingleFileAsync() is { } file)
        {
            TargetBox.Text = file.Path;

            if (NameBox.Text.Length == 0)
            {
                NameBox.Text = file.DisplayName;
            }
        }
    }
}
