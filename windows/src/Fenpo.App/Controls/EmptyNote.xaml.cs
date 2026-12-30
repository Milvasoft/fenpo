using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Fenpo.App.Controls;

/// <summary>
/// What a page shows while it has nothing to show: what will appear here and how to make it appear.
/// </summary>
public sealed partial class EmptyNote : UserControl
{
    /// <summary>Identifies <see cref="Glyph"/>.</summary>
    public static readonly DependencyProperty GlyphProperty = DependencyProperty.Register(nameof(Glyph), typeof(string), typeof(EmptyNote), new PropertyMetadata(string.Empty));

    /// <summary>Identifies <see cref="Title"/>.</summary>
    public static readonly DependencyProperty TitleProperty = DependencyProperty.Register(nameof(Title), typeof(string), typeof(EmptyNote), new PropertyMetadata(string.Empty));

    /// <summary>Identifies <see cref="Text"/>.</summary>
    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(nameof(Text), typeof(string), typeof(EmptyNote), new PropertyMetadata(string.Empty));

    /// <summary>
    /// Initializes a new instance of the <see cref="EmptyNote"/> class.
    /// </summary>
    public EmptyNote()
    {
        InitializeComponent();
    }

    /// <summary>
    /// Gets or sets the icon.
    /// </summary>
    public string Glyph
    {
        get => (string)GetValue(GlyphProperty);
        set => SetValue(GlyphProperty, value);
    }

    /// <summary>
    /// Gets or sets what is missing.
    /// </summary>
    public string Title
    {
        get => (string)GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    /// <summary>
    /// Gets or sets what appears here and how.
    /// </summary>
    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }
}
