using System.Diagnostics;
using System.Runtime.InteropServices;
using Fenpo.App.Controls;
using Fenpo.App.Helpers;
using Fenpo.App.Services;
using Fenpo.Core.Motion;
using Fenpo.Core.Transfers;
using Fenpo.Protocol.V1;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.ApplicationModel.DataTransfer;
using Windows.Graphics;
using Windows.Storage;
using WinRT.Interop;

namespace Fenpo.App;

/// <summary>
/// A photo the user threw from the phone, or a file sent from it: it flies in over the desktop as a preview, becomes the photo once that is here,
/// and stays for a moment to be opened or dragged into another program. Never takes the focus.
/// </summary>
public sealed partial class ThrownPhotoWindow : Window
{
    private const double _longSide = 260;

    // Room for the photo to turn in without being cut off.
    private const double _side = 340;

    private static readonly TimeSpan _stays = TimeSpan.FromSeconds(8);
    private static readonly TimeSpan _sampleStays = TimeSpan.FromSeconds(2.5);
    private static readonly TimeSpan _leaves = TimeSpan.FromMilliseconds(260);

    // As long as the scene's own shadow needs to go (Shade in ThrowScenes.hlsl).
    private static readonly TimeSpan _takesOver = TimeSpan.FromMilliseconds(300);

    // A photo does not wait longer for its scene; the user who only looks at it does.
    private static readonly TimeSpan _sceneWait = TimeSpan.FromMilliseconds(700);
    private static readonly TimeSpan _sampleWait = TimeSpan.FromSeconds(6);

    private readonly FileTransfer _transfer;
    private readonly PhotoThrow _thrown;
    private readonly ILogger _logger;
    private readonly DispatcherQueueTimer _rest;
    private readonly Stopwatch _clock = new();
    private readonly List<ThrowSprite> _sprites = [];
    private readonly string _animation;
    private readonly bool _sample;
    private ThrowShow? _show;
    private ThrowEffectsWindow? _effects;
    private ThrowSceneWindow? _scene;
    private ThrowMoment _moment;
    private RectInt32 _area;
    private int _pixels;
    private byte[] _preview = [];
    private bool _bare;
    private Brush? _ground;
    private bool _landed;
    private bool _over;
    private bool _leaving;

    /// <summary>
    /// Initializes a new instance of the <see cref="ThrownPhotoWindow"/> class.
    /// </summary>
    /// <param name="transfer">The photos on their way.</param>
    /// <param name="thrown">How they were thrown.</param>
    /// <param name="animation">How it comes in, one of <see cref="ThrowAnimations"/>.</param>
    /// <param name="sample">Whether the user only looks at the animation: it leaves sooner.</param>
    /// <param name="localization">Texts.</param>
    /// <param name="logger">Logger.</param>
    public ThrownPhotoWindow(FileTransfer transfer, PhotoThrow thrown, string animation, bool sample, LocalizationService localization, ILogger logger)
    {
        _animation = animation;
        _sample = sample;
        _transfer = transfer;
        _thrown = thrown;
        _logger = logger;
        InitializeComponent();
        var presenter = OverlappedPresenter.CreateForContextMenu();
        presenter.IsAlwaysOnTop = true;
        presenter.SetBorderAndTitleBar(false, false);
        AppWindow.SetPresenter(presenter);
        NativeMethods.HideFromSwitchers(WindowNative.GetWindowHandle(this));
        AutomationProperties.SetName(Card, localization.Format("Thrown_Name", transfer.Files[0].Name));
        Card.Width = _longSide;
        Card.Height = _longSide * 0.75;

        if (transfer.Files.Count > 1)
        {
            CountText.Text = localization.Format("Thrown_More", transfer.Files.Count - 1);
            CountBadge.Visibility = Visibility.Visible;
        }

        _rest = DispatcherQueue.CreateTimer();
        _rest.Interval = sample ? _sampleStays : _stays;
        _rest.IsRepeating = false;
        _rest.Tick += (sender, e) => Leave();
        Closed += OnClosed;
    }

    private int LongestPixels => (int)(_longSide * _pixels / _side);

