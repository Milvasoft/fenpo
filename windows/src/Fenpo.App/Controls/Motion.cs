using System.Numerics;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.UI.ViewManagement;

namespace Fenpo.App.Controls;

/// <summary>
/// Fenpo's small movements, set from XAML. With Windows' animation effects off nothing moves.
/// </summary>
public static class Motion
{
    /// <summary>A button that gives way under the pointer.</summary>
    public static readonly DependencyProperty PressProperty = DependencyProperty.RegisterAttached("Press", typeof(bool), typeof(Motion), new PropertyMetadata(false, OnPressChanged));

    /// <summary>A button that also rises a little while the pointer is over it.</summary>
    public static readonly DependencyProperty LiftProperty = DependencyProperty.RegisterAttached("Lift", typeof(bool), typeof(Motion), new PropertyMetadata(false));

    /// <summary>An element that fades in and slides up each time it becomes visible.</summary>
    public static readonly DependencyProperty AppearProperty = DependencyProperty.RegisterAttached("Appear", typeof(bool), typeof(Motion), new PropertyMetadata(false, OnAppearChanged));

    /// <summary>
    /// On a page's column: its parts come in one after another, once, when the page opens.
    /// </summary>
    public static readonly DependencyProperty EntranceProperty = DependencyProperty.RegisterAttached("Entrance", typeof(bool), typeof(Motion), new PropertyMetadata(false, OnEntranceChanged));

    /// <summary>
    /// On a column: its parts slide when one of them grows, comes or goes. Not while the page opens: filling it in would
    /// look like a second entrance.
    /// </summary>
    public static readonly DependencyProperty MakesRoomProperty = DependencyProperty.RegisterAttached("MakesRoom", typeof(bool), typeof(Motion), new PropertyMetadata(false, OnMakesRoomChanged));

    private const float Pressed = 0.97f;
    private const float Raised = 1.02f;

    private static readonly TimeSpan _touch = TimeSpan.FromMilliseconds(140);
    private static readonly TimeSpan _appear = TimeSpan.FromMilliseconds(360);
    private static readonly TimeSpan _step = TimeSpan.FromMilliseconds(45);
    private static readonly TimeSpan _settled = TimeSpan.FromMilliseconds(1200);
    private static readonly TimeSpan _glow = TimeSpan.FromMilliseconds(1800);
    private static readonly UISettings _windows = new();

    /// <summary>Gets a value indicating whether Windows' animation effects are on.</summary>
    public static bool IsOn => _windows.AnimationsEnabled;

    /// <summary>Gets <see cref="PressProperty"/>.</summary>
    /// <param name="element">A button.</param>
    /// <returns>Whether it is on.</returns>
    public static bool GetPress(DependencyObject element) => (bool)element.GetValue(PressProperty);

    /// <summary>Sets <see cref="PressProperty"/>.</summary>
    /// <param name="element">A button.</param>
    /// <param name="value">Whether it is on.</param>
    public static void SetPress(DependencyObject element, bool value) => element.SetValue(PressProperty, value);

    /// <summary>Gets <see cref="LiftProperty"/>.</summary>
    /// <param name="element">A button.</param>
    /// <returns>Whether it is on.</returns>
    public static bool GetLift(DependencyObject element) => (bool)element.GetValue(LiftProperty);

    /// <summary>Sets <see cref="LiftProperty"/>.</summary>
    /// <param name="element">A button.</param>
    /// <param name="value">Whether it is on.</param>
    public static void SetLift(DependencyObject element, bool value) => element.SetValue(LiftProperty, value);

    /// <summary>Gets <see cref="AppearProperty"/>.</summary>
    /// <param name="element">An element whose opacity is not used otherwise.</param>
    /// <returns>Whether it is on.</returns>
    public static bool GetAppear(DependencyObject element) => (bool)element.GetValue(AppearProperty);

    /// <summary>Sets <see cref="AppearProperty"/>.</summary>
    /// <param name="element">An element whose opacity is not used otherwise.</param>
    /// <param name="value">Whether it is on.</param>
    public static void SetAppear(DependencyObject element, bool value) => element.SetValue(AppearProperty, value);

    /// <summary>Gets whether the parts come in one after another.</summary>
    /// <param name="element">Column.</param>
    /// <returns>The value.</returns>
    public static bool GetEntrance(DependencyObject element) => (bool)element.GetValue(EntranceProperty);

    /// <summary>Sets whether the parts come in one after another.</summary>
    /// <param name="element">Column.</param>
    /// <param name="value">Value.</param>
    public static void SetEntrance(DependencyObject element, bool value) => element.SetValue(EntranceProperty, value);

    /// <summary>Gets whether the parts slide to their new places.</summary>
    /// <param name="element">Column.</param>
    /// <returns>The value.</returns>
    public static bool GetMakesRoom(DependencyObject element) => (bool)element.GetValue(MakesRoomProperty);

    /// <summary>Sets whether the parts slide to their new places.</summary>
    /// <param name="element">Column.</param>
    /// <param name="value">Value.</param>
    public static void SetMakesRoom(DependencyObject element, bool value) => element.SetValue(MakesRoomProperty, value);

