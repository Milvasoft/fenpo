using System.Security.Cryptography;
using Fenpo.App.Helpers;
using Fenpo.App.Services;
using Fenpo.App.ViewModels;
using Fenpo.Bluetooth;
using Fenpo.Bluetooth.Ams;
using Fenpo.Bluetooth.Ancs;
using Fenpo.Core.Api;
using Fenpo.Core.Channel;
using Fenpo.Core.Media;
using Fenpo.Core.Network;
using Fenpo.Core.Notifications;
using Fenpo.Core.Pairing;
using Fenpo.Core.Settings;
using Fenpo.Core.Transfers;
using Fenpo.Transport;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;
using Serilog;
using Windows.Storage;

namespace Fenpo.App;

/// <summary>
/// Application entry: builds the generic host (services, logging, settings), puts Fenpo in the notification area and
/// shows the main window. Closing the window keeps Fenpo running in the tray; "Quit" in the tray menu ends it.
/// </summary>
public partial class App : Application
{
    private static readonly byte[] _keyEntropy = "fenpo-ble-channel-key"u8.ToArray();
    private readonly IHost _host;
    private readonly string _crashLog;
    private MainWindow? _window;
    private TrayWindow? _trayWindow;
    private DropWindow? _dropWindow;
    private TrayIconService? _trayIcon;
    private bool _quitting;
    private ScreenMirrorWindow? _mirrorWindow;
    private readonly Dictionary<string, PeerScreenWindow> _peerWindows = [];