    /// <summary>
    /// Shows the photo coming in.
    /// </summary>
    /// <returns>A task that completes when it flies.</returns>
    public async Task FlyAsync()
    {
        var hwnd = WindowNative.GetWindowHandle(this);

        // On the screen the user looks at.
        _ = GetCursorPos(out var cursor);
        _area = DisplayArea.GetFromPoint(new PointInt32(cursor.X, cursor.Y), DisplayAreaFallback.Primary).WorkArea;
        AppWindow.Move(new PointInt32(_area.X, _area.Y));
        _pixels = (int)(_side * NativeMethods.GetDpiForWindow(hwnd) / 96d);
        await ShowPreviewAsync();
        var stage = new ThrowStage(_area.Width, _area.Height, _pixels);
        _show = ThrowAnimations.Create(_animation, new ThrowFlight(stage.Width, stage.Height, stage.Card, _thrown.X, _thrown.Angle, _thrown.Speed), stage);

        // Before the photo, so it lies under it.
        if (Motion.IsOn && _show.Scene is { } scene)
        {
            await ShowSceneAsync(scene);
        }

        if (_leaving)
        {
            EndEffects();
            return;
        }

        MoveTo(Motion.IsOn ? TimeSpan.Zero : _show.Length);

        if (Motion.IsOn && _scene is null && _animation != ThrowAnimations.Default)
        {
            _effects = new ThrowEffectsWindow(_area);
        }

        AppWindow.Show(activateWindow: false);
        NativeMethods.RemoveFrame(hwnd);
        _transfer.Changed += OnTransferChanged;
        _clock.Restart();
        CompositionTarget.Rendering += OnRendering;
        Follow();
    }

    private void OnRendering(object? sender, object e)
    {
        var time = Motion.IsOn ? _clock.Elapsed : _show!.End;

        if (!_landed)
        {
            MoveTo(time);

            if (time >= _show!.Length)
            {
                _landed = true;
                Rest();
            }
        }

        if (time >= _show!.End)
        {
            CompositionTarget.Rendering -= OnRendering;
            Card.Opacity = 1;
            EndEffects();
        }
        else if (_scene is not null)
        {
            // The card takes over from the photo in the scene, which lies at the same place by now.
            Card.Opacity = Math.Clamp(1 - (_show.End - time) / _takesOver, 0, 1);
            DrawScene(time);
        }
        else if (_effects is not null)
        {
            _sprites.Clear();
            _show.Draw(time, _sprites);
            _effects.Draw(_sprites);
        }
    }

    private void EndEffects()
    {
        _effects?.Close();
        _effects = null;
        _scene?.Close();
        _scene = null;
    }

    private async Task ShowSceneAsync(string scene)
    {
        var (area, photo, longest) = (_area, _preview, LongestPixels);
        var ready = Task.Run(() => ThrowSceneWindow.PrepareAsync(scene, ThrownPhotos.SceneCache, area, photo, longest));

        if (await Task.WhenAny(ready, Task.Delay(_sample ? _sampleWait : _sceneWait)) != ready)
        {
            _logger.LogInformation("The scene of a thrown photo was not ready in time");
            _ = ready.ContinueWith(late => late.Result.Renderer.Dispose(), CancellationToken.None, TaskContinuationOptions.OnlyOnRanToCompletion, TaskScheduler.Default);
            return;
        }

        try
        {
            var (renderer, desktop, hasPhoto) = await ready;
            _scene = new ThrowSceneWindow(renderer, _area);
            var rest = _show!.At(_show.End);
            _moment = new ThrowMoment
            {
                Size = new(_area.Width, _area.Height),
                Entry = new((float)new ThrowFlight(_area.Width, _area.Height, _pixels, _thrown.X, _thrown.Angle, _thrown.Speed).At(TimeSpan.Zero).X, _area.Height),
                Rest = new((float)rest.X, (float)rest.Y),
                Length = (float)_show.Length.TotalSeconds,
                End = (float)_show.End.TotalSeconds,
                Unit = _pixels,
                HasDesktop = desktop ? 1 : 0,
                HasPicture = hasPhoto ? 1 : 0,
                Bare = _bare ? 1 : 0,
            };
            DrawScene(TimeSpan.Zero);
        }
        catch (Exception exception)
        {
            // No graphics card, or one that cannot do it: the photo comes in without.
            _logger.LogInformation("The scene of a thrown photo could not be drawn: {Reason}", exception.Message);
            EndEffects();
        }
    }

