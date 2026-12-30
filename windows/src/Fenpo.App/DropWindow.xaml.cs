using Fenpo.App.Services;
using Fenpo.Core.Settings;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using Windows.ApplicationModel.DataTransfer;
using Windows.Foundation;
using Windows.Graphics;
using Windows.Storage;
using WinRT.Interop;

namespace Fenpo.App;

/// <summary>
/// The box on the desktop that sends what is dropped on it to the phone. Turned on from the Files page, off there or on
/// the box itself; it stays where the user put it and never takes the focus.
/// </summary>
public sealed partial class DropWindow : Window
{
    private const int _width = 150;
    private const int _height = 100;
    private const int _margin = 24;

    private readonly ISettingsStore _settings;
    private readonly FileTransferService _transfers;
    private readonly LocalizationService _localization;
    private readonly DispatcherQueueTimer _idle;
    private Point? _grip;
    private bool _shown;

    /// <summary>
    /// Initializes a new instance of the <see cref="DropWindow"/> class.
    /// </summary>
    /// <param name="settings">Whether it is shown, and where.</param>
    /// <param name="transfers">Sends the files.</param>
    /// <param name="localization">Texts.</param>
    public DropWindow(ISettingsStore settings, FileTransferService transfers, LocalizationService localization)
    {
        _settings = settings;
        _transfers = transfers;
        _localization = localization;
        InitializeComponent();
        var presenter = OverlappedPresenter.CreateForContextMenu();
        presenter.IsAlwaysOnTop = true;
        presenter.SetBorderAndTitleBar(false, false);
        AppWindow.SetPresenter(presenter);
        NativeMethods.HideFromSwitchers(WindowNative.GetWindowHandle(this));
        _idle = DispatcherQueue.CreateTimer();
        _idle.Interval = TimeSpan.FromSeconds(4);
        _idle.IsRepeating = false;
        _idle.Tick += (sender, e) => Say("Drop_Idle");
        Say("Drop_Idle");
        settings.Changed += (sender, current) => DispatcherQueue.TryEnqueue(Apply);
        Apply();
    }

    /// <summary>
    /// Shows or hides the box as the settings say.
    /// </summary>
    public void Apply()
    {
        var current = _settings.Current;
        var show = current.DropBox && current.IsOn(AppPart.Files);

        if (show == _shown)
        {
            return;
        }

        _shown = show;

        if (!show)
        {
            AppWindow.Hide();
            return;
        }

        var hwnd = WindowNative.GetWindowHandle(this);
        var scale = NativeMethods.GetDpiForWindow(hwnd) / 96d;
        var size = new SizeInt32((int)(_width * scale), (int)(_height * scale));
        AppWindow.MoveAndResize(Place(current.DropBoxX, current.DropBoxY, size, (int)(_margin * scale)));
        AppWindow.Show(activateWindow: false);
        NativeMethods.RemoveFrame(hwnd);
    }

    // Where it was, as long as that is still on a screen; the bottom right corner otherwise.
    private static RectInt32 Place(int? x, int? y, SizeInt32 size, int margin)
    {
        if (x is { } left && y is { } top)
        {
            var near = DisplayArea.GetFromPoint(new PointInt32(left + (size.Width / 2), top + (size.Height / 2)), DisplayAreaFallback.Nearest).WorkArea;
            return new RectInt32(Math.Clamp(left, near.X, near.X + near.Width - size.Width), Math.Clamp(top, near.Y, near.Y + near.Height - size.Height), size.Width, size.Height);
        }

        var area = DisplayArea.Primary.WorkArea;
        return new RectInt32(area.X + area.Width - size.Width - margin, area.Y + area.Height - size.Height - margin, size.Width, size.Height);
    }

    private void Say(string key, bool over = false)
    {
        Text.Text = _localization.GetString(key);
        Card.Opacity = over ? 1 : 0.88;
        Mark.Foreground = over ? (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["FenpoAcceptBrush"] : new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.White);
    }

    private void OnDragEnter(object sender, DragEventArgs e)
    {
        if (e.DataView.Contains(StandardDataFormats.StorageItems))
        {
            _idle.Stop();
            Say("Drop_Over", over: true);
        }
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        if (e.DataView.Contains(StandardDataFormats.StorageItems))
        {
            e.AcceptedOperation = DataPackageOperation.Copy;
        }
    }

    private void OnDragLeave(object sender, DragEventArgs e) => Say("Drop_Idle");

    private async void OnDrop(object sender, DragEventArgs e)
    {
        if (!e.DataView.Contains(StandardDataFormats.StorageItems))
        {
            return;
        }

        try
        {
            var items = await e.DataView.GetStorageItemsAsync();
            await SendAsync([.. items.OfType<StorageFile>().Select(f => f.Path)]);
        }
        catch (Exception exception) when (exception is System.Runtime.InteropServices.COMException or UnauthorizedAccessException)
        {
            // What was dragged is gone, or belongs to a program with more rights.
            Say("Files_NothingToSend");
            _idle.Start();
        }
    }

    /// <summary>
    /// Sends files and says in the box what became of them.
    /// </summary>
    /// <param name="paths">Files.</param>
    /// <returns>A task.</returns>
    internal async Task SendAsync(IReadOnlyList<string> paths)
    {
        var result = await _transfers.SendAsync(paths);
        Say(result switch
        {
            SendFilesResult.Started => "Drop_Started",
            SendFilesResult.Queued => "Drop_Queued",
            SendFilesResult.NothingToSend => "Drop_Nothing",
            _ => "Drop_NotSent",
        });
        _idle.Start();
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => _settings.Update(s => s with { DropBox = false });

    private void OnPressed(object sender, PointerRoutedEventArgs e)
    {
        if (Root.CapturePointer(e.Pointer))
        {
            _grip = e.GetCurrentPoint(Root).Position;
        }
    }

    private void OnMoved(object sender, PointerRoutedEventArgs e)
    {
        if (_grip is not { } grip)
        {
            return;
        }

        // The box moves under the pointer, so what is left between the two is how far it still has to go.
        var at = e.GetCurrentPoint(Root).Position;
        var scale = Root.XamlRoot.RasterizationScale;
        AppWindow.Move(new PointInt32(AppWindow.Position.X + (int)((at.X - grip.X) * scale), AppWindow.Position.Y + (int)((at.Y - grip.Y) * scale)));
    }

    private void OnReleased(object sender, PointerRoutedEventArgs e)
    {
        if (_grip is null)
        {
            return;
        }

        _grip = null;
        Root.ReleasePointerCaptures();
        var at = AppWindow.Position;
        _settings.Update(s => s with { DropBoxX = at.X, DropBoxY = at.Y });
    }
}
