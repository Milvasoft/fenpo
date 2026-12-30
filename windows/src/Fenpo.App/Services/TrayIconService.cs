using System.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Fenpo.App.ViewModels;
using H.NotifyIcon;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Controls;

namespace Fenpo.App.Services;

/// <summary>
/// Fenpo's icon in the notification area: left click opens the tray panel, the context menu opens the main window or
/// quits, the tooltip shows the phone summary.
/// </summary>
public sealed class TrayIconService(TrayViewModel viewModel, LocalizationService localization, ILogger<TrayIconService> logger) : IDisposable
{
    private readonly TrayViewModel _viewModel = viewModel;
    private readonly LocalizationService _localization = localization;
    private readonly ILogger<TrayIconService> _logger = logger;
    private DispatcherQueueTimer? _retry;
    private TaskbarIcon? _icon;
    private System.Drawing.Icon? _connected;
    private System.Drawing.Icon? _apart;

    /// <summary>
    /// Raised on a left click on the icon.
    /// </summary>
    public event EventHandler? PanelRequested;

    /// <summary>
    /// Raised when the user picks "Open Fenpo".
    /// </summary>
    public event EventHandler? OpenRequested;

    /// <summary>
    /// Raised when the user picks "Quit".
    /// </summary>
    public event EventHandler? QuitRequested;

    /// <summary>
    /// Creates the icon. Call once on the UI thread.
    /// </summary>
    public void Create()
    {
        var menu = new MenuFlyout();
        menu.Items.Add(new MenuFlyoutItem { Text = _localization.GetString("Tray_MenuOpen"), Command = new RelayCommand(() => OpenRequested?.Invoke(this, EventArgs.Empty)) });
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(new MenuFlyoutItem { Text = _localization.GetString("Tray_MenuQuit"), Command = new RelayCommand(() => QuitRequested?.Invoke(this, EventArgs.Empty)) });

        var file = Path.Combine(AppContext.BaseDirectory, "Assets", "Fenpo.ico");
        _connected = new System.Drawing.Icon(file);
        _apart = Faded(file);
        _icon = new TaskbarIcon
        {
            Icon = Current(),
            ToolTipText = _viewModel.ToolTip,
            NoLeftClickDelay = true,
            LeftClickCommand = new RelayCommand(() => PanelRequested?.Invoke(this, EventArgs.Empty)),
            ContextFlyout = menu,
        };

        if (!TryShow())
        {
            _retry = DispatcherQueue.GetForCurrentThread().CreateTimer();
            _retry.Interval = TimeSpan.FromSeconds(2);
            _retry.Tick += (sender, e) =>
            {
                if (TryShow())
                {
                    sender.Stop();
                }
            };
            _retry.Start();
        }

        _viewModel.PropertyChanged += OnViewModelChanged;
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        _viewModel.PropertyChanged -= OnViewModelChanged;
        _retry?.Stop();
        _icon?.Dispose();
        _icon = null;
    }

    // A copy each time: the control disposes the icon it had when it gets another one, so the second time the phone
    // connected there was nothing left to show, and Fenpo closed (30 December).
    private System.Drawing.Icon? Current() => (_viewModel.IsConnected ? _connected : _apart)?.Clone() as System.Drawing.Icon;

    // The same icon at 40 % while no phone is connected: readable on a light and on a dark taskbar, and not by colour
    // alone (the tooltip says it too).
    private static System.Drawing.Icon Faded(string file)
    {
        using var full = new System.Drawing.Icon(file, 32, 32);
        using var source = full.ToBitmap();
        using var faded = new System.Drawing.Bitmap(source.Width, source.Height, System.Drawing.Imaging.PixelFormat.Format32bppArgb);

        using (var graphics = System.Drawing.Graphics.FromImage(faded))
        using (var attributes = new System.Drawing.Imaging.ImageAttributes())
        {
            attributes.SetColorMatrix(new System.Drawing.Imaging.ColorMatrix { Matrix33 = 0.4f });
            graphics.DrawImage(source, new System.Drawing.Rectangle(0, 0, source.Width, source.Height), 0, 0, source.Width, source.Height, System.Drawing.GraphicsUnit.Pixel, attributes);
        }

        // One handle for as long as Fenpo runs.
        return System.Drawing.Icon.FromHandle(faded.GetHicon());
    }

    // Started with Windows, Fenpo can be up before the taskbar; Windows then refuses the icon (crash of 4 December).
    private bool TryShow()
    {
        try
        {
            _icon?.ForceCreate(enablesEfficiencyMode: false);
            return true;
        }
        catch (InvalidOperationException exception)
        {
            _logger.LogInformation("The taskbar does not take the icon yet: {Reason}", exception.Message);
            return false;
        }
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(TrayViewModel.ToolTip) && _icon is not null)
        {
            _icon.ToolTipText = _viewModel.ToolTip;
        }

        if (e.PropertyName == nameof(TrayViewModel.IsConnected) && _icon is not null)
        {
            _icon.Icon = Current();
        }
    }
}