    private void DrawScene(TimeSpan time)
    {
        var pose = _show!.At(time);
        var pixel = _pixels / _side / 2;
        _moment.Time = (float)time.TotalSeconds;
        _moment.Photo = new((float)pose.X, (float)pose.Y);
        _moment.Half = new((float)(Card.Width * pixel * pose.ScaleX), (float)(Card.Height * pixel * pose.ScaleY));
        _moment.Turn = (float)(pose.Turn * Math.PI / 180);
        _moment.Opacity = (float)pose.Opacity;
        _moment.Zoom = (float)pose.ScaleX;

        try
        {
            _scene!.Draw(_moment);
        }
        catch (Exception exception)
        {
            // The graphics card was reset or taken away.
            _logger.LogInformation("The scene of a thrown photo ended early: {Reason}", exception.Message);
            Card.Opacity = pose.Opacity;
            EndEffects();
        }
    }

    private void MoveTo(TimeSpan time)
    {
        var pose = _show!.At(time);
        AppWindow.MoveAndResize(new RectInt32(_area.X + (int)(pose.X - (_pixels / 2d)), _area.Y + (int)(pose.Y - (_pixels / 2d)), _pixels, _pixels));
        Turn.Rotation = pose.Turn;
        Turn.ScaleX = pose.ScaleX;
        Turn.ScaleY = pose.ScaleY;

        // The scene draws the photo itself, so that it can bend it.
        Card.Opacity = _scene is null ? pose.Opacity : 0;
    }

    private async Task ShowPreviewAsync()
    {
        try
        {
            (_preview, var isPreview) = _thrown.PreviewJpeg.Length > 0 ? (_thrown.PreviewJpeg.ToByteArray(), true)
                : _transfer.State == FileTransferState.Completed && _transfer.SavedPaths.Count > 0 ? await FilePictures.OfAsync(_transfer.SavedPaths[0], ThrownPhotos.IconFolder)
                : (await FilePictures.OfTypeAsync(_transfer.Files[0].Name, ThrownPhotos.IconFolder), false);

            if (_preview.Length == 0)
            {
                return;
            }

            // As large as it is shown: one that Windows shrinks while it flies has jagged edges.
            var picture = new BitmapImage { DecodePixelType = DecodePixelType.Physical, DecodePixelWidth = LongestPixels };
            using var stream = new MemoryStream(_preview);
            await picture.SetSourceAsync(stream.AsRandomAccessStream());

            FitCard(picture);
            Preview.Source = picture;
            Placeholder.Visibility = Visibility.Collapsed;

            if (!isPreview)
            {
                // An icon has its own shape.
                _bare = true;
                _ground = Frame.Background;
                Frame.Background = null;
                Frame.CornerRadius = new CornerRadius(0);
            }
        }
        catch (Exception exception)
        {
            _logger.LogInformation("The preview of a thrown photo could not be shown: {Reason}", exception.Message);
        }
    }

    private void FitCard(BitmapImage picture)
    {
        if (picture.PixelWidth > 0 && picture.PixelHeight > 0)
        {
            var scale = _longSide / Math.Max(picture.PixelWidth, picture.PixelHeight);
            Card.Width = Math.Max(90, picture.PixelWidth * scale);
            Card.Height = Math.Max(90, picture.PixelHeight * scale);
        }
    }

    // What is in the file, in place of the preview or the icon.
    private void ShowContent(BitmapImage picture)
    {
        if (_bare)
        {
            _bare = false;
            FitCard(picture);
            Preview.Visibility = Visibility.Collapsed;
            Frame.Background = _ground;
            Frame.CornerRadius = new CornerRadius(12);
        }

        Photo.Opacity = 1;
    }

    private void OnTransferChanged(object? sender, EventArgs e) => DispatcherQueue.TryEnqueue(Follow);

    private void Follow()
    {
        if (_leaving)
        {
            return;
        }

        Progress.Value = _transfer.TotalBytes == 0 ? 0 : (double)_transfer.BytesDone / _transfer.TotalBytes;

        if (_transfer.State is FileTransferState.Failed or FileTransferState.Cancelled)
        {
            Leave();
        }
        else if (_transfer.State == FileTransferState.Completed && Progress.Visibility == Visibility.Visible)
        {
            Progress.Visibility = Visibility.Collapsed;
            ShowPhoto();
            Rest();
        }
    }

