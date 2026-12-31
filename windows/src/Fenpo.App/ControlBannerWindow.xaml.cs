using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Windows.Graphics;
using WinRT.Interop;

namespace Fenpo.App;

/// <summary>
/// The banner at the top center while the PC's keyboard and mouse go to the phone, or somebody looks at this screen.
/// Shown without taking the focus, and clicks go through it.
/// </summary>
public sealed partial class ControlBannerWindow : Window
{
    private const int _width = 560;
    private const int _height = 44;
    private const int _top = 10;
    private const int _smallWidth = 40;
    private const int _smallHeight = 26;
    private const int _smallTop = 4;
    private static readonly TimeSpan _readingTime = TimeSpan.FromSeconds(6);

    private readonly DispatcherTimer _shrink = new() { Interval = _readingTime };
    private string? _shown;

    /// <summary>
    /// Initializes a new instance of the <see cref="ControlBannerWindow"/> class.
    /// </summary>
    public ControlBannerWindow()
    {
        InitializeComponent();
        var presenter = OverlappedPresenter.CreateForContextMenu();
        presenter.IsAlwaysOnTop = true;
        presenter.SetBorderAndTitleBar(false, false);
        AppWindow.SetPresenter(presenter);
        var hwnd = WindowNative.GetWindowHandle(this);
        NativeMethods.HideFromSwitchers(hwnd);
        NativeMethods.LetClicksThrough(hwnd);
        _shrink.Tick += (sender, e) => Shrink();
    }

    /// <summary>
    /// Shows the banner with a text.
    /// </summary>
    /// <param name="text">What to say.</param>
    /// <param name="watched">
    /// Whether it says that somebody looks at this screen. It then shrinks to a small sign that stays for as long as they
    /// look, and is left out of the picture they get.
    /// </param>
    public void ShowText(string text, bool watched)
    {
        if (text == _shown)
        {
            return;
        }

        _shown = text;
        _shrink.Stop();
        Text.Text = text;
        Text.Visibility = Visibility.Visible;
        Icon.Glyph = watched ? "\uE7B3" : "\uE765";
        Icon.FontSize = 18;
        Pill.Padding = new Thickness(18, 0, 18, 0);
        Pill.CornerRadius = new CornerRadius(_height / 2d);
        NativeMethods.HideFromCapture(WindowNative.GetWindowHandle(this), watched);
        Place(_width, _height, _top);

        if (watched)
        {
            _shrink.Start();
        }
    }

    /// <summary>
    /// Hides the banner.
    /// </summary>
    public void Hide()
    {
        _shown = null;
        _shrink.Stop();
        AppWindow.Hide();
    }

    private void Shrink()
    {
        _shrink.Stop();
        Text.Visibility = Visibility.Collapsed;
        Icon.FontSize = 14;
        Pill.Padding = new Thickness(0);
        Pill.CornerRadius = new CornerRadius(_smallHeight / 2d);
        Place(_smallWidth, _smallHeight, _smallTop);
    }

    private void Place(int width, int height, int top)
    {
        var hwnd = WindowNative.GetWindowHandle(this);
        var scale = NativeMethods.GetDpiForWindow(hwnd) / 96d;
        var size = new SizeInt32((int)(width * scale), (int)(height * scale));
        var area = DisplayArea.Primary.WorkArea;
        AppWindow.MoveAndResize(new RectInt32(area.X + ((area.Width - size.Width) / 2), area.Y + (int)(top * scale), size.Width, size.Height));
        AppWindow.Show(activateWindow: false);
        NativeMethods.RemoveFrame(hwnd);
    }
}
