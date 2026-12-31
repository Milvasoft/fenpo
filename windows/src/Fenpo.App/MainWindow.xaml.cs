using Fenpo.App.Helpers;
using Fenpo.App.Services;
using Fenpo.App.ViewModels;
using Fenpo.App.Views;
using Fenpo.Core.Search;
using Fenpo.Core.Settings;
using Fenpo.Protocol.V1;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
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
        ["Control"] = typeof(ControlPage),
        ["Computers"] = typeof(ComputersPage),
        ["Notes"] = typeof(NotesPage),
        ["Activity"] = typeof(ActivityPage),
        ["Settings"] = typeof(SettingsPage),
    };

    // The parts of a page come in by themselves (FenpoPageStyle).
    private static readonly SuppressNavigationTransitionInfo _pageTransition = new();

    private readonly SearchService _search;
    private readonly ISettingsStore _settings;
    private bool _exiting;
    private Tour? _tour;

    /// <summary>
    /// Initializes a new instance of the <see cref="MainWindow"/> class.
    /// </summary>
    /// <param name="themeService">Applies the Theme setting to this window.</param>
    /// <param name="settings">Settings store (first-run wizard).</param>
    /// <param name="search">What the search box finds.</param>
    /// <param name="phone">The phone at the top of the menu.</param>
    public MainWindow(ThemeService themeService, ISettingsStore settings, SearchService search, PhoneCardViewModel phone)
    {
        Phone = phone;
        _search = search;
        _settings = settings;
        InitializeComponent();

        // A window fills its bindings when it is first activated; this one can show before that.
        Bindings.Update();

        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Tall;
        AppWindow.SetIcon("Assets/Fenpo.ico");
        AppWindow.Resize(new Windows.Graphics.SizeInt32(Scale(1080), Scale(720)));

        themeService.Register(this);
        AppWindow.Closing += OnClosing;
        Navigation.SelectedItem = Navigation.MenuItems[0];
        Arrange();
        settings.Changed += (sender, current) => DispatcherQueue.Post(Arrange);

        if (!settings.Current.SetupCompleted)
        {
            ShowPairing();
        }
    }

    /// <summary>
    /// Gets the phone at the top of the menu.
    /// </summary>
    public PhoneCardViewModel Phone { get; }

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
    /// Walks through the parts of Fenpo.
    /// </summary>
    public void StartTour()
    {
        _tour ??= new Tour(TourTip, Navigation, Navigate, App.GetService<LocalizationService>());
        _tour.Start();
    }

    private void OnTourNext(TeachingTip sender, object args) => _tour?.Next();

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
            ContentFrame.Navigate(typeof(ConnectionPage), null, _pageTransition);
            return;
        }

        // A part that is off has no page; its switch is what helps now.
        if (Enum.TryParse<AppPart>(tag, out var part) && !_settings.Current.IsOn(part))
        {
            Navigate("Settings");
            (ContentFrame.Content as SettingsPage)?.Reveal(App.GetService<LocalizationService>().GetString("Layout_Menu/Text"));
            return;
        }

        var item = Navigation.MenuItems.Concat(Navigation.FooterMenuItems).OfType<NavigationViewItem>().FirstOrDefault(i => (string)i.Tag == tag);

        if (item is not null)
        {
            Navigation.SelectedItem = item;
        }
    }

    // The menu in the user's order; the overview stays first. Only entries that are out of place move.
    private void Arrange()
    {
        var parts = Arrangement.Of<AppPart>(_settings.Current.MenuParts);
        var selected = Navigation.SelectedItem;

        for (var i = 0; i < parts.Count; i++)
        {
            var item = Navigation.MenuItems.OfType<NavigationViewItem>().First(m => (string)m.Tag == parts[i].Id);
            item.Visibility = parts[i].Shown ? Visibility.Visible : Visibility.Collapsed;

            if (!ReferenceEquals(Navigation.MenuItems[i + 1], item))
            {
                Navigation.MenuItems.Remove(item);
                Navigation.MenuItems.Insert(i + 1, item);
            }
        }

        if (!ReferenceEquals(Navigation.SelectedItem, selected))
        {
            Navigation.SelectedItem = selected;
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
        viewModel.Closed += (_, _) => DispatcherQueue.Post(() =>
        {
            viewModel.Dispose();
            PairingHost.Content = null;
            PairingHost.Visibility = Visibility.Collapsed;
            Navigation.Visibility = Visibility.Visible;
        });
        PairingHost.Content = new PairingView(viewModel);
        PairingHost.Visibility = Visibility.Visible;

        // The wizard stands on the window's own background.
        Navigation.Visibility = Visibility.Collapsed;
    }

    private void OnSelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (args.SelectedItem is NavigationViewItem { Tag: string tag } && _pages.TryGetValue(tag, out var page) && ContentFrame.CurrentSourcePageType != page)
        {
            ContentFrame.Navigate(page, null, _pageTransition);
        }
    }

    // With several devices the card lets the user pick whose details the pages show, wherever they are.
    private void OnPhoneCardClick(object sender, RoutedEventArgs e)
    {
        if (!App.GetService<DevicesViewModel>().HasMany)
        {
            Navigate("Home");
            return;
        }

        var devices = new Controls.DeviceStrip { Vertical = true, CanAdd = true, Width = 264 };
        var flyout = new Flyout { Content = devices, Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.BottomEdgeAlignedLeft };
        devices.Picked += (_, _) => flyout.Hide();
        flyout.ShowAt(PhoneCard);
    }

    private void OnSearchInvoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args) => args.Handled = SearchBox.Focus(FocusState.Keyboard);

    private void OnSearchFocused(object sender, RoutedEventArgs e) => _ = _search.PrepareAsync();

    private void OnSearchTextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (args.Reason == AutoSuggestionBoxTextChangeReason.UserInput)
        {
            ShowResults(sender.Text);
        }
    }

    private void ShowResults(string query)
    {
        var rows = _search.Find(query).Select(item => new SearchRowViewModel(item)).ToList();

        if (rows.Count == 0 && query.Trim().Length > 0)
        {
            rows.Add(SearchRowViewModel.Nothing(App.GetService<LocalizationService>().GetString("Search_Nothing")));
        }

        SearchBox.ItemsSource = rows;
    }

    private void OnSearchSubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
    {
        // Enter without a choice opens the best result.
        var chosen = args.ChosenSuggestion is SearchRowViewModel row ? row.Item : _search.Find(args.QueryText).FirstOrDefault();

        if (chosen is { } item)
        {
            sender.Text = string.Empty;
            sender.ItemsSource = null;
            _ = OpenAsync(item);
        }
    }

    /// <summary>
    /// Does what a button of the home page's shortcuts stands for.
    /// </summary>
    /// <param name="shortcut">Shortcut; one that switches something opens the page it is on.</param>
    /// <returns>A task that completes when it is done.</returns>
    public Task OpenAsync(Shortcut shortcut) => shortcut switch
    {
        Shortcut.Photo => OpenAsync(new SearchItem(SearchGroup.Action, string.Empty, Target: SearchService.Photo)),
        Shortcut.Scan => OpenAsync(new SearchItem(SearchGroup.Action, string.Empty, Target: SearchService.Document)),
        Shortcut.PhonePage => OpenPageDialog.ShowAsync(ContentFrame),
        Shortcut.Share => OpenAsync(new SearchItem(SearchGroup.Action, string.Empty, Target: SearchService.Share)),
        _ => OpenAsync(new SearchItem(SearchGroup.Page, string.Empty, Target: Arrangement.PartOf(shortcut).ToString())),
    };

    private async Task OpenAsync(SearchItem item)
    {
        switch (item.Group)
        {
            case SearchGroup.Page:
                Navigate(item.Target);
                break;
            case SearchGroup.Action when item.Target == SearchService.Ring:
                await App.GetService<PhoneActions>().RingAsync();
                break;
            case SearchGroup.Action when item.Target is SearchService.Photo or SearchService.Document:
                Navigate("Files");
                await App.GetService<PhoneCaptureService>().TakeAsync(item.Target == SearchService.Photo ? CaptureKind.Photo : CaptureKind.Document);
                break;
            case SearchGroup.Action when item.Target == SearchService.SendFile:
                await SendFilesAsync();
                break;
            case SearchGroup.Action when item.Target == SearchService.Share:
                Navigate("Files");

                if (ContentFrame.Content is FilesPage files)
                {
                    await files.ShareAsync([]);
                }

                break;
            case SearchGroup.Action when item.Target == SearchService.PhonePage:
                await OpenPageDialog.ShowAsync(ContentFrame);
                break;
            case SearchGroup.Action when item.Target == SearchService.Tour:
                StartTour();
                break;
            case SearchGroup.Action:
                Navigate(item.Target);
                break;
            case SearchGroup.Setting:
                Navigate("Settings");
                (ContentFrame.Content as SettingsPage)?.Reveal(item.Title);
                break;
            case SearchGroup.Person or SearchGroup.Message:
                Navigate("Messages");

                if (ContentFrame.Content is MessagesPage messages)
                {
                    await messages.OpenAsync(item.Title, item.Target);
                }

                break;
            case SearchGroup.Notification when item.Target == SearchService.History:
                Navigate("Notifications");
                (ContentFrame.Content as NotificationsPage)?.ShowHistory();
                break;
            default:
                Navigate(item.Group switch
                {
                    SearchGroup.File => "Files",
                    SearchGroup.Call => "Calls",
                    SearchGroup.Clipboard => "Clipboard",
                    _ => "Notifications",
                });
                break;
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