    /// <summary>
    /// Lights a row up in Fenpo's colour and lets it fade, so the eye finds what a search opened.
    /// </summary>
    /// <param name="row">The row.</param>
    public static void Glow(Grid row)
    {
        var before = row.Background;
        var light = new SolidColorBrush((Windows.UI.Color)Application.Current.Resources["FenpoBloom"]) { Opacity = 0.24 };
        var fade = new DoubleAnimation { To = 0, Duration = _glow, EnableDependentAnimation = true, EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn } };
        Storyboard.SetTarget(fade, light);
        Storyboard.SetTargetProperty(fade, nameof(Brush.Opacity));
        var story = new Storyboard { Children = { fade } };
        story.Completed += (_, _) =>
        {
            if (ReferenceEquals(row.Background, light))
            {
                row.Background = before;
            }
        };
        row.Background = light;
        story.Begin();
    }

    private static void OnPressChanged(DependencyObject sender, DependencyPropertyChangedEventArgs e)
    {
        // Set once, by a style or in XAML; a button does not lose it again.
        if (sender is not ButtonBase button || e.NewValue is not true || e.OldValue is true)
        {
            return;
        }

        // The button handles the press itself, so these have to see handled events too.
        button.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler((_, _) => ScaleTo(button, Pressed)), true);
        button.AddHandler(UIElement.PointerReleasedEvent, new PointerEventHandler((_, _) => ScaleTo(button, Rest(button))), true);
        button.PointerEntered += (_, _) => ScaleTo(button, Rest(button));
        button.PointerExited += (_, _) => ScaleTo(button, 1);
        button.PointerCanceled += (_, _) => ScaleTo(button, 1);
        button.PointerCaptureLost += (_, _) => ScaleTo(button, button.IsPointerOver ? Rest(button) : 1);
        button.IsEnabledChanged += (_, _) => ScaleTo(button, 1);
    }

    private static float Rest(ButtonBase button) => GetLift(button) ? Raised : 1;

    private static void ScaleTo(ButtonBase button, float scale)
    {
        if (!IsOn)
        {
            button.Scale = Vector3.One;
            return;
        }

        button.ScaleTransition ??= new Vector3Transition { Duration = _touch };
        button.CenterPoint = new Vector3((float)button.ActualWidth / 2, (float)button.ActualHeight / 2, 0);
        button.Scale = new Vector3(scale, scale, 1);
    }

    private static void OnEntranceChanged(DependencyObject sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is not Panel panel || e.NewValue is not true)
        {
            return;
        }

        panel.Loaded += OnLoaded;

        static void OnLoaded(object sender, RoutedEventArgs e)
        {
            var panel = (Panel)sender;
            panel.Loaded -= OnLoaded;

            if (!IsOn)
            {
                return;
            }

            var order = 0;

            foreach (var part in panel.Children.Where(c => c.Visibility == Visibility.Visible))
            {
                ElementCompositionPreview.SetIsTranslationEnabled(part, true);
                var visual = ElementCompositionPreview.GetElementVisual(part);
                var (fade, rise) = Rising(visual.Compositor);

                // Parts further down come in together: nobody waits for the end of a long page.
                foreach (var animation in new KeyFrameAnimation[] { fade, rise })
                {
                    animation.DelayTime = _step * Math.Min(order, 7);
                    animation.DelayBehavior = AnimationDelayBehavior.SetInitialValueBeforeDelay;
                }

                visual.StartAnimation(fade.Target, fade);
                visual.StartAnimation(rise.Target, rise);
                order++;
            }
        }
    }

    private static void OnMakesRoomChanged(DependencyObject sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is not Panel panel || e.NewValue is not true)
        {
            return;
        }

        panel.Loaded += OnLoaded;

        static async void OnLoaded(object sender, RoutedEventArgs e)
        {
            var panel = (Panel)sender;
            panel.Loaded -= OnLoaded;
            await Task.Delay(_settled);
            panel.ChildrenTransitions = [new RepositionThemeTransition { IsStaggeringEnabled = false }];
        }
    }

    private static (ScalarKeyFrameAnimation Fade, Vector3KeyFrameAnimation Rise) Rising(Compositor compositor)
    {
        var ease = compositor.CreateCubicBezierEasingFunction(new Vector2(0.1f, 0.9f), new Vector2(0.2f, 1));

        var fade = compositor.CreateScalarKeyFrameAnimation();
        fade.Target = nameof(Visual.Opacity);
        fade.Duration = _appear;
        fade.InsertKeyFrame(0, 0);
        fade.InsertKeyFrame(1, 1, ease);

        var rise = compositor.CreateVector3KeyFrameAnimation();
        rise.Target = "Translation";
        rise.Duration = _appear;
        rise.InsertKeyFrame(0, new Vector3(0, 16, 0));
        rise.InsertKeyFrame(1, Vector3.Zero, ease);

        return (fade, rise);
    }

    private static void OnAppearChanged(DependencyObject sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is not UIElement element)
        {
            return;
        }

        if (e.NewValue is not true || !IsOn)
        {
            ElementCompositionPreview.SetImplicitShowAnimation(element, null);
            return;
        }

        ElementCompositionPreview.SetIsTranslationEnabled(element, true);
        var compositor = ElementCompositionPreview.GetElementVisual(element).Compositor;
        var (fade, rise) = Rising(compositor);
        var both = compositor.CreateAnimationGroup();
        both.Add(fade);
        both.Add(rise);
        ElementCompositionPreview.SetImplicitShowAnimation(element, both);
    }
}