    /// <summary>
    /// Initializes a new instance of the <see cref="App"/> class.
    /// </summary>
    public App()
    {
        var localFolder = ApplicationData.Current.LocalFolder.Path;
        var settings = new JsonSettingsStore(Path.Combine(localFolder, "settings.json"));

        if (settings.Current.PcId is null)
        {
            settings.Update(s => s with { PcId = Guid.NewGuid().ToString() });
        }

        if (settings.Current.FirstVersion is null)
        {
            var version = Windows.ApplicationModel.Package.Current.Id.Version;
            settings.Update(s => s with { FirstVersion = $"{version.Major}.{version.Minor}.{version.Build}", FirstRunAt = DateTimeOffset.Now, NewsSeen = s.SetupCompleted ? s.NewsSeen : WhatsNew.Edition });
        }

        // Resources load with the first XAML, so the language override has to come before InitializeComponent.
        LocalizationService.ApplyAtStartup(settings.Current.Language);
        _crashLog = Path.Combine(localFolder, "crash.log");

        try
        {
            InitializeComponent();
        }
        catch (Exception exception)
        {
            WriteCrash("InitializeComponent failed", exception);
            throw;
        }

        _host = Host.CreateDefaultBuilder()
            .UseSerilog((_, configuration) => configuration
                .MinimumLevel.Information()
                .WriteTo.File(Path.Combine(localFolder, "logs", "fenpo-.log"), rollingInterval: RollingInterval.Day, retainedFileCountLimit: 14))
            .ConfigureServices(services => services
                .AddSingleton<ISettingsStore>(settings)
                .AddSingleton<ThemeService>()
                .AddSingleton<LocalizationService>()

                // Before the channels start, so no Hello from a phone goes unseen.
                .AddSingleton<PhoneChannel>()
                .AddHostedService(sp => sp.GetRequiredService<PhoneChannel>())
                .AddFenpoBluetooth()

                // The iPhone (ANCS, AMS) and an Android phone (Fenpo channel) behind one notification and media source.
                .AddSingleton<AndroidNotificationSource>()
                .AddHostedService(sp => sp.GetRequiredService<AndroidNotificationSource>())
                .AddSingleton<AndroidMediaSource>()
                .AddHostedService(sp => sp.GetRequiredService<AndroidMediaSource>())
                .AddSingleton<INotificationSource>(sp => new CombinedNotificationSource([("i:", sp.GetRequiredService<AncsClient>()), ("a:", sp.GetRequiredService<AndroidNotificationSource>())]))
                .AddSingleton(sp => new CombinedMediaSource([sp.GetRequiredService<AmsClient>(), sp.GetRequiredService<AndroidMediaSource>()]))
                .AddSingleton<IMediaSource>(sp => sp.GetRequiredService<CombinedMediaSource>())
                .AddSingleton<FenpoMessageSource>()
                .AddHostedService(sp => sp.GetRequiredService<FenpoMessageSource>())
                .AddSingleton<Fenpo.Core.Messages.IMessageSource>(sp => new Fenpo.Core.Messages.CombinedMessageSource([sp.GetRequiredService<Fenpo.Bluetooth.Map.MapMessageSource>(), sp.GetRequiredService<FenpoMessageSource>()]))
                .AddHostedService<ActivePhoneSync>()
                .AddHostedService<PcMediaShare>()
                .AddSingleton<PcNotificationForwarder>()
                .AddHostedService<SharedFolderService>()
                .AddSingleton<PhotoLibraryService>()
                .AddSingleton<PhoneFolderService>()
                .AddSingleton<PhoneCaptureService>()
                .AddHostedService(sp => sp.GetRequiredService<PhoneCaptureService>())
                .AddSingleton<HotspotService>()
                .AddHostedService(sp => sp.GetRequiredService<HotspotService>())
                .AddHostedService(sp => sp.GetRequiredService<PhotoLibraryService>())
                .AddSingleton<Fenpo.Transport.LocalSend.LocalSendServer>()
                .AddHostedService<LocalSendBridge>()
                .AddHostedService(sp => sp.GetRequiredService<PcNotificationForwarder>())
                .AddSingleton<PcInputService>()
                .AddHostedService(sp => sp.GetRequiredService<PcInputService>())
                .AddSingleton<NotificationStore>()
                .AddSingleton<AppIconService>()
                .AddSingleton<PrivateStorage>()
                .AddSingleton(sp => new NotificationHistory(sp.GetRequiredService<PrivateStorage>().Open<List<PastNotification>>("notification-history"), TimeProvider.System))
                .AddSingleton<MessageContacts>()
                .AddSingleton(settings)
                .AddSingleton(sp => new JsonPairedAppDevices(
                    Path.Combine(localFolder, "paired-apps.json"),
                    key => ProtectedData.Protect(key, _keyEntropy, DataProtectionScope.CurrentUser),
                    key => ProtectedData.Unprotect(key, _keyEntropy, DataProtectionScope.CurrentUser),
                    sp.GetRequiredService<ILogger<JsonPairedAppDevices>>()))
                .AddSingleton<IPairedAppDevices>(sp => sp.GetRequiredService<JsonPairedAppDevices>())
                .AddSingleton<IBleCounters>(sp => new JsonBleCounters(
                    Path.Combine(localFolder, "ble-counters.json"),
                    () => sp.GetRequiredService<IPairedAppDevices>().All.Count > 0,
                    sp.GetRequiredService<ILogger<JsonBleCounters>>()))
                .AddSingleton(sp => PcCertificate.LoadOrCreate(Path.Combine(localFolder, "pc-certificate.pfx"), Environment.MachineName))
                .AddSingleton(new PairingTokens())
                .AddSingleton<ConnectionSwitch>()
                .AddSingleton(new WaitingFiles(Path.Combine(localFolder, "waiting-files.json")))
                .AddSingleton<FileTransferService>()
                .AddHostedService(sp => sp.GetRequiredService<FileTransferService>())
                .AddSingleton<ScreenMirrorService>()
                .AddHostedService(sp => sp.GetRequiredService<ScreenMirrorService>())
                .AddSingleton<SoundService>()
                .AddHostedService(sp => sp.GetRequiredService<SoundService>())
                .AddSingleton<ScreenPermission>()
                .AddSingleton<SystemWindowsService>()
                .AddHostedService(sp => sp.GetRequiredService<SystemWindowsService>())
                .AddSingleton<PcScreenService>()
                .AddHostedService(sp => sp.GetRequiredService<PcScreenService>())
                .AddHostedService<PcLoadService>()
                .AddSingleton(sp => new Fenpo.Core.Chats.ChatBook(sp.GetRequiredService<PrivateStorage>().Open<List<Fenpo.Core.Chats.Chat>>("chats"), TimeProvider.System))
                .AddSingleton<DropWindow>()
                .AddSingleton<ThrownPhotos>()
                .AddSingleton<FolderSyncService>()
                .AddHostedService(sp => sp.GetRequiredService<FolderSyncService>())
                .AddTransient<FolderSyncViewModel>()
                .AddSingleton<ChatService>()
                .AddSingleton<Fenpo.Transport.Share.ShareServer>()
                .AddTransient<ShareViewModel>()
                .AddHostedService(sp => sp.GetRequiredService<ChatService>())
                .AddTransient<ChatsViewModel>()
                .AddSingleton<NotesService>()
                .AddHostedService(sp => sp.GetRequiredService<NotesService>())
                .AddSingleton<PhoneSettingsService>()
                .AddHostedService(sp => sp.GetRequiredService<PhoneSettingsService>())
                .AddSingleton<OpenPageService>()
                .AddHostedService(sp => sp.GetRequiredService<OpenPageService>())
                .AddSingleton<DeviceLayoutService>()
                .AddHostedService(sp => sp.GetRequiredService<DeviceLayoutService>())
                .AddSingleton<PhonePointerService>()
                .AddHostedService(sp => sp.GetRequiredService<PhonePointerService>())
                .AddSingleton(sp => new Fenpo.Core.Peers.PairedPcs(Path.Combine(localFolder, "paired-pcs.json"), sp.GetRequiredService<ILogger<Fenpo.Core.Peers.PairedPcs>>()))
                .AddSingleton<Fenpo.Transport.Peers.PeerLink>()
                .AddSingleton<PeerService>()
                .AddSingleton<PeerInputService>()
                .AddSingleton<PeerScreenService>()
                .AddTransient<ComputersViewModel>()
                .AddTransient<DeviceLayoutViewModel>()
                .AddSingleton<CameraService>()
                .AddHostedService(sp => sp.GetRequiredService<CameraService>())
                .AddSingleton<Fenpo.Bluetooth.Hid.HidPeripheral>()
                .AddSingleton<PhoneControlService>()
                .AddHostedService(sp => sp.GetRequiredService<PhoneControlService>())
                .AddSingleton<VirtualCameraService>()
                .AddHostedService(sp => sp.GetRequiredService<VirtualCameraService>())
                .AddHostedService<MediaStreamRouter>()
                .AddSingleton<ControlServer>()
                .AddSingleton(_ => new LanWatcher())
                .AddHostedService<TransportHostedService>()
                .AddHostedService(sp => sp.GetRequiredService<PeerService>())
                .AddHostedService(sp => sp.GetRequiredService<PeerInputService>())
                .AddHostedService(sp => sp.GetRequiredService<PeerScreenService>())
                .AddHostedService<WakeService>()
                .AddSingleton<ConnectionCheckService>()
                .AddHostedService(sp => sp.GetRequiredService<ConnectionCheckService>())
                .AddSingleton<PhoneActions>()
                .AddSingleton<SearchService>()
                .AddHostedService(sp => sp.GetRequiredService<PhoneActions>())
                .AddSingleton<ClipboardSync>()
                .AddHostedService(sp => sp.GetRequiredService<ClipboardSync>())
                .AddSingleton(new PcIdentity(settings.Current.PcId!, PcIdentity.NameLikeBluetooth(System.Net.Dns.GetHostName(), Environment.MachineName), typeof(App).Assembly.GetName().Version?.ToString(3) ?? "0.1.0", $"Windows {Environment.OSVersion.Version}", string.Empty))
                .AddSingleton<SentMessages>()
                .AddSingleton<NotificationRouter>()
                .AddHostedService(sp => sp.GetRequiredService<NotificationRouter>())
                .AddHostedService<PhoneAlerts>()
                .AddSingleton(sp => new Fenpo.Core.Activity.ActivityLog(sp.GetRequiredService<PrivateStorage>().Open<List<Fenpo.Core.Activity.ActivityEntry>>("activity"), TimeProvider.System))
                .AddHostedService<ActivityService>()
                .AddSingleton<PcCommandService>()
                .AddHostedService(sp => sp.GetRequiredService<PcCommandService>())
                .AddSingleton<WakeTargetService>()
                .AddSingleton<IWakeTargets>(sp => sp.GetRequiredService<WakeTargetService>())
                .AddHostedService(sp =>
                {
                    var wake = sp.GetRequiredService<WakeTargetService>();
                    wake.Follow(sp.GetRequiredService<PhoneChannel>());
                    return wake;
                })
                .AddSingleton<CaptureGuard>()
                .AddSingleton<WindowWatchdog>()
                .AddHostedService<MediaBridge>()
                .AddSingleton<Fenpo.Core.Api.IApiPhone, ApiPhone>()
                .AddHostedService<LocalApiServer>()
                .AddSingleton<IphoneScreenService>()
                .AddHostedService(sp => sp.GetRequiredService<IphoneScreenService>())
                .AddSingleton<DriverSetup>()
                .AddSingleton<ExtraScreenService>()
                .AddHostedService(sp => sp.GetRequiredService<ExtraScreenService>())
                .AddSingleton<PadService>()
                .AddHostedService(sp => sp.GetRequiredService<PadService>())
                .AddSingleton<PhoneMicService>()
                .AddHostedService(sp => sp.GetRequiredService<PhoneMicService>())
                .AddSingleton<CallSoundService>()
                .AddHostedService(sp => sp.GetRequiredService<CallSoundService>())
                .AddSingleton<CallService>()
                .AddHostedService(sp => sp.GetRequiredService<CallService>())
                .AddSingleton<ProximityLockService>()
                .AddHostedService(sp => sp.GetRequiredService<ProximityLockService>())
                .AddSingleton<DevicesViewModel>()
                .AddSingleton<PhoneCardViewModel>()
                .AddSingleton<MainWindow>()
                .AddSingleton<TrayViewModel>()
                .AddSingleton<TrayWindow>()
                .AddSingleton<TrayIconService>()
                .AddTransient<HomeViewModel>()
                .AddTransient<NotificationsViewModel>()
                .AddTransient<MessagesViewModel>()
                .AddTransient<CallsViewModel>()
                .AddTransient<AppFeatureViewModel>()
                .AddTransient<ClipboardViewModel>()
                .AddTransient<ControlViewModel>()
                .AddTransient<NotesViewModel>()
                .AddTransient<ActivityViewModel>()
                .AddTransient<FilesViewModel>()
                .AddTransient<SharingSettingsViewModel>()
                .AddTransient<NotificationSettingsViewModel>()
                .AddTransient<PcCommandsViewModel>()
                .AddTransient<PhotosViewModel>()
                .AddTransient<PhoneFoldersViewModel>()
                .AddTransient<CaptureViewModel>()
                .AddTransient<PairingViewModel>()
                .AddTransient<ConnectionCheckViewModel>()
                .AddTransient<ArrangementViewModel>()
                .AddTransient<ShortcutsViewModel>()
                .AddTransient<SettingsViewModel>())
            .Build();

        // Written straight to a file as well: a XAML failure can end the process before the logger flushes.
        UnhandledException += (_, args) =>
        {
            WriteCrash(args.Message, args.Exception);
            GetService<ILogger<App>>().LogError(args.Exception, "Unhandled exception: {Message}", args.Message);
        };
        NoteWindowErrors(GetService<ILogger<App>>());
    }

