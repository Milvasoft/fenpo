using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Fenpo.App.Controls;

/// <summary>Colour of an <see cref="IconTile"/>.</summary>
public enum IconTone
{
    /// <summary>Çiçek: Fenpo's own colour.</summary>
    Bloom,

    /// <summary>Yaprak.</summary>
    Leaf,

    /// <summary>Alacakaranlık.</summary>
    Dusk,

    /// <summary>Mürekkep.</summary>
    Ink,

    /// <summary>Blue.</summary>
    Sky,

    /// <summary>Yellow-orange.</summary>
    Amber,

    /// <summary>Deep orange.</summary>
    Orange,

    /// <summary>Purple.</summary>
    Plum,

    /// <summary>Grey.</summary>
    Slate,
}

/// <summary>
/// A white icon on a small rounded square in one of Fenpo's colours, in front of settings and actions.
/// </summary>
public sealed partial class IconTile : UserControl
{
    /// <summary>Identifies <see cref="Glyph"/>.</summary>
    public static readonly DependencyProperty GlyphProperty = DependencyProperty.Register(nameof(Glyph), typeof(string), typeof(IconTile), new PropertyMetadata(string.Empty, (sender, _) => ((IconTile)sender).Apply()));

    /// <summary>Identifies <see cref="Tone"/>.</summary>
    public static readonly DependencyProperty ToneProperty = DependencyProperty.Register(nameof(Tone), typeof(IconTone), typeof(IconTile), new PropertyMetadata(IconTone.Bloom, (sender, _) => ((IconTile)sender).Apply()));

    /// <summary>Identifies <see cref="Size"/>.</summary>
    public static readonly DependencyProperty SizeProperty = DependencyProperty.Register(nameof(Size), typeof(double), typeof(IconTile), new PropertyMetadata(28d, (sender, _) => ((IconTile)sender).Apply()));

    private readonly FontIcon _icon = new() { Foreground = new SolidColorBrush(Microsoft.UI.Colors.White) };
    private readonly Border _tile;

    /// <summary>
    /// Initializes a new instance of the <see cref="IconTile"/> class.
    /// </summary>
    public IconTile()
    {
        _tile = new Border { Child = _icon };
        Content = _tile;
        IsTabStop = false;
        VerticalAlignment = VerticalAlignment.Center;
        AutomationProperties.SetAccessibilityView(this, AccessibilityView.Raw);
        IsEnabledChanged += (_, _) => Dim();
        Loaded += (_, _) => Dim();
        Apply();
    }

    /// <summary>Gets or sets the icon.</summary>
    public string Glyph
    {
        get => (string)GetValue(GlyphProperty);
        set => SetValue(GlyphProperty, value);
    }

    /// <summary>Gets or sets the colour.</summary>
    public IconTone Tone
    {
        get => (IconTone)GetValue(ToneProperty);
        set => SetValue(ToneProperty, value);
    }

    /// <summary>Gets or sets the length of a side.</summary>
    public double Size
    {
        get => (double)GetValue(SizeProperty);
        set => SetValue(SizeProperty, value);
    }

    // A tile on a button that is off fades with it.
    private void Dim() => _tile.Opacity = IsEnabled ? 1 : 0.4;

    private void Apply()
    {
        _icon.Glyph = Glyph;
        _icon.FontSize = Math.Round(Size * 0.54);
        _tile.Width = Size;
        _tile.Height = Size;
        _tile.CornerRadius = new CornerRadius(Math.Round(Size * 0.3));
        _tile.Background = (Brush)Application.Current.Resources[$"FenpoTone{Tone}Brush"];
    }
}
