using Fenpo.App.Helpers;
using Fenpo.App.Services;
using Fenpo.Protocol.V1;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.Foundation;
using WinRT.Interop;

namespace Fenpo.App;

/// <summary>
/// The screen of another PC of the user. A click on the picture gives that PC the keyboard, also keys like Alt+Tab, until
/// the user goes to another window or presses Ctrl+Alt+Esc; the mouse is there wherever it is on the picture.
/// </summary>
public sealed partial class PeerScreenWindow : Window
{
    private static readonly TimeSpan _pillStays = TimeSpan.FromSeconds(2.5);

    private readonly string _deviceId;
    private readonly PeerService _peers;
    private readonly PeerScreenService _screens;
    private readonly PeerInputService _input;
    private readonly LocalizationService _localization;
    private readonly ILogger _logger;
    private readonly DispatcherQueue _dispatcher;
    private readonly DispatcherQueueTimer _pillTimer;
    private CancellationTokenSource? _stop;
    private LiveH264Player? _player;
    private LivePcmPlayer? _sound;
    private MediaFeed? _feed;
    private PcScreenStatus? _status;
    private PointerPointProperties? _pressed;
    private bool _listing;
    private bool _working;
    private bool _closed;

    /// <summary>
    /// Initializes a new instance of the <see cref="PeerScreenWindow"/> class.
    /// </summary>
    /// <param name="deviceId">The PC.</param>
    /// <param name="name">Its name.</param>
    /// <param name="peers">The PCs.</param>
    /// <param name="screens">Fetches the screen.</param>
    /// <param name="input">Sends the mouse and keyboard.</param>
    /// <param name="themeService">Applies the Theme setting to this window.</param>
    /// <param name="localization">Strings.</param>
    /// <param name="logger">Logger.</param>
    public PeerScreenWindow(string deviceId, string name, PeerService peers, PeerScreenService screens, PeerInputService input, ThemeService themeService, LocalizationService localization, ILogger<PeerScreenWindow> logger)
    {
        _deviceId = deviceId;
        _peers = peers;
        _screens = screens;
        _input = input;
        _localization = localization;
        _logger = logger;
        InitializeComponent();
        _dispatcher = DispatcherQueue;
        Title = localization.Format("PeerScreen_Title", name);
        TitleText.Text = Title;
        FullTitle.Text = name;
        ExtendsContentIntoTitleBar = true;
        AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Tall;
        SetTitleBar(Bar);
        AppWindow.SetIcon("Assets/Fenpo.ico");
        var scale = NativeMethods.GetDpiForWindow(WindowNative.GetWindowHandle(this)) / 96d;
        AppWindow.Resize(new Windows.Graphics.SizeInt32((int)(1180 * scale), (int)(740 * scale)));
        themeService.Register(this);

        _pillTimer = _dispatcher.CreateTimer();
        _pillTimer.Interval = _pillStays;
        _pillTimer.IsRepeating = false;
        _pillTimer.OnTick(() => FullPill.Visibility = Visibility.Collapsed);
        _screens.StatusReceived += OnStatus;
        _input.Changed += OnInputChanged;
        Activated += (_, e) => OnActivated(e.WindowActivationState);
        Closed += (_, _) => OnClosed();
    }

    /// <summary>
    /// Shows the window and asks the PC for its screen.
    /// </summary>
    public void Start()
    {
        Activate();
        _ = AskAsync(0);
    }

    private static PcButton ButtonOf(PointerUpdateKind kind) => kind switch
    {
        PointerUpdateKind.LeftButtonPressed or PointerUpdateKind.LeftButtonReleased => PcButton.Left,
        PointerUpdateKind.RightButtonPressed or PointerUpdateKind.RightButtonReleased => PcButton.Right,
        PointerUpdateKind.MiddleButtonPressed or PointerUpdateKind.MiddleButtonReleased => PcButton.Middle,
        _ => PcButton.Unspecified,
    };

    private async Task AskAsync(uint monitor)
    {
        StopPicture();
        Work(false);
        _status = null;
        ShowState("PeerScreen_Waiting", waiting: true, again: false);
        var stop = _stop = new CancellationTokenSource();
        var screen = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Nearest).OuterBounds;
        var status = await _screens.AskAsync(_deviceId, monitor, (uint)Math.Max(screen.Width, screen.Height));

        if (stop.IsCancellationRequested)
        {
            return;
        }

        Follow(status);

        if (status.State != PcScreenState.Streaming)
        {
            return;
        }

        await _screens.WatchAsync(_deviceId, status, feed => _dispatcher.Post(() => Play(feed, stop.Token)), stop.Token);