    // In place of the preview, once it can be decoded.
    private void ShowPhoto()
    {
        if (_transfer.SavedPaths.Count == 0)
        {
            return;
        }

        var picture = new BitmapImage { DecodePixelType = DecodePixelType.Logical, DecodePixelWidth = (int)Card.Width };
        picture.ImageOpened += (sender, e) => ShowContent(picture);
        picture.ImageFailed += (sender, e) => _ = ShowFileAsync(_transfer.SavedPaths[0]);
        picture.UriSource = new Uri(_transfer.SavedPaths[0]);
        Photo.Source = picture;
    }

    // A video or a document: the preview Windows makes of it, if it makes one.
    private async Task ShowFileAsync(string path)
    {
        try
        {
            var (bytes, isPreview) = await FilePictures.OfAsync(path, ThrownPhotos.IconFolder);

            if (!isPreview || _leaving)
            {
                return;
            }

            var picture = new BitmapImage { DecodePixelType = DecodePixelType.Physical, DecodePixelWidth = LongestPixels };
            using var stream = new MemoryStream(bytes);
            await picture.SetSourceAsync(stream.AsRandomAccessStream());
            Photo.Source = picture;
            ShowContent(picture);
        }
        catch (Exception exception)
        {
            _logger.LogInformation("Windows has no preview of a thrown file: {Reason}", exception.Message);
        }
    }

    private void Rest()
    {
        if (_landed && !_over && _transfer.State == FileTransferState.Completed && !_leaving)
        {
            _rest.Stop();
            _rest.Start();
        }
    }

    private async void Leave()
    {
        if (_leaving)
        {
            return;
        }

        _leaving = true;
        CompositionTarget.Rendering -= OnRendering;
        EndEffects();
        _rest.Stop();

        if (Motion.IsOn)
        {
            Root.Opacity = 0;
            await Task.Delay(_leaves);
        }

        Close();
    }

    private void OnClosed(object sender, WindowEventArgs args)
    {
        CompositionTarget.Rendering -= OnRendering;
        EndEffects();
        _transfer.Changed -= OnTransferChanged;
        _rest.Stop();
    }

    private async void OnDragStarting(UIElement sender, DragStartingEventArgs args)
    {
        if (_transfer.State != FileTransferState.Completed || _transfer.SavedPaths.Count == 0)
        {
            args.Cancel = true;
            return;
        }

        var deferral = args.GetDeferral();

        try
        {
            var files = new List<IStorageItem>();

            foreach (var path in _transfer.SavedPaths)
            {
                files.Add(await StorageFile.GetFileFromPathAsync(path));
            }

            args.Data.SetStorageItems(files);
            args.Data.RequestedOperation = DataPackageOperation.Copy;
            args.AllowedOperations = DataPackageOperation.Copy;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or COMException)
        {
            args.Cancel = true;
        }
        finally
        {
            deferral.Complete();
        }
    }

    private void OnTapped(object sender, TappedRoutedEventArgs e)
    {
        if (_transfer.State == FileTransferState.Completed && _transfer.SavedPaths.Count > 0)
        {
            try
            {
                var path = _transfer.SavedPaths[0];
                Process.Start(MimeTypes.MayOpen(path) ? new ProcessStartInfo(path) { UseShellExecute = true } : new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true });
                Leave();
            }
            catch (System.ComponentModel.Win32Exception exception)
            {
                _logger.LogInformation("A thrown photo could not be opened: {Reason}", exception.Message);
            }
        }
    }

    private void OnPointerEntered(object sender, PointerRoutedEventArgs e)
    {
        _over = true;
        _rest.Stop();
        CloseButton.Opacity = 1;
    }

    private void OnPointerExited(object sender, PointerRoutedEventArgs e)
    {
        _over = false;
        CloseButton.Opacity = 0;
        Rest();
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => Leave();

    [LibraryImport("user32.dll")]
    private static partial int GetCursorPos(out Place point);

    [StructLayout(LayoutKind.Sequential)]
    private struct Place
    {
        public int X;
        public int Y;
    }
}
