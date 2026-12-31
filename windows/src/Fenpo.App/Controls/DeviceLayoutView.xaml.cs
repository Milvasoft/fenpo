using Fenpo.App.Services;
using Fenpo.App.ViewModels;
using Fenpo.Core.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Shapes;
using Point = Windows.Foundation.Point;
using VirtualKey = Windows.System.VirtualKey;

namespace Fenpo.App.Controls;

/// <summary>
/// This PC's screens as Windows has them, with the user's phones, tablets and other PCs around them. A device is
/// dragged, or moved with the arrow keys, to where it stands; the edges the mouse can leave over are marked.
/// </summary>
public sealed partial class DeviceLayoutView : UserControl
{
    private const double _margin = 14;
    private const double _wayWidth = 5;

    // A click is not a drag.
    private const double _hold = 4;

    private readonly Dictionary<string, DeviceBox> _boxes = [];
    private readonly List<FrameworkElement> _screens = [];
    private readonly List<FrameworkElement> _ways = [];
    private readonly LocalizationService _localization = App.GetService<LocalizationService>();
    private readonly Rectangle _target;
    private double _scale;
    private Point _origin;
    private Drag? _drag;

    /// <summary>
    /// Initializes a new instance of the <see cref="DeviceLayoutView"/> class.
    /// </summary>
    public DeviceLayoutView()
    {
        ViewModel = App.GetService<DeviceLayoutViewModel>();
        InitializeComponent();
        _target = new Rectangle { Style = StyleOf("LayoutTargetStyle"), Visibility = Visibility.Collapsed };
        Board.Children.Add(_target);
        ViewModel.Changed += (_, _) => Draw();
    }

    /// <summary>
    /// Gets the view model. The page that shows this disposes of it.
    /// </summary>
    public DeviceLayoutViewModel ViewModel { get; }

    private static ScreenSide SideOf(VirtualKey key) => key switch
    {
        VirtualKey.Left => ScreenSide.Left,
        VirtualKey.Right => ScreenSide.Right,
        VirtualKey.Up => ScreenSide.Top,
        VirtualKey.Down => ScreenSide.Bottom,
        _ => ScreenSide.None,
    };

    private static void Lay(FrameworkElement element, double left, double top)
    {
        Canvas.SetLeft(element, left);
        Canvas.SetTop(element, top);
    }

    private Style StyleOf(string key) => (Style)Resources[key];

    private void OnBoardSizeChanged(object sender, SizeChangedEventArgs e) => Draw();

    private void OnGoClick(object sender, RoutedEventArgs e) => ViewModel.GoCommand.Execute(((FrameworkElement)sender).Tag);

    private void Draw()
    {
        if (_drag is { } drag)
        {
            // Under the user's hand nothing changes its place, unless the device is gone.
            if (ViewModel.Now.Layout.Find(drag.Box.DeviceId) is not null && ViewModel.Now.Layout.Screens.SequenceEqual(drag.Start.Screens))
            {
                return;
            }

            EndDrag();
        }

        var layout = ViewModel.Now.Layout;

        if (Board.ActualWidth <= 0 || layout.Screens.Count == 0)
        {
            return;
        }

        Fit(layout);
        _screens.ForEach(s => Board.Children.Remove(s));
        _screens.Clear();

        for (var i = 0; i < layout.Screens.Count; i++)
        {
            var number = new TextBlock { Text = $"{i + 1}", Style = StyleOf("LayoutScreenTextStyle") };
            AutomationProperties.SetAccessibilityView(number, AccessibilityView.Raw);
            var screen = new Border { Style = StyleOf("LayoutScreenStyle"), Child = number };
            Frame(screen, layout.Screens[i]);
            _screens.Add(screen);
            Board.Children.Insert(i, screen);
        }

        foreach (var gone in _boxes.Values.Where(b => layout.Find(b.DeviceId) is null).ToList())
        {
            Board.Children.Remove(gone);
            _boxes.Remove(gone.DeviceId);
        }

        Arrange(ViewModel.Now, null);
    }

