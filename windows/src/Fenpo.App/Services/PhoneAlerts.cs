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
/// Tells the user about the phone itself: its battery is low, or it has been gone for a while (forgotten somewhere).
/// </summary>
public sealed class PhoneAlerts(IPhoneStatusSource status, ISettingsStore settings, LocalizationService localization, ConnectionSwitch connection, ILogger<PhoneAlerts> logger) : IHostedService
{
    // Long enough for a phone that only changes its network or restarts Fenpo.
    private static readonly TimeSpan _awayAfter = TimeSpan.FromMinutes(2);

    private readonly IPhoneStatusSource _status = status;
    private readonly ISettingsStore _settings = settings;
    private readonly LocalizationService _localization = localization;
    private readonly ILogger<PhoneAlerts> _logger = logger;
    private readonly ConnectionSwitch _connection = connection;
    private readonly Lock _lock = new();
    private readonly Dictionary<PhoneKind, LowBatteryWatch> _batteries = new() { [PhoneKind.Iphone] = new(), [PhoneKind.Android] = new() };
    private readonly Dictionary<PhoneKind, bool> _connected = new() { [PhoneKind.Iphone] = false, [PhoneKind.Android] = false };
    private readonly Dictionary<PhoneKind, CancellationTokenSource?> _leaving = new() { [PhoneKind.Iphone] = null, [PhoneKind.Android] = null };

    /// <inheritdoc/>
    public Task StartAsync(CancellationToken cancellationToken)
    {
        _status.Changed += OnChanged;
        _status.ActiveChanged += OnActiveChanged;
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task StopAsync(CancellationToken cancellationToken)
    {
        _status.Changed -= OnChanged;
        _status.ActiveChanged -= OnActiveChanged;
        return Task.CompletedTask;
    }

    private static bool IsConnected(PhoneStatus phone) => phone.AppConnected || phone.BluetoothConnected;

    private void OnActiveChanged(object? sender, PhoneKind kind) => Read();

    private void OnChanged(object? sender, PhoneStatus status) => Read();

    private void Read()
    {
        // Only the phone in use: the other one lies in a drawer.
        var kind = _status.Active;
        var phone = _status.StatusOf(kind);
        var connected = IsConnected(phone);
        bool low;

        lock (_lock)
        {
            // The last level of a phone that is gone says nothing about now.
            low = connected && _batteries[kind].Read(phone.BatteryPercent, phone.Charging);

            if (connected != _connected[kind])
            {
                _connected[kind] = connected;
                _leaving[kind]?.Cancel();
                _leaving[kind] = null;

                if (!connected && phone.State != PhoneConnectionState.NotPaired)
                {
                    var leaving = new CancellationTokenSource();
                    _leaving[kind] = leaving;
                    _ = SayWhenAwayAsync(kind, leaving.Token);
                }
            }
        }

        if (low && _settings.Current.LowBatteryAlert)
        {
            var percent = phone.BatteryPercent ?? 0;
            _logger.LogInformation("The phone's battery is at {Percent} %", percent);
            Show("battery", _localization.Format("Alert_BatteryTitle", PhoneStatusText.Name(phone, _localization), percent), _localization.GetString("Alert_BatteryText"));
        }
    }

    private async Task SayWhenAwayAsync(PhoneKind kind, CancellationToken cancellationToken)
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

        var phone = _status.StatusOf(kind);

        if (_settings.Current.AwayAlert && !_connection.IsOff && kind == _status.Active && !IsConnected(phone) && phone.State != PhoneConnectionState.NotPaired)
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
}
