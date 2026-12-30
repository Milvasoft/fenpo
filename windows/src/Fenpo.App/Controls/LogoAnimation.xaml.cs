using System.Numerics;
using Fenpo.Core.Motion;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Foundation;
using Windows.UI.ViewManagement;
using Path = Microsoft.UI.Xaml.Shapes.Path;

namespace Fenpo.App.Controls;

/// <summary>
/// The animated logo. It plays once when it appears; with <see cref="IsWaiting"/> bound it is a progress indicator that
/// repeats while true. With Windows' animation effects off it is the still logo.
/// </summary>
public sealed partial class LogoAnimation : UserControl
{
    /// <summary>Identifies <see cref="IsWaiting"/>.</summary>
    public static readonly DependencyProperty IsWaitingProperty = DependencyProperty.Register(nameof(IsWaiting), typeof(bool), typeof(LogoAnimation), new PropertyMetadata(false, (sender, _) => ((LogoAnimation)sender).Restart()));

    // After a stall (the page is still loading) the animation goes on where it was instead of jumping ahead.
    private static readonly TimeSpan _longestStep = TimeSpan.FromMilliseconds(50);
    private static readonly TimeSpan _shortestStep = TimeSpan.FromMilliseconds(15);
    private static readonly Lazy<ShapeAnimation?> _animation = new(Load);

    private readonly List<LayerShape> _shapes = [];
    private TimeSpan _elapsed;
    private TimeSpan? _lastTick;
    private bool _ticking;
    private XamlRoot? _root;

    /// <summary>
    /// Initializes a new instance of the <see cref="LogoAnimation"/> class.
    /// </summary>
    public LogoAnimation()
    {
        InitializeComponent();

        if (_animation.Value is { } animation)
        {
            Surface.Width = animation.Width;
            Surface.Height = animation.Height;

            foreach (var layer in animation.Layers)
            {
                var shape = new LayerShape(layer);
                _shapes.Add(shape);
                Surface.Children.Add(shape.Path);
            }
        }
        else
        {
            Drawing.Visibility = Visibility.Collapsed;
            StillLogo.Source = new BitmapImage(new Uri("ms-appx:///Assets/AppLogo.png"));
            StillLogo.Visibility = Visibility.Visible;
        }

        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    /// <summary>Gets or sets a value indicating whether something is awaited: the logo repeats and counts as progress.</summary>
    public bool IsWaiting
    {
        get => (bool)GetValue(IsWaitingProperty);
        set => SetValue(IsWaitingProperty, value);
    }

    /// <inheritdoc/>
    protected override AutomationPeer OnCreateAutomationPeer() => new LogoAnimationPeer(this);

    private static ShapeAnimation? Load()
    {
        try
        {
            return ShapeAnimation.Parse(File.ReadAllText(System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "logo-animation.json")));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or FormatException or System.Text.Json.JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return null;
        }
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _root = XamlRoot;
        _root.Changed += OnRootChanged;
        Restart();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (_root is not null)
        {
            _root.Changed -= OnRootChanged;
            _root = null;
        }

        StopTicking();
    }

    // The window was hidden to the tray or came back.
    private void OnRootChanged(XamlRoot sender, XamlRootChangedEventArgs args) => Update();

    private void Restart()
    {
        _elapsed = TimeSpan.Zero;
        Update();
    }

    private void Update()
    {
        if (_root is null || _animation.Value is not { } animation)
        {
            return;
        }

        if (!new UISettings().AnimationsEnabled)
        {
            StopTicking();
            Draw(new LogoPlayback(animation.LastFrame, 1, true));
            return;
        }

        var playback = LogoPlayback.At(animation, _elapsed, IsWaiting);
        Draw(playback);

        if (playback.IsFinished || !_root.IsHostVisible)
        {
            StopTicking();
        }
        else if (!_ticking)
        {
            _ticking = true;
            _lastTick = null;
            CompositionTarget.Rendering += OnRendering;
        }
    }

    private void StopTicking()
    {
        if (_ticking)
        {
            _ticking = false;
            CompositionTarget.Rendering -= OnRendering;
        }
    }

    private void OnRendering(object? sender, object e)
    {
        var now = ((RenderingEventArgs)e).RenderingTime;
        var step = now - (_lastTick ?? now);

        // Rendering follows the monitor (up to 240 Hz and more); the file has 60 frames per second.
        if (_lastTick is not null && step < _shortestStep)
        {
            return;
        }

        _lastTick = now;
        _elapsed += step < _longestStep ? step : _longestStep;
        Update();
    }

    private void Draw(LogoPlayback playback)
    {
        Drawing.Opacity = playback.Opacity;

        foreach (var shape in _shapes)
        {
            shape.Draw(playback.Frame);
        }
    }

    // One layer as a XAML path; its points are moved in place, nothing is created per frame.
    private sealed class LayerShape
    {
        private readonly ShapeLayer _layer;
        private readonly Vector2[] _points;
        private readonly PathFigure _figure = new() { IsClosed = true };
        private readonly BezierSegment[] _segments;
        private readonly RotateTransform _rotation;

        public LayerShape(ShapeLayer layer)
        {
            _layer = layer;
            _points = new Vector2[1 + (3 * layer.VertexCount)];
            _segments = [.. Enumerable.Range(0, layer.VertexCount).Select(_ => new BezierSegment())];
            _rotation = new RotateTransform { CenterX = layer.Center.X, CenterY = layer.Center.Y };

            foreach (var segment in _segments)
            {
                _figure.Segments.Add(segment);
            }

            var color = Windows.UI.Color.FromArgb(0xFF, (byte)(layer.Color >> 16), (byte)(layer.Color >> 8), (byte)layer.Color);
            Path = new Path { Data = new PathGeometry { Figures = { _figure } }, Fill = new SolidColorBrush(color), RenderTransform = _rotation };
        }

        public Path Path { get; }

        public void Draw(double frame)
        {
            if (frame < _layer.FirstFrame)
            {
                Path.Visibility = Visibility.Collapsed;
                return;
            }

            Path.Visibility = Visibility.Visible;
            _layer.OutlineAt(frame, _points);
            _rotation.Angle = _layer.RotationAt(frame);
            _figure.StartPoint = ToPoint(_points[0]);

            for (var i = 0; i < _segments.Length; i++)
            {
                _segments[i].Point1 = ToPoint(_points[(i * 3) + 1]);
                _segments[i].Point2 = ToPoint(_points[(i * 3) + 2]);
                _segments[i].Point3 = ToPoint(_points[(i * 3) + 3]);
            }
        }

        private static Point ToPoint(Vector2 point) => new(point.X, point.Y);
    }

    // Decoration to a screen reader, unless it stands for a progress ring.
    private sealed partial class LogoAnimationPeer(LogoAnimation owner) : FrameworkElementAutomationPeer(owner)
    {
        private readonly LogoAnimation _owner = owner;

        protected override AutomationControlType GetAutomationControlTypeCore() => _owner.IsWaiting ? AutomationControlType.ProgressBar : AutomationControlType.Image;

        protected override string GetClassNameCore() => nameof(LogoAnimation);

        protected override bool IsControlElementCore() => _owner.IsWaiting;

        protected override bool IsContentElementCore() => _owner.IsWaiting;
    }
}
