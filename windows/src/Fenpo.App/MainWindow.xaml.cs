using Fenpo.App.Services;
using Fenpo.App.ViewModels;
using Fenpo.App.Views;
using Fenpo.Core.Settings;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Animation;

namespace Fenpo.App;

/// <summary>
/// Main window: custom title bar, Mica, navigation between the Fenpo pages.
/// </summary>
public sealed partial class MainWindow : Window
{
    private static readonly Dictionary<string, Type> _pages = new()
    {
        ["Home"] = typeof(HomePage),
        ["Notifications"] = typeof(NotificationsPage),
        ["Messages"] = typeof(MessagesPage),
        ["Calls"] = typeof(CallsPage),
        ["Files"] = typeof(FilesPage),
        ["Clipboard"] = typeof(ClipboardPage),
        ["Camera"] = typeof(CameraPage),
        ["Settings"] = typeof(SettingsPage),
    };

    private bool _exiting;

    /// <summary>
    /// Initializes a new instance of the <see cref="MainWindow"/> class.
    /// </summary>
    /// <param name="themeService">Applies the Theme setting to this window.</param>
    /// <param name="settings">Settings store (first-run wizard).</param>
    public MainWindow(ThemeService themeService, ISettingsStore settings)
    {
        InitializeComponent();

        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Tall;
        AppWindow.SetIcon("Assets/Fenpo.ico");
        AppWindow.Resize(new Windows.Graphics.SizeInt32(Scale(1080), Scale(720)));

        themeService.Register(this);
        AppWindow.Closing += OnClosing;
        Navigation.SelectedItem = Navigation.MenuItems[0];

        if (!settings.Current.SetupCompleted)
        {
            ShowPairing();
        }
    }

    /// <summary>
    /// Closes the window for good (the close button only hides it to the tray).
    /// </summary>
    public void CloseForExit()
    {
        _exiting = true;
        Close();
    }

    /// <summary>
    /// Opens the Files page and lets the user pick files to send to the phone.
    /// </summary>
    /// <returns>A task that completes when the offer went out or the picker was closed.</returns>
    public async Task SendFilesAsync()
    {
        Navigate("Files");

        if (ContentFrame.Content is Views.FilesPage page)
        {
            await page.PickAndSendAsync();
        }
    }

    /// <summary>
    /// Shows the pairing wizard over the content until it is finished or postponed.
    /// </summary>
    public void ShowPairing() => ShowPairing(viewModel => { });

    /// <summary>
    /// Shows the pairing wizard at the QR code, for features that need Fenpo on the phone.
    /// </summary>
    public void ShowAppPairing() => ShowPairing(viewModel => viewModel.StartWithApp());

    /// <summary>
    /// Shows the pairing wizard where a broken iPhone pairing is made again.
    /// </summary>
    public void ShowRepair() => ShowPairing(viewModel => viewModel.StartRepair());

    /// <summary>
    /// Shows the page registered under <paramref name="tag"/> and selects its menu item.
    /// </summary>
    /// <param name="tag">Page tag, e.g. "Notifications"; "Pairing" and "AppPairing" open the pairing screens.</param>
    public void Navigate(string tag)
    {
        if (tag == "Pairing")
        {
            ShowPairing();
            return;
        }

        if (tag == "AppPairing")
        {
            ShowAppPairing();
            return;
        }

        // The connection check has no place in the menu; it opens from the settings and the home page.
        if (tag == "Connection")
        {
            Navigation.SelectedItem = null;
            ContentFrame.Navigate(typeof(ConnectionPage), null, new EntranceNavigationTransitionInfo());
            return;
        }

        var item = Navigation.MenuItems.Concat(Navigation.FooterMenuItems).OfType<NavigationViewItem>().FirstOrDefault(i => (string)i.Tag == tag);

        if (item is not null)
        {
            Navigation.SelectedItem = item;
        }
    }

    private void ShowPairing(Action<PairingViewModel> start)
    {
        if (PairingHost.Content is PairingView open)
        {
            start(open.ViewModel);
            return;
        }

        var viewModel = App.GetService<PairingViewModel>();
        start(viewModel);
        viewModel.Closed += (_, _) => DispatcherQueue.TryEnqueue(() =>
        {
            viewModel.Dispose();
            PairingHost.Content = null;
            PairingHost.Visibility = Visibility.Collapsed;
        });
        PairingHost.Content = new PairingView(viewModel);
        PairingHost.Visibility = Visibility.Visible;
    }

    private void OnSelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (args.SelectedItem is NavigationViewItem { Tag: string tag } && _pages.TryGetValue(tag, out var page) && ContentFrame.CurrentSourcePageType != page)
        {
            ContentFrame.Navigate(page, null, new EntranceNavigationTransitionInfo());
        }
    }

    private void OnClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (!_exiting)
        {
            args.Cancel = true;
            sender.Hide();
        }
    }

    private int Scale(int pixels) => (int)(pixels * (Content?.XamlRoot?.RasterizationScale ?? GetDpiScale()));

    private double GetDpiScale() => NativeMethods.GetDpiForWindow(WinRT.Interop.WindowNative.GetWindowHandle(this)) / 96.0;
}
