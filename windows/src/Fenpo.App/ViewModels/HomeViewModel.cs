using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Fenpo.App.Helpers;
using Fenpo.App.Services;
using Fenpo.Core.Channel;
using Fenpo.Core.Devices;
using Fenpo.Core.Media;
using Fenpo.Core.Notifications;
using Fenpo.Core.Settings;
using Microsoft.UI.Dispatching;

namespace Fenpo.App.ViewModels;

/// <summary>
/// The overview: phone status, recent notifications, now playing, transfers.
/// </summary>
public sealed partial class HomeViewModel : ObservableObject, IDisposable
{
    private readonly IPhoneStatusSource _status;
    private readonly HotspotService _hotspot;
    private readonly ConnectionSwitch _connection;
    private readonly ISettingsStore _settings;
    private readonly NotificationStore _notifications;
    private readonly IMediaSource _media;
    private readonly AppIconService _icons;
    private readonly LocalizationService _localization;
    private readonly PhoneActions _actions;
    private readonly FileTransferService _transfers;
    private readonly ScreenMirrorService _mirror;
    private readonly DispatcherQueue _dispatcher = DispatcherQueue.GetForCurrentThread();
    private readonly DispatcherQueueTimer _clock;
    private readonly DispatcherQueueTimer _transfersRefresh;

    /// <summary>
    /// Initializes a new instance of the <see cref="HomeViewModel"/> class.
    /// </summary>
    /// <param name="status">Phone status.</param>
    /// <param name="notifications">Notification store.</param>
    /// <param name="media">Phone media player.</param>
    /// <param name="icons">App icons.</param>
    /// <param name="localization">Strings.</param>
    /// <param name="actions">Ring the phone.</param>
    /// <param name="transfers">File transfers (recent transfers card).</param>
    /// <param name="mirror">Screen mirroring (Android).</param>
    /// <param name="hotspot">The phone's hotspot.</param>
    /// <param name="settings">Settings (a connection put off).</param>
    /// <param name="connection">Whether the user wants to be connected.</param>
    /// <param name="devices">The paired phones and tablets.</param>
    public HomeViewModel(IPhoneStatusSource status, NotificationStore notifications, IMediaSource media, AppIconService icons, LocalizationService localization, PhoneActions actions, FileTransferService transfers, ScreenMirrorService mirror, HotspotService hotspot, ISettingsStore settings, ConnectionSwitch connection, DevicesViewModel devices)
    {
        Devices = devices;
        _connection = connection;
        _connection.Changed += OnConnectionSwitched;
        _settings = settings;
        _settings.Changed += OnSettingsChanged;
        _actions = actions;
        _hotspot = hotspot;
        _hotspot.Changed += OnHotspotChanged;
        _transfers = transfers;
        _mirror = mirror;

        // Progress arrives many times a second; the card follows twice a second.
        _transfersRefresh = _dispatcher.CreateTimer();
        _transfersRefresh.Interval = TimeSpan.FromMilliseconds(500);
        _transfersRefresh.IsRepeating = false;
        _transfersRefresh.OnTick(() => ApplyTransfers());
        _transfers.Changed += OnTransfersChanged;
        _status = status;
        _notifications = notifications;
        _media = media;
        _icons = icons;
        _localization = localization;

        _status.Changed += OnStatusChanged;
        _notifications.Changed += OnNotificationsChanged;
        _media.Changed += OnMediaChanged;
        Devices.PropertyChanged += OnDevicesChanged;

        _clock = _dispatcher.CreateTimer();
        _clock.Interval = TimeSpan.FromSeconds(1);
        _clock.OnTick(() => Tick());
        _clock.Start();

        Arranged = settings.Current;
        NewsOpen = WhatsNew.IsDue(settings.Current);
        ApplyStatus(_status.Current);
        ApplyHotspot();
        ApplyNotifications();
        ApplyMedia(_media.Current);
        ApplyTransfers();
        Tick();
    }

    /// <summary>Gets the paired phones and tablets.</summary>
    public DevicesViewModel Devices { get; }

