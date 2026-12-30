using Fenpo.App.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Fenpo.App.Controls;

/// <summary>
/// A list whose items the user turns on and off and moves up and down.
/// </summary>
public sealed partial class ArrangeList : UserControl
{
    /// <summary>Identifies <see cref="Rows"/>.</summary>
    public static readonly DependencyProperty RowsProperty = DependencyProperty.Register(nameof(Rows), typeof(object), typeof(ArrangeList), new PropertyMetadata(null));

    /// <summary>
    /// Initializes a new instance of the <see cref="ArrangeList"/> class.
    /// </summary>
    public ArrangeList() => InitializeComponent();

    /// <summary>
    /// Gets or sets the rows (<see cref="ArrangedRow"/>).
    /// </summary>
    public object Rows
    {
        get => GetValue(RowsProperty);
        set => SetValue(RowsProperty, value);
    }

    private void OnUpClick(object sender, RoutedEventArgs e) => Move((Button)sender, up: true);

    private void OnDownClick(object sender, RoutedEventArgs e) => Move((Button)sender, up: false);

    // The row is made anew at its new place; the focus follows it, so the keyboard can move it on.
    private void Move(Button button, bool up)
    {
        var row = (ArrangedRow)button.Tag;
        row.Move(up);
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (Content is ItemsControl list && list.ContainerFromItem(row) is { } place && Buttons(place).ToList() is [var upper, var lower])
            {
                var again = up ? upper : lower;
                (again.IsEnabled ? again : up ? lower : upper).Focus(FocusState.Programmatic);
            }
        });

        static IEnumerable<Button> Buttons(DependencyObject root)
        {
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            {
                var child = VisualTreeHelper.GetChild(root, i);

                foreach (var found in child is Button hit ? [hit] : Buttons(child))
                {
                    yield return found;
                }
            }
        }
    }
}
