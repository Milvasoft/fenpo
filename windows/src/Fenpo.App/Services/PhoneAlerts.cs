using Fenpo.App.ViewModels;
using Fenpo.Core.Channel;
using Fenpo.Core.Devices;
using Fenpo.Core.Settings;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Windows.AppNotifications;
using Microsoft.Windows.AppNotifications.Builder;

namespace Fenpo.App.Services;

/// <summary>
/// Tells the user about the phones themselves: a battery is low, or the one its user carries has been gone for a while
/// (forgotten somewhere).
/// </summary>
public sealed class PhoneAlerts(PhoneChannel channel, ISettingsStore settings, LocalizationService localization, ConnectionSwitch connection, ILogger<PhoneAlerts> logger) : IHostedService
{
    // Long enough for a phone that only changes its network or restarts Fenpo.
    private static readonly TimeSpan _awayAfter = TimeSpan.FromMinutes(2);

    private readonly PhoneChannel _channel = channel;
    private readonly ISettingsStore _settings = settings;
    private readonly LocalizationService _localization = localization;
    private readonly ILogger<PhoneAlerts> _logger = logger;
    private readonly ConnectionSwitch _connection = connection;
    private readonly Lock _lock = new();
    private readonly Dictionary<string, Watched> _phones = [];

    /// <inheritdoc/>
    public Task StartAsync(CancellationToken cancellationToken)
    {
        _channel.PhonesChanged += OnChanged;
        _channel.Changed += OnChanged;
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task StopAsync(CancellationToken cancellationToken)
    {
        _channel.PhonesChanged -= OnChanged;
        _channel.Changed -= OnChanged;
        return Task.CompletedTask;
    }

    private static bool IsConnected(PhoneStatus phone) => phone.AppConnected || phone.BluetoothConnected;

    private void OnChanged(object? sender, EventArgs e)
    {
        foreach (var phone in _channel.Phones)
        {
            Read(phone);
        }
    }

    private void Read(KnownPhone known)
    {
        var phone = known.Status;
        var connected = IsConnected(phone);
        bool low;

        lock (_lock)
        {
            if (!_phones.TryGetValue(known.Id, out var watched))
            {
                _phones[known.Id] = watched = new Watched();
            }

            // The last level of a phone that is gone says nothing about now.
            low = connected && watched.Battery.Read(phone.BatteryPercent, phone.Charging);

            if (connected != watched.Connected)
            {
                watched.Connected = connected;
                watched.Leaving?.Cancel();
                watched.Leaving = null;

                if (!connected && phone.State != PhoneConnectionState.NotPaired)
                {
                    var leaving = new CancellationTokenSource();
                    watched.Leaving = leaving;
                    _ = SayWhenAwayAsync(known.Id, leaving.Token);
                }
            }
        }

        if (low && _settings.Current.LowBatteryAlert)
        {
            var percent = phone.BatteryPercent ?? 0;
            _logger.LogInformation("The battery of {Phone} is at {Percent} %", phone.Name, percent);
            Show("battery-" + known.Id, _localization.Format("Alert_BatteryTitle", PhoneStatusText.Name(phone, _localization), percent), _localization.GetString("Alert_BatteryText"));
        }
    }

    private async Task SayWhenAwayAsync(string id, CancellationToken cancellationToken)
    {
        try
        {
            var since = DateTimeOffset.UtcNow;
            await Task.Delay(_awayAfter, cancellationToken);

            // A PC that slept in between was away itself; the phone gets its time to come back.
            if (DateTimeOffset.UtcNow - since > _awayAfter * 1.5)
            {
                await Task.Delay(_awayAfter, cancellationToken);
            }
        }
        catch (OperationCanceledException)
        {
            return;
        }

        // The others lie in a drawer or on a table.
        if (_channel.Carried is not { } carried || carried.Id != id)
        {
            return;
        }

        var phone = carried.Status;

        if (_settings.Current.AwayAlert && !_connection.IsOff && !IsConnected(phone) && phone.State != PhoneConnectionState.NotPaired)
        {
            Show("away", _localization.Format("Alert_AwayTitle", PhoneStatusText.Name(phone, _localization)), _localization.GetString("Alert_AwayText"));
        }
    }

    private void Show(string tag, string title, string text)
    {
        try
        {
            var notification = new AppNotificationBuilder().AddText(title).AddText(text).AddArgument("page", "Home").SetTag(tag).BuildNotification();
            notification.ExpiresOnReboot = true;
            AppNotificationManager.Default.Show(notification);
        }
        catch (Exception exception)
        {
            _logger.LogDebug(exception, "Showing an alert about the phone failed");
        }
    }

    private sealed class Watched
    {
        public LowBatteryWatch Battery { get; } = new();

        public bool Connected { get; set; }

        public CancellationTokenSource? Leaving { get; set; }
    }
}