    // The screens and room for a device at each side, so that the picture keeps its scale when one is moved around.
    private void Fit(DeviceLayout layout)
    {
        var sizes = ViewModel.Rows.Select(r => DeviceLayout.SizeOf(r.Kind, layout.Screens)).DefaultIfEmpty(DeviceLayout.SizeOf(PlacedKind.Phone, layout.Screens)).ToList();
        var (roomX, roomY) = (sizes.Max(s => s.Width), sizes.Max(s => s.Height));
        var areas = layout.Devices.Select(d => d.Area).Concat(layout.Screens.Select(s => new ScreenArea(s.Left - roomX, s.Top - roomY, s.Right + roomX, s.Bottom + roomY))).ToList();
        var (left, top, right, bottom) = (areas.Min(a => a.Left), areas.Min(a => a.Top), areas.Max(a => a.Right), areas.Max(a => a.Bottom));
        _scale = Math.Max(0.001, Math.Min((Board.ActualWidth - (2 * _margin)) / (right - left), (Board.ActualHeight - (2 * _margin)) / (bottom - top)));
        _origin = new Point(left - (((Board.ActualWidth / _scale) - (right - left)) / 2), top - (((Board.ActualHeight / _scale) - (bottom - top)) / 2));
    }

    private void Arrange(LayoutNow now, DeviceBox? held)
    {
        var ways = now.ToPhones.Concat(now.ToPcs).ToList();

        foreach (var device in now.Layout.Devices)
        {
            if (!_boxes.TryGetValue(device.DeviceId, out var box))
            {
                _boxes.Add(device.DeviceId, box = NewBox(device.DeviceId));
                Board.Children.Add(box);
            }

            var row = ViewModel.Rows.FirstOrDefault(r => r.DeviceId == device.DeviceId);
            var name = row?.Name ?? string.Empty;
            box.KindName = row?.KindName ?? string.Empty;
            box.Show(name, row?.Glyph ?? string.Empty, ways.Any(w => w.To == device.DeviceId), Math.Max(1, (device.Area.Width * _scale) - 2), Math.Max(1, (device.Area.Height * _scale) - 2));
            AutomationProperties.SetName(box, $"{name}. {row?.State}");
            ToolTipService.SetToolTip(box, held is null ? $"{name}\n{row?.State}" : null);

            if (box != held)
            {
                Lay(box, X(device.Area.Left) + 1, Y(device.Area.Top) + 1);
            }
        }

        _ways.ForEach(w => Board.Children.Remove(w));
        _ways.Clear();

        foreach (var way in ways)
        {
            var upright = way.Side is ScreenSide.Left or ScreenSide.Right;
            var length = Math.Max(_wayWidth, ((way.End - way.Start) * _scale) - 6);
            var line = new Border { Style = StyleOf("LayoutWayStyle"), Width = upright ? _wayWidth : length, Height = upright ? length : _wayWidth };
            var middle = (way.Start + way.End) / 2.0;
            var edge = way.Side switch
            {
                ScreenSide.Left => way.From.Left,
                ScreenSide.Right => way.From.Right,
                ScreenSide.Top => way.From.Top,
                _ => way.From.Bottom,
            };
            Lay(line, upright ? X(edge) - (_wayWidth / 2) : X(middle) - (length / 2), upright ? Y(middle) - (length / 2) : Y(edge) - (_wayWidth / 2));
            Canvas.SetZIndex(line, 2);
            _ways.Add(line);
            Board.Children.Add(line);
        }
    }

    private double X(double x) => (x - _origin.X) * _scale;

    private double Y(double y) => (y - _origin.Y) * _scale;

    private void Frame(FrameworkElement element, ScreenArea area)
    {
        element.Width = Math.Max(1, (area.Width * _scale) - 2);
        element.Height = Math.Max(1, (area.Height * _scale) - 2);
        Lay(element, X(area.Left) + 1, Y(area.Top) + 1);
    }

    private DeviceBox NewBox(string deviceId)
    {
        var box = new DeviceBox(deviceId, StyleOf("LayoutDeviceStyle"), StyleOf("LayoutDeviceTextStyle"));
        AutomationProperties.SetHelpText(box, _localization.GetString("Layout_Keys"));
        box.PointerPressed += OnPressed;
        box.PointerMoved += OnMoved;
        box.PointerReleased += OnReleased;
        box.PointerCanceled += OnLost;
        box.PointerCaptureLost += OnLost;
        box.KeyDown += OnKeyDown;
        return box;
    }

    private void OnPressed(object sender, PointerRoutedEventArgs e)
    {
        var box = (DeviceBox)sender;
        var at = e.GetCurrentPoint(Board);

        if (_drag is not null || !at.Properties.IsLeftButtonPressed || !box.CapturePointer(e.Pointer))
        {
            return;
        }

        e.Handled = true;
        box.Focus(FocusState.Pointer);
        Take(box, at.Position);
    }