    /// <summary>
    /// Resolves a service from the application's host.
    /// </summary>
    /// <typeparam name="T">Service type.</typeparam>
    /// <returns>The service.</returns>
    public static T GetService<T>()
        where T : notnull => ((App)Current)._host.Services.GetRequiredService<T>();

    /// <inheritdoc/>
    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        try
        {
            await LaunchAsync();
        }
        catch (Exception exception)
        {
            WriteCrash("Launch failed", exception);
            throw;
        }
    }

    /// <summary>
    /// Raised on the UI thread when the main window comes back from the tray.
    /// </summary>
    public event EventHandler? MainWindowShown;

    /// <summary>
    /// Gets a value indicating whether the main window is open; closing it only hides it, and its page lives on.
    /// </summary>
    public bool IsMainWindowVisible => _window?.AppWindow.IsVisible == true;

    /// <summary>
    /// Shows the main window, optionally on a page.
    /// </summary>
    /// <param name="page">Page tag, or null to keep the current page.</param>
    public void ShowMainWindow(string? page = null)
    {
        if (_window is null)
        {
            return;
        }

        if (page is not null)
        {
            _window.Navigate(page);
        }

        if (_window.AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized } presenter)
        {
            presenter.Restore();
        }

        var wasHidden = !_window.AppWindow.IsVisible;
        _window.AppWindow.Show();
        _window.Activate();

        if (wasHidden)
        {
            MainWindowShown?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>
    /// Shows the phone's screen in its own window and asks the phone to start, or brings the open window forward.
    /// </summary>
    public void ShowScreenMirror() => ShowScreenMirror(askPhone: true);

    /// <summary>
    /// Shows the screen of another PC in its own window, or brings that window forward.
    /// </summary>
    /// <param name="deviceId">The PC.</param>
    /// <param name="name">Its name.</param>
    public void ShowPeerScreen(string deviceId, string name)
    {
        if (_peerWindows.TryGetValue(deviceId, out var open))
        {
            open.Activate();
            return;
        }

        var window = _peerWindows[deviceId] = new PeerScreenWindow(deviceId, name, GetService<PeerService>(), GetService<PeerScreenService>(), GetService<PeerInputService>(), GetService<ThemeService>(), GetService<LocalizationService>(), GetService<ILogger<PeerScreenWindow>>());
        window.Closed += (sender, e) => _peerWindows.Remove(deviceId);
        GetService<CaptureGuard>().Register(window);
        window.Start();
    }

    // askPhone false: the phone started the stream itself (an iPhone broadcast), so the window only shows it.
    private void ShowScreenMirror(bool askPhone)
    {
        if (_mirrorWindow is not null)
        {
            _mirrorWindow.Activate();
            return;
        }

        _mirrorWindow = new ScreenMirrorWindow(GetService<ScreenMirrorService>(), GetService<ThemeService>(), GetService<LocalizationService>(), GetService<ILogger<ScreenMirrorWindow>>());
        _mirrorWindow.Closed += (sender, e) => _mirrorWindow = null;
        GetService<CaptureGuard>().Register(_mirrorWindow);

        if (askPhone)
        {
            _mirrorWindow.Start();
        }
        else
        {
            _mirrorWindow.Show();
        }
    }

    /// <summary>
    /// Stops the services, removes the tray icon and ends the process.
    /// </summary>
    /// <returns>A task that completes when the services stopped.</returns>
    public async Task QuitAsync()
    {
        if (_quitting)
        {
            return;
        }

        _quitting = true;
        EndProcessAfter(TimeSpan.FromSeconds(10));
        GetService<WindowWatchdog>().Dispose();
        _trayIcon?.Dispose();
        await _host.StopAsync(TimeSpan.FromSeconds(3));
        _trayWindow?.Close();
        _window?.CloseForExit();
        EndProcessAfter(TimeSpan.FromSeconds(2));
        Exit();
    }

    // The window's loop was seen to go on after Exit. Such a process shows nothing, yet every new start is handed to it,
    // so Fenpo could not be opened again. A thread of its own, because the window's may be the one that hangs.
    private static void EndProcessAfter(TimeSpan patience) => new Thread(() =>
    {
        Thread.Sleep(patience);
        System.Diagnostics.Process.GetCurrentProcess().Kill();
    }) { IsBackground = true, Name = "Quit" }.Start();

    private async Task LaunchAsync()
    {
        await _host.StartAsync();
        GetService<ILogger<App>>().LogInformation("Fenpo {Version} started from {BaseDirectory}", typeof(App).Assembly.GetName().Version, AppContext.BaseDirectory);
        _window = GetService<MainWindow>();
        _trayWindow = GetService<TrayWindow>();
        var capture = GetService<CaptureGuard>();
        capture.Register(_window);
        capture.Register(_trayWindow);
        _trayWindow.OpenRequested += (sender, page) => ShowMainWindow(page);

        _ = Task.Run(() => DragCopies.DropOld(GetService<ILogger<App>>()));
        _trayIcon = GetService<TrayIconService>();
        _trayIcon.PanelRequested += (sender, e) => _trayWindow.Toggle();
        _trayIcon.OpenRequested += (sender, e) => ShowMainWindow();
        _trayIcon.QuitRequested += (sender, e) => _ = QuitAsync();
        _trayIcon.Create();

        // A second "fenpo" (Start menu, taskbar) is redirected here by Program.Main.
        var dispatcher = _window.DispatcherQueue;
        var calls = GetService<CallService>();
        calls.AttachUi(dispatcher);
        GetService<ClipboardSync>().AttachUi(dispatcher);
        GetService<ThrownPhotos>().AttachUi(dispatcher);
        GetService<PcInputService>().AttachUi(dispatcher);
        GetService<ScreenMirrorService>().StreamOpened += (sender, feed) => dispatcher.Post(() => ShowScreenMirror(askPhone: false));
        var control = GetService<PhoneControlService>();
        var banner = new ControlBannerWindow();

        // Nobody but Windows closes this one: an update or a shutdown asks Fenpo to end and kills it half a minute later,
        // which left its icon in the notification area each time (31 December).
        banner.Closed += (sender, e) => _ = QuitAsync();
        _dropWindow = GetService<DropWindow>();
        var pointer = GetService<PhonePointerService>();
        var screen = GetService<PcScreenService>();
        var peerInput = GetService<PeerInputService>();
        var peerScreen = GetService<PeerScreenService>();
        control.Changed += (sender, e) => dispatcher.Post(ShowBanner);
        pointer.Changed += (sender, e) => dispatcher.Post(ShowBanner);
        screen.Changed += (sender, e) => dispatcher.Post(ShowBanner);
        peerInput.Changed += (sender, e) => dispatcher.Post(ShowBanner);
        peerScreen.Changed += (sender, e) => dispatcher.Post(ShowBanner);
        AppInstance.GetCurrent().Activated += (sender, e) => dispatcher.Post(() =>
        {
            // A second "fenpo --send ..." (File Explorer's right-click command) arrives here from the new process.
            if (e.Data is Windows.ApplicationModel.Activation.ILaunchActivatedEventArgs launch && SendArguments(NativeMethods.SplitCommandLine(launch.Arguments)) is { Count: > 0 } paths)
            {
                SendFromExplorer(paths);
                return;
            }

            // Windows wakes the app that has the phone's calls when one comes; the island shows it.
            if (e.Data is not Windows.ApplicationModel.Activation.IPhoneCallActivatedEventArgs)
            {
                ShowMainWindow();
            }
        });
        GetService<NotificationRouter>().OpenRequested += (sender, page) => dispatcher.Post(() => ShowMainWindow(page));
        GetService<WindowWatchdog>().Watch(dispatcher, WinRT.Interop.WindowNative.GetWindowHandle(_window));

        // Somebody else sees or has what is the user's: said on top of everything for as long as it lasts.
        void ShowBanner()
        {
            var localization = GetService<LocalizationService>();
            var text = control.Active ? localization.GetString(control.PhoneConnected ? "Control_Active" : "Control_Connecting")
                : pointer.Active ? localization.GetString("Control_MouseOnPhone")
                : peerInput.With is { } with ? localization.Format("Peers_MouseThere", with)
                : null;
            var watched = text is null;

            if (watched && (screen.Viewer ?? peerScreen.Viewer) is { } viewer)
            {
                text = localization.Format("Control_Watching", viewer);
            }

            if (text is null)
            {
                banner.Hide();
            }
            else
            {
                banner.ShowText(text, watched);
            }
        }

        // Started again by the watchdog: say so once, and stay in the tray if that is where Fenpo was.
        if (HangRecord.Read(WindowWatchdog.RecordPath) is { } hang && hang.IsNews(DateTimeOffset.Now))
        {
            (hang with { Said = true }).Write(WindowWatchdog.RecordPath);
            GetService<WindowWatchdog>().SayRestarted(GetService<LocalizationService>());

            if (!hang.WasOpen)
            {
                return;
            }
        }

        // Started with Windows: stay in the tray. Started by a notification click: the router opens the right page.
        var started = AppInstance.GetCurrent().GetActivatedEventArgs();

        if (started.Kind is ExtendedActivationKind.StartupTask or ExtendedActivationKind.AppNotification || started.Data is Windows.ApplicationModel.Activation.IPhoneCallActivatedEventArgs)
        {
            return;
        }

        // "fenpo --page Settings" opens on a given page, "--page Tray" shows only the tray panel and "--page Island" a
        // sample call on the island (used by the screenshot checks in both themes and languages).
        var arguments = Environment.GetCommandLineArgs();
        var pageIndex = Array.IndexOf(arguments, "--page");
        var page = pageIndex >= 0 && pageIndex + 1 < arguments.Length ? arguments[pageIndex + 1] : null;

        if (page == "Tray")
        {
            _trayWindow.Toggle();
            return;
        }

        if (page == "Island")
        {
            calls.ShowSample();
            return;
        }

        if (SendArguments(arguments) is { Count: > 0 } sendPaths)
        {
            SendFromExplorer(sendPaths);
            return;
        }

        // "--sample" fills the Files and Clipboard lists for the same checks.
        if (arguments.Contains("--sample"))
        {
            GetService<FileTransferService>().ShowSamples();
            GetService<ClipboardSync>().ShowSamples();
        }

        ShowMainWindow(page);
    }

    // "--send <file> <file> ...": the files after the switch.
    private static List<string> SendArguments(IReadOnlyList<string> arguments)
    {
        var index = arguments.ToList().IndexOf("--send");
        return index < 0 ? [] : [.. arguments.Skip(index + 1).Where(argument => !argument.StartsWith("--", StringComparison.Ordinal))];
    }

    // The Files page shows the transfer and, when it cannot start, why.
    private void SendFromExplorer(IReadOnlyList<string> paths)
    {
        ShowMainWindow("Files");

        // Files are off: the settings opened at their switch instead.
        if (!GetService<ISettingsStore>().Current.IsOn(AppPart.Files))
        {
            return;
        }

        _ = GetService<FileTransferService>().SendAsync(paths);
    }

    // An error in work queued to the window's thread ends Fenpo without UnhandledException, and Windows' report does not
    // say where it came from. These two kinds are rare there, so each leaves its place in the log.
    private static void NoteWindowErrors(ILogger<App> logger)
    {
        var thread = Environment.CurrentManagedThreadId;
        var left = 20;
        var writing = false;

        AppDomain.CurrentDomain.FirstChanceException += (_, args) =>
        {
            if (Environment.CurrentManagedThreadId != thread || writing || left == 0 || args.Exception is not (ObjectDisposedException or System.Runtime.InteropServices.COMException))
            {
                return;
            }

            writing = true;
            left--;

            try
            {
                logger.LogWarning("{Kind} 0x{Code:X8} on the window's thread: {Message}{NewLine}{Stack}", args.Exception.GetType().Name, args.Exception.HResult, args.Exception.Message, Environment.NewLine, Environment.StackTrace);
            }
            finally
            {
                writing = false;
            }
        };
    }

    private void WriteCrash(string message, Exception exception) => File.AppendAllText(_crashLog, $"{DateTimeOffset.Now:O} {message}{Environment.NewLine}{exception}{Environment.NewLine}");
}