    /// <summary>Gets a value indicating whether calls can come to the PC in this package; the Store's cannot (DECISIONS #80).</summary>
    public bool OffersCalls => CallSoundService.IsOffered;

    /// <summary>Gets the three newest notifications.</summary>
    public ObservableCollection<NotificationRowViewModel> RecentNotifications { get; } = [];

    /// <summary>Gets the three newest file transfers.</summary>
    public ObservableCollection<TransferRowViewModel> RecentTransfers { get; } = [];

    /// <summary>Gets or sets the settings the cards and buttons were last arranged by.</summary>
    [ObservableProperty]
    public partial AppSettings Arranged { get; set; }

    /// <summary>Gets or sets a value indicating whether there are no transfers yet.</summary>
    [ObservableProperty]
    public partial bool NoTransfers { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether a phone is paired.</summary>
    [ObservableProperty]
    public partial bool IsPaired { get; set; }

    /// <summary>Gets or sets a value indicating whether a paired phone is not connected, so the check is offered.</summary>
    [ObservableProperty]
    public partial bool IsAway { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the user ended the connection on purpose.
    /// </summary>
    [ObservableProperty]
    public partial bool IsOff { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether there is a connection the user can end.
    /// </summary>
    [ObservableProperty]
    public partial bool CanDisconnect { get; set; }

    /// <summary>Gets or sets a value indicating whether connecting a phone was put off and can be finished.</summary>
    [ObservableProperty]
    public partial bool SetupOpen { get; set; }

    /// <summary>Gets or sets a value indicating whether files can be sent; they wait while the phone is away.</summary>
    [ObservableProperty]
    public partial bool CanSendFiles { get; set; }

    /// <summary>Gets or sets a value indicating whether the card with the news of the last update shows.</summary>
    [ObservableProperty]
    public partial bool NewsOpen { get; set; }

    /// <summary>Gets or sets the connection caption ("Bağlı").</summary>
    [ObservableProperty]
    public partial string StatusText { get; set; } = string.Empty;

    /// <summary>Gets or sets the phone name.</summary>
    [ObservableProperty]
    public partial string DeviceName { get; set; } = string.Empty;

    /// <summary>Gets or sets the battery text ("%78").</summary>
    [ObservableProperty]
    public partial string BatteryText { get; set; } = "–";

    /// <summary>Gets or sets the battery fill width for the glyph (0..17).</summary>
    [ObservableProperty]
    public partial double BatteryFill { get; set; }

    /// <summary>Gets or sets the model and system of the phone; empty while unknown.</summary>
    [ObservableProperty]
    public partial string AboutText { get; set; } = string.Empty;

    /// <summary>Gets or sets how full the phone is ("86 of 128 GB used"); empty while unknown.</summary>
    [ObservableProperty]
    public partial string StorageText { get; set; } = string.Empty;

    /// <summary>Gets or sets how full it is, 0 to 100.</summary>
    [ObservableProperty]
    public partial double StorageFill { get; set; }

    /// <summary>Gets or sets a value indicating whether Bluetooth is connected.</summary>
    [ObservableProperty]
    public partial bool BluetoothOn { get; set; }

    /// <summary>Gets or sets the Wi‑Fi chip text.</summary>
    [ObservableProperty]
    public partial string WifiText { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether the data channel is up.</summary>
    [ObservableProperty]
    public partial bool WifiOn { get; set; }

    /// <summary>Gets or sets the USB chip text.</summary>
    [ObservableProperty]
    public partial string UsbText { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether USB is connected.</summary>
    [ObservableProperty]
    public partial bool UsbOn { get; set; }

    /// <summary>Gets or sets a value indicating whether the phone can share its hotspot.</summary>
    [ObservableProperty]
    public partial bool CanHotspot { get; set; }

    /// <summary>Gets or sets the hotspot button's text.</summary>
    [ObservableProperty]
    public partial string HotspotText { get; set; } = string.Empty;

    /// <summary>Gets or sets what to tell about joining the hotspot, or empty.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasHotspotNotice))]
    public partial string HotspotNotice { get; set; } = string.Empty;

    /// <summary>Gets a value indicating whether <see cref="HotspotNotice"/> shows.</summary>
    public bool HasHotspotNotice => HotspotNotice.Length > 0;

    /// <summary>Gets or sets a value indicating whether the iPhone that is shown refuses to share its notifications.</summary>
    [ObservableProperty]
    public partial bool NotificationsRefused { get; set; }

    /// <summary>Gets or sets a value indicating whether the iPhone app is connected (app-only actions).</summary>
    [ObservableProperty]
    public partial bool AppConnected { get; set; }

    /// <summary>Gets or sets a value indicating whether Fenpo on the phone can ring.</summary>
    [ObservableProperty]
    public partial bool CanRing { get; set; }

    /// <summary>Gets or sets a value indicating whether the phone's screen can be shown here (Android).</summary>
    [ObservableProperty]
    public partial bool CanMirror { get; set; }

    /// <summary>Gets or sets the clock on the phone illustration.</summary>
    [ObservableProperty]
    public partial string ClockText { get; set; } = string.Empty;

    /// <summary>Gets or sets the date on the phone illustration.</summary>
    [ObservableProperty]
    public partial string DateText { get; set; } = string.Empty;

    /// <summary>Gets or sets the newest notification's sender, shown on the phone illustration.</summary>
    [ObservableProperty]
    public partial string MiniTitle { get; set; } = string.Empty;

    /// <summary>Gets or sets the newest notification's text, shown on the phone illustration.</summary>
    [ObservableProperty]
    public partial string MiniMessage { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether there are notifications.</summary>
    [ObservableProperty]
    public partial bool HasNotifications { get; set; }

    /// <summary>Gets or sets a value indicating whether something is playing.</summary>
    [ObservableProperty]
    public partial bool HasTrack { get; set; }

    /// <summary>Gets or sets the track title.</summary>
    [ObservableProperty]
    public partial string TrackTitle { get; set; } = string.Empty;

    /// <summary>Gets or sets the artist.</summary>
    [ObservableProperty]
    public partial string TrackArtist { get; set; } = string.Empty;

    /// <summary>Gets or sets the elapsed time text.</summary>
    [ObservableProperty]
    public partial string PositionText { get; set; } = string.Empty;

    /// <summary>Gets or sets the duration text.</summary>
    [ObservableProperty]
    public partial string DurationText { get; set; } = string.Empty;

    /// <summary>Gets or sets the progress from 0 to 100.</summary>
    [ObservableProperty]
    public partial double Progress { get; set; }

    /// <summary>Gets or sets a value indicating whether the phone is playing.</summary>
    [ObservableProperty]
    public partial bool IsPlaying { get; set; }

    /// <summary>Gets or sets the play/pause glyph.</summary>
    [ObservableProperty]
    public partial string PlayPauseGlyph { get; set; } = "";

    /// <inheritdoc/>
    public void Dispose()
    {
        _clock.Stop();
        _transfersRefresh.Stop();
        _transfers.Changed -= OnTransfersChanged;
        _status.Changed -= OnStatusChanged;
        _connection.Changed -= OnConnectionSwitched;
        _settings.Changed -= OnSettingsChanged;
        _hotspot.Changed -= OnHotspotChanged;
        _notifications.Changed -= OnNotificationsChanged;
        _media.Changed -= OnMediaChanged;
        Devices.PropertyChanged -= OnDevicesChanged;
    }

    /// <summary>Gets or sets a value indicating whether the ring just went out (the button says so for a moment).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NotRinging))]
    public partial bool IsRinging { get; set; }

    /// <summary>Gets a value indicating whether the button shows its usual text.</summary>
    public bool NotRinging => !IsRinging;

    /// <summary>
    /// Sends files that were dropped on the page.
    /// </summary>
    /// <param name="paths">The files.</param>
    /// <returns>A task that completes when the offer went out.</returns>
    public Task SendAsync(IReadOnlyList<string> paths) => paths.Count > 0 ? _transfers.SendAsync(paths) : Task.CompletedTask;

    // The command stays busy (button disabled) while the button says the phone is ringing, so it is not pressed twice.
    [RelayCommand]
    private async Task RingAsync()
    {
        if (await _actions.RingAsync())
        {
            IsRinging = true;
            await Task.Delay(TimeSpan.FromSeconds(5));
            IsRinging = false;
        }
    }

    [RelayCommand]
    private Task JoinHotspotAsync() => _hotspot.JoinAsync();

    private void OnHotspotChanged(object? sender, EventArgs e) => _dispatcher.Post(ApplyHotspot);

    private void ApplyHotspot()
    {
        CanHotspot = _hotspot.Available && _hotspot.State != HotspotJoinState.Joining;
        HotspotText = _localization.GetString(_hotspot.State switch
        {
            HotspotJoinState.Joining => "Hotspot_Joining",
            HotspotJoinState.Connected => "Hotspot_Connected",
            _ => "Hotspot_Join",
        });
        HotspotNotice = _hotspot.State switch
        {
            HotspotJoinState.NotSetUp => _localization.GetString("Hotspot_NotSetUp"),
            HotspotJoinState.NotFound => _localization.GetString("Hotspot_NotFound"),
            HotspotJoinState.Failed => _localization.GetString("Hotspot_Failed"),
            _ => string.Empty,
        };
    }

    [RelayCommand]
    private Task PlayPauseAsync() => _media.SendAsync(MediaCommand.TogglePlayPause);

    [RelayCommand]
    private Task NextAsync() => _media.SendAsync(MediaCommand.NextTrack);

    [RelayCommand]
    private Task PreviousAsync() => _media.SendAsync(MediaCommand.PreviousTrack);

    [RelayCommand]
    private void Connect() => _connection.Turn(on: true);

    [RelayCommand]
    private void Disconnect() => _connection.Turn(on: false);

    private void OnConnectionSwitched(object? sender, EventArgs e) => _dispatcher.Post(() => ApplyStatus(_status.Current));

    private void OnStatusChanged(object? sender, PhoneStatus status) => _dispatcher.Post(() => ApplyStatus(status));

    private void OnNotificationsChanged(object? sender, EventArgs e) => _dispatcher.Post(ApplyNotifications);

    private void OnDevicesChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(DevicesViewModel.ShownId) or nameof(DevicesViewModel.HasMany))
        {
            ApplyNotifications();
        }
    }

    private void OnTransfersChanged(object? sender, EventArgs e) => _dispatcher.Post(() =>
    {
        if (!_transfersRefresh.IsRunning)
        {
            _transfersRefresh.Start();
        }
    });

    private void ApplyTransfers()
    {
        RecentTransfers.Clear();

        foreach (var transfer in _transfers.Transfers.Take(3))
        {
            RecentTransfers.Add(new TransferRowViewModel(transfer, _transfers, null, _localization));
        }

        NoTransfers = RecentTransfers.Count == 0;
    }

    private void OnMediaChanged(object? sender, NowPlaying nowPlaying) => _dispatcher.Post(() => ApplyMedia(nowPlaying));

    private void ApplyStatus(PhoneStatus status)
    {
        IsPaired = status.State != PhoneConnectionState.NotPaired;
        IsOff = IsPaired && _connection.IsOff;
        IsAway = IsPaired && !IsOff && !status.AppConnected && !status.BluetoothConnected;
        CanDisconnect = IsPaired && !IsOff && !IsAway;
        ApplySetup();
        DeviceName = PhoneStatusText.Name(status, _localization);
        StatusText = PhoneStatusText.State(status, _localization, _connection.IsOff);
        BatteryText = PhoneStatusText.Battery(status, _localization);
        BatteryFill = (status.BatteryPercent ?? 0) * 0.17;
        AboutText = PhoneStatusText.About(status);
        var (used, total) = PhoneStatusText.Storage(status);
        StorageText = total > 0 ? _localization.Format("Home_Storage", used, total) : string.Empty;
        StorageFill = total > 0 ? 100d * used / total : 0;
        BluetoothOn = status.BluetoothConnected;
        WifiOn = status.WifiConnected;
        WifiText = _localization.GetString(!status.WifiConnected ? "Chip_WifiOff" : status.OverVpn ? "Chip_Vpn" : "Chip_WifiOn");
        UsbOn = status.UsbConnected;
        UsbText = _localization.GetString(status.UsbConnected ? "Chip_UsbOn" : "Chip_UsbOff");
        AppConnected = status.AppConnected;
        CanSendFiles = status.AppConnected || status.HasAppPhone;
        NotificationsRefused = _status.Active == PhoneKind.Iphone && status.NotificationsRefused && _settings.Current.IsOn(AppPart.Notifications);
        CanRing = _actions.CanRing;
        CanMirror = _mirror.CanMirror;
    }

    private void OnSettingsChanged(object? sender, AppSettings settings) => _dispatcher.Post(() =>
    {
        ApplySetup();

        if (!ReferenceEquals(settings.MenuParts, Arranged.MenuParts) || !ReferenceEquals(settings.HomeCards, Arranged.HomeCards))
        {
            Arranged = settings;
            ApplyNotifications();
            ApplyStatus(_status.Current);
        }
    });

    // Connected in the meantime, there is nothing left to finish.
    private void ApplySetup()
    {
        var left = _settings.Current.PairingLeftAt;

        if (left?.IsFinished(kind => _status.StatusOf(kind).State == PhoneConnectionState.Connected) == true)
        {
            _settings.Update(s => s with { PairingLeftAt = null });
            left = null;
        }

        SetupOpen = left is not null;
    }

    [RelayCommand]
    private void CloseNews()
    {
        _settings.Update(s => s with { NewsSeen = WhatsNew.Edition });
        NewsOpen = false;
    }

    [RelayCommand]
    private void DismissSetup()
    {
        _settings.Update(s => s with { PairingLeftAt = null });
        SetupOpen = false;
    }

    private void ApplyNotifications()
    {
        var items = _settings.Current.IsOn(AppPart.Notifications) ? _notifications.Items : [];
        RecentNotifications.Clear();

        foreach (var item in items.Take(3))
        {
            RecentNotifications.Add(new NotificationRowViewModel(item, _icons.GetCachedIconPath(item.Notification.AppId), Devices.HasMany, _localization));
        }

        HasNotifications = RecentNotifications.Count > 0;

        // The picture is of the device that is shown, so it holds that one's.
        var shown = Devices.Items.FirstOrDefault(d => d.IsShown);
        var newest = items.FirstOrDefault(i => i.Notification.PhoneId is { } phone ? phone == shown?.Id : shown?.Linked != false)?.Notification;
        MiniTitle = newest?.Title ?? string.Empty;
        MiniMessage = newest?.Message ?? string.Empty;
    }

    private void ApplyMedia(NowPlaying nowPlaying)
    {
        HasTrack = nowPlaying.HasTrack;
        TrackTitle = nowPlaying.Title;
        TrackArtist = nowPlaying.Artist;
        IsPlaying = nowPlaying.State == PlaybackState.Playing;
        PlayPauseGlyph = IsPlaying ? "" : "";
        UpdatePosition(nowPlaying);
    }

    private void Tick()
    {
        var now = DateTime.Now;
        ClockText = now.ToString("HH:mm", CultureInfo.CurrentUICulture);
        DateText = now.ToString(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "tr" ? "d MMMM dddd" : $"ddd, {CultureInfo.CurrentUICulture.DateTimeFormat.MonthDayPattern}", CultureInfo.CurrentUICulture);
        UpdatePosition(_media.Current);
    }

    private void UpdatePosition(NowPlaying nowPlaying)
    {
        if (!nowPlaying.HasTrack)
        {
            return;
        }

        var position = nowPlaying.PositionAt(DateTimeOffset.Now);
        PositionText = Format(position);
        DurationText = nowPlaying.Duration is { } duration ? Format(duration) : string.Empty;
        Progress = nowPlaying.Duration is { TotalSeconds: > 0 } total ? Math.Clamp(position / total * 100, 0, 100) : 0;
    }

    private static string Format(TimeSpan value) => value.TotalHours >= 1 ? value.ToString(@"h\:mm\:ss", CultureInfo.InvariantCulture) : value.ToString(@"m\:ss", CultureInfo.InvariantCulture);
}