    private void OnMoved(object sender, PointerRoutedEventArgs e)
    {
        if (_drag is { } drag && ReferenceEquals(drag.Box, sender))
        {
            e.Handled = true;
            Pull(drag, e.GetCurrentPoint(Board).Position);
        }
    }

    private void OnReleased(object sender, PointerRoutedEventArgs e)
    {
        if (_drag is { } drag && ReferenceEquals(drag.Box, sender))
        {
            e.Handled = true;
            LetGo(drag);
        }
    }

    // Also comes after a release, when there is no drag any more.
    private void OnLost(object sender, PointerRoutedEventArgs e)
    {
        if (_drag is { } drag && ReferenceEquals(drag.Box, sender))
        {
            EndDrag();
            Draw();
        }
    }

    private void Take(DeviceBox box, Point at)
    {
        var layout = ViewModel.Now.Layout;
        _drag = new Drag(box, layout, at, new Point(Canvas.GetLeft(box), Canvas.GetTop(box))) { Preview = layout };
    }

    private void Pull(Drag drag, Point at)
    {
        if (!drag.Moving && Math.Abs(at.X - drag.From.X) < _hold && Math.Abs(at.Y - drag.From.Y) < _hold)
        {
            return;
        }

        drag.Moving = true;
        var left = Math.Clamp(drag.Corner.X + at.X - drag.From.X, 0, Math.Max(0, Board.ActualWidth - drag.Box.Width));
        var top = Math.Clamp(drag.Corner.Y + at.Y - drag.From.Y, 0, Math.Max(0, Board.ActualHeight - drag.Box.Height));
        Lay(drag.Box, left, top);
        Canvas.SetZIndex(drag.Box, 3);
        drag.Box.Opacity = 0.85;

        if (drag.Start.Find(drag.Box.DeviceId) is not { } device)
        {
            return;
        }

        // Always from the layout before the drag, so that what gave way comes back.
        drag.Preview = drag.Start.Put(device.DeviceId, device.Kind, (int)((left / _scale) + _origin.X), (int)((top / _scale) + _origin.Y));

        if (drag.Preview.Find(device.DeviceId) is { } there)
        {
            Frame(_target, there.Area);
            _target.Visibility = Visibility.Visible;
        }

        Arrange(ViewModel.Look(drag.Preview), drag.Box);
    }

    private void LetGo(Drag drag)
    {
        EndDrag();

        if (drag.Moving)
        {
            Keep(drag.Preview, drag.Box);
        }
    }

    private void EndDrag()
    {
        if (_drag is { } drag)
        {
            _drag = null;
            _target.Visibility = Visibility.Collapsed;
            drag.Box.Opacity = 1;
            Canvas.SetZIndex(drag.Box, 0);
            drag.Box.ReleasePointerCaptures();
        }
    }

    private void OnKeyDown(object sender, KeyRoutedEventArgs e)
    {
        var box = (DeviceBox)sender;

        if (_drag is not null)
        {
            if (e.Key == VirtualKey.Escape)
            {
                e.Handled = true;
                EndDrag();
                Draw();
            }

            return;
        }

        if (SideOf(e.Key) is var side && side != ScreenSide.None)
        {
            e.Handled = true;
            Keep(ViewModel.Now.Layout.Step(box.DeviceId, side), box);
        }
        else if (e.Key == VirtualKey.Delete)
        {
            e.Handled = true;
            FocusManager.TryMoveFocus(FocusNavigationDirection.Next, new FindNextElementOptions { SearchRoot = XamlRoot.Content });
            ViewModel.Remove(box.DeviceId);
        }
    }

    private void Keep(DeviceLayout layout, DeviceBox box)
    {
        if (layout.Places.SequenceEqual(ViewModel.Now.Layout.Places))
        {
            Draw();
            return;
        }

        ViewModel.Save(layout);
        Draw();
        FrameworkElementAutomationPeer.FromElement(box)?.RaiseNotificationEvent(AutomationNotificationKind.ActionCompleted, AutomationNotificationProcessing.MostRecent, ViewModel.PlaceOf(layout, box.DeviceId), "FenpoDeviceLayout");
    }

    private sealed class Drag(DeviceBox box, DeviceLayout start, Point from, Point corner)
    {
        public DeviceBox Box { get; } = box;

        public DeviceLayout Start { get; } = start;

        public Point From { get; } = from;

        public Point Corner { get; } = corner;

        public bool Moving { get; set; }

        public required DeviceLayout Preview { get; set; }
    }
}