        if (!stop.IsCancellationRequested && _status?.State == PcScreenState.Streaming)
        {
            // It broke without a word: the other PC is gone.
            Follow(new PcScreenStatus { State = PcScreenState.Failed });
        }
    }

    private void OnStatus(object? sender, (string DeviceId, PcScreenStatus Status) message)
    {
        if (message.DeviceId == _deviceId)
        {
            _dispatcher.Post(() => Follow(message.Status));
        }
    }

    private void Follow(PcScreenStatus status)
    {
        _status = status;
        ShowKeys();

        if (status.State == PcScreenState.Streaming)
        {
            _listing = true;
            MonitorBox.Items.Clear();

            foreach (var monitor in status.Monitors)
            {
                MonitorBox.Items.Add(_localization.Format("PeerScreen_MonitorName", monitor.Number, monitor.Width, monitor.Height));
            }

            MonitorBox.SelectedIndex = (int)status.Monitor - 1;
            MonitorBox.Visibility = status.Monitors.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
            _listing = false;
            return;
        }

        StopPicture();
        Work(false);
        ShowState(
            status.State switch
            {
                PcScreenState.Locked => "PeerScreen_Locked",
                PcScreenState.NotAllowed => "PeerScreen_NotAllowed",
                PcScreenState.Failed => "PeerScreen_Failed",
                _ => "PeerScreen_Stopped",
            },
            waiting: false,
            again: true);
    }

    private void Play(MediaFeed feed, CancellationToken stopped)
    {
        if (stopped.IsCancellationRequested || _closed)
        {
            return;
        }

        _feed = feed;
        _player = new LiveH264Player(feed.Packets, feed.Open.Video.Width, feed.Open.Video.Height, _logger, () => _screens.RenewPicture(_deviceId, feed.Open.StreamId));
        Player.Show(_player);
        PlaySound();
        StatePanel.Visibility = Visibility.Collapsed;
        Waiting.IsWaiting = false;
    }

    private void PlaySound()
    {
        _sound?.Dispose();
        _sound = SoundButton.IsChecked == true && _feed is { } feed ? new LivePcmPlayer(feed.Audio, feed.Open.AudioSampleRate, feed.Open.AudioChannels, _logger) : null;

        if (_sound is not null)
        {
            _sound.Player.CommandManager.IsEnabled = false;
        }
    }

    private void StopPicture()
    {
        _stop?.Cancel();
        _stop = null;
        _feed = null;
        Player.Show(null);
        _player?.Dispose();
        _player = null;
        _sound?.Dispose();
        _sound = null;
    }

    private void ShowState(string text, bool waiting, bool again)
    {
        StateText.Text = _localization.GetString(text);
        Waiting.IsWaiting = waiting;
        Waiting.Visibility = waiting ? Visibility.Visible : Visibility.Collapsed;
        AgainButton.Visibility = again ? Visibility.Visible : Visibility.Collapsed;
        StatePanel.Visibility = Visibility.Visible;
    }

    private void OnClosed()
    {
        _closed = true;
        _screens.StatusReceived -= OnStatus;
        _input.Changed -= OnInputChanged;
        _pillTimer.Stop();
        Work(false);
        StopPicture();
        _screens.Leave(_deviceId);
    }

    private void OnActivated(WindowActivationState state)
    {
        if (state == WindowActivationState.Deactivated)
        {
            Work(false);
        }
    }

    // That PC has the mouse on the picture and the keyboard, or this one has both.
    private void Work(bool on)
    {
        on &= _status?.State == PcScreenState.Streaming && _peers.LetsControl(_deviceId);

        if (_working == on)
        {
            return;
        }

        _working = on;
        _input.WorkIn(on ? _deviceId : null);
        ShowKeys();
    }

    private void OnInputChanged(object? sender, EventArgs e) => _dispatcher.Post(() =>
    {
        // Ctrl+Alt+Esc, or that PC did not want it.
        if (_working && !_input.WorksIn(_deviceId))
        {
            _working = false;
        }

        ShowKeys();
    });

    private void ShowKeys() => KeysText.Text = _status?.State != PcScreenState.Streaming ? string.Empty
        : _localization.GetString(!_peers.LetsControl(_deviceId) ? "PeerScreen_OnlyWatch" : _working ? "PeerScreen_KeysThere" : "PeerScreen_KeysHere");

    // Where the picture is inside the element (letterboxed, Uniform) and a point on it as 0..1.
    private PcPoint? ToPicture(Point point, bool clamp)
    {
        double pictureWidth = _player?.Size.Width ?? 0;
        double pictureHeight = _player?.Size.Height ?? 0;
        var width = Surface.ActualWidth;
        var height = Surface.ActualHeight;

        if (pictureWidth == 0 || pictureHeight == 0 || width == 0 || height == 0)
        {
            return null;
        }

        var scale = Math.Min(width / pictureWidth, height / pictureHeight);
        var x = (point.X - ((width - (pictureWidth * scale)) / 2)) / (pictureWidth * scale);
        var y = (point.Y - ((height - (pictureHeight * scale)) / 2)) / (pictureHeight * scale);

        if (clamp)
        {
            (x, y) = (Math.Clamp(x, 0, 1), Math.Clamp(y, 0, 1));
        }

        return x is < 0 or > 1 || y is < 0 or > 1 ? null : new PcPoint { X = (float)x, Y = (float)y };
    }

    private void OnPointerMoved(object sender, PointerRoutedEventArgs e)
    {
        var point = e.GetCurrentPoint(Surface);

        if (BarRow.Height.Value == 0 && point.Position.Y < 6)
        {
            FullPill.Visibility = Visibility.Visible;
            _pillTimer.Start();
        }

        if (!_working)
        {
            return;
        }

        if (ToPicture(point.Position, clamp: _pressed is not null) is not { } at)
        {
            return;
        }

        // A second button while one is held comes as a move.
        var kind = point.Properties.PointerUpdateKind;
        _input.Point(at, kind == PointerUpdateKind.Other ? null : Pressed(kind, IsDown(kind)));
    }

    private static bool IsDown(PointerUpdateKind kind) => kind is PointerUpdateKind.LeftButtonPressed or PointerUpdateKind.RightButtonPressed or PointerUpdateKind.MiddleButtonPressed or PointerUpdateKind.XButton1Pressed or PointerUpdateKind.XButton2Pressed;

    private static PeerInput Pressed(PointerUpdateKind kind, bool down) => new()
    {
        Button = new PeerButton
        {
            Button = ButtonOf(kind),
            Extra = kind is PointerUpdateKind.XButton1Pressed or PointerUpdateKind.XButton1Released ? 1u : kind is PointerUpdateKind.XButton2Pressed or PointerUpdateKind.XButton2Released ? 2u : 0,
            Down = down,
        },
    };

    private void OnPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        var point = e.GetCurrentPoint(Surface);

        if (ToPicture(point.Position, clamp: false) is not { } at)
        {
            return;
        }

        Work(true);

        if (_working)
        {
            _pressed = point.Properties;
            Surface.CapturePointer(e.Pointer);
            _input.Point(at, Pressed(point.Properties.PointerUpdateKind, down: true));
        }
    }

    private void OnPointerReleased(object sender, PointerRoutedEventArgs e)
    {
        Surface.ReleasePointerCapture(e.Pointer);

        if (_pressed is null)
        {
            return;
        }

        _pressed = null;
        var point = e.GetCurrentPoint(Surface);

        if (_working && ToPicture(point.Position, clamp: true) is { } at)
        {
            _input.Point(at, Pressed(point.Properties.PointerUpdateKind, down: false));
        }
    }

    private void OnPointerWheelChanged(object sender, PointerRoutedEventArgs e)
    {
        var point = e.GetCurrentPoint(Surface);

        if (_working && ToPicture(point.Position, clamp: false) is { } at)
        {
            var notches = point.Properties.MouseWheelDelta / 120f;
            _input.Point(at, new PeerInput { Scroll = point.Properties.IsHorizontalMouseWheel ? new PcScroll { Dx = notches } : new PcScroll { Dy = -notches } });
        }
    }

    private void OnMonitorChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_listing && MonitorBox.SelectedIndex >= 0)
        {
            _ = AskAsync((uint)MonitorBox.SelectedIndex + 1);
        }
    }

    private void OnSoundClick(object sender, RoutedEventArgs e) => PlaySound();

    private void OnAgainClick(object sender, RoutedEventArgs e) => _ = AskAsync(0);

    private void OnFullClick(object sender, RoutedEventArgs e)
    {
        var full = AppWindow.Presenter.Kind != AppWindowPresenterKind.FullScreen;
        AppWindow.SetPresenter(full ? AppWindowPresenterKind.FullScreen : AppWindowPresenterKind.Overlapped);
        BarRow.Height = new GridLength(full ? 0 : 48);
        Bar.Visibility = full ? Visibility.Collapsed : Visibility.Visible;
        FullPill.Visibility = full ? Visibility.Visible : Visibility.Collapsed;

        if (full)
        {
            _pillTimer.Start();
        }
    }
}
