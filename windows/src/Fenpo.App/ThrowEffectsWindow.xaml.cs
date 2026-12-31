using Fenpo.Core.Motion;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Graphics;
using WinRT.Interop;

namespace Fenpo.App;

/// <summary>
/// The shapes around a thrown photo, over the whole screen for the second or two it flies. Clicks go through it and it
/// never takes the focus.
/// </summary>
public sealed partial class ThrowEffectsWindow : Window
{
    private const double _side = 100;

    private readonly Dictionary<ThrowShape, List<FrameworkElement>> _made = [];
    private readonly double _scale;

    /// <summary>
    /// Initializes a new instance of the <see cref="ThrowEffectsWindow"/> class and shows it, empty.
    /// </summary>
    /// <param name="area">The part of the screen the photo flies over, in pixels.</param>
    public ThrowEffectsWindow(RectInt32 area)
    {
        InitializeComponent();
        var presenter = OverlappedPresenter.CreateForContextMenu();
        presenter.IsAlwaysOnTop = true;
        presenter.SetBorderAndTitleBar(false, false);
        AppWindow.SetPresenter(presenter);
        var hwnd = WindowNative.GetWindowHandle(this);
        NativeMethods.HideFromSwitchers(hwnd);
        NativeMethods.LetClicksThrough(hwnd);
        AppWindow.MoveAndResize(area);
        _scale = NativeMethods.GetDpiForWindow(hwnd) / 96d;
        AppWindow.Show(activateWindow: false);
        NativeMethods.RemoveFrame(hwnd);
    }

    /// <summary>
    /// Shows these shapes and no others.
    /// </summary>
    /// <param name="sprites">Shapes, in the area's pixels.</param>
    public void Draw(IReadOnlyList<ThrowSprite> sprites)
    {
        foreach (var (shape, elements) in _made)
        {
            for (var i = sprites.Count(s => s.Shape == shape); i < elements.Count; i++)
            {
                elements[i].Opacity = 0;
            }
        }

        foreach (var group in sprites.GroupBy(s => s.Shape))
        {
            var elements = _made.TryGetValue(group.Key, out var made) ? made : _made[group.Key] = [];
            var index = 0;

            foreach (var sprite in group)
            {
                if (index == elements.Count)
                {
                    elements.Add(Make(sprite.Shape));
                }

                Place(elements[index++], sprite);
            }
        }
    }

    private FrameworkElement Make(ThrowShape shape)
    {
        var element = (FrameworkElement)((DataTemplate)Stage.Resources[shape.ToString()]).LoadContent();
        element.RenderTransform = new CompositeTransform { CenterX = _side / 2, CenterY = _side / 2 };
        Stage.Children.Add(element);
        return element;
    }

    private void Place(FrameworkElement element, ThrowSprite sprite)
    {
        if (element is Shape shape)
        {
            var ink = (Brush)Stage.Resources[sprite.Ink.ToString()];

            if (sprite.Shape == ThrowShape.Ring)
            {
                shape.Stroke = ink;
            }
            else
            {
                shape.Fill = ink;
            }
        }

        var transform = (CompositeTransform)element.RenderTransform;
        transform.TranslateX = (sprite.X / _scale) - (_side / 2);
        transform.TranslateY = (sprite.Y / _scale) - (_side / 2);
        transform.Rotation = sprite.Turn;
        transform.ScaleX = transform.ScaleY = Math.Max(0.001, sprite.Size / _scale / _side);
        element.Opacity = sprite.Opacity;
    }
}
