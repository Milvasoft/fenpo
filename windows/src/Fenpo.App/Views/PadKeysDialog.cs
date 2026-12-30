using Fenpo.App.Services;
using Fenpo.Core.Input;
using Fenpo.Core.Settings;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Fenpo.App.Views;

/// <summary>
/// What each part of the phone's controller presses when it is a keyboard and mouse.
/// </summary>
public sealed partial class PadKeysDialog : ContentDialog
{
    // Keys with a name of their own; letters, digits and F1 to F12 are called what they are.
    private static readonly (int Key, string Name)[] _named =
    [
        (0, "None"), (PadKeys.MouseLeft, "MouseLeft"), (PadKeys.MouseRight, "MouseRight"), (PadKeys.MouseMiddle, "MouseMiddle"),
        (0x20, "Space"), (0x0D, "Enter"), (0x1B, "Escape"), (0x09, "Tab"), (0x08, "Backspace"), (0xA0, "Shift"), (0xA2, "Control"), (0xA4, "Alt"),
        (0x26, "Up"), (0x28, "Down"), (0x25, "Left"), (0x27, "Right"),
    ];

    private readonly ISettingsStore _settings;
    private readonly Dictionary<PadPart, ComboBox> _boxes = [];

    /// <summary>
    /// Initializes a new instance of the <see cref="PadKeysDialog"/> class.
    /// </summary>
    /// <param name="settings">Settings.</param>
    public PadKeysDialog(ISettingsStore settings)
    {
        _settings = settings;
        Title = Text("PadKeys_Title");
        PrimaryButtonText = Text("PadKeys_Save");
        SecondaryButtonText = Text("PadKeys_Reset");
        CloseButtonText = Text("Forget_Cancel");
        DefaultButton = ContentDialogButton.Primary;
        var keys = Keys();
        var table = new Grid { ColumnSpacing = 24, RowSpacing = 8 };
        table.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        table.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        foreach (var part in Enum.GetValues<PadPart>())
        {
            var name = Text($"PadKeys_{part}");
            var label = new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
            var box = new ComboBox { MinWidth = 170, ItemsSource = keys, DisplayMemberPath = nameof(KeyName.Name) };
            AutomationProperties.SetName(box, name);
            _boxes[part] = box;
            table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Grid.SetRow(label, table.RowDefinitions.Count - 1);
            Grid.SetRow(box, table.RowDefinitions.Count - 1);
            Grid.SetColumn(box, 1);
            table.Children.Add(label);
            table.Children.Add(box);
        }

        // The scroll bar would lie on the boxes.
        Content = new ScrollViewer { Content = new Border { Child = table, Padding = new Thickness(0, 0, 18, 0) } };
        Show(settings.Current.PadKeys);
        PrimaryButtonClick += (sender, e) => Save();
        SecondaryButtonClick += (sender, e) =>
        {
            e.Cancel = true;
            Show([]);
        };
    }

    private static string Text(string key) => App.GetService<LocalizationService>().GetString(key);

    private static List<KeyName> Keys()
    {
        return
        [
            .. _named.Select(k => new KeyName(k.Key, Text($"PadKeys_Key_{k.Name}"))),
            .. Enumerable.Range('A', 26).Concat(Enumerable.Range('0', 10)).Select(k => new KeyName(k, ((char)k).ToString())),
            .. Enumerable.Range(1, 12).Select(n => new KeyName(0x6F + n, $"F{n}")),
        ];
    }

    private void Show(IReadOnlyList<PadKeyChoice> choices)
    {
        foreach (var (part, box) in _boxes)
        {
            var key = (choices.FirstOrDefault(c => c.Part == part) ?? PadKeys.Own.First(c => c.Part == part)).Key;
            box.SelectedItem = ((List<KeyName>)box.ItemsSource).FirstOrDefault(k => k.Key == key);
        }
    }

    // Only what differs from Fenpo's own choice is kept, so that a better one reaches everyone who changed nothing.
    private void Save()
    {
        var own = PadKeys.Own.ToDictionary(c => c.Part, c => c.Key);
        List<PadKeyChoice> choices = [.. _boxes.Where(b => b.Value.SelectedItem is KeyName).Select(b => new PadKeyChoice(b.Key, ((KeyName)b.Value.SelectedItem).Key)).Where(c => own[c.Part] != c.Key)];
        _settings.Update(s => s with { PadKeys = choices });
    }

    private sealed record KeyName(int Key, string Name);
}
