using Fenpo.Core.Media;
using Fenpo.Core.Settings;
using Microsoft.Extensions.Logging;
using Microsoft.Windows.AppNotifications;
using Microsoft.Windows.AppNotifications.Builder;

namespace Fenpo.App.Services;

/// <summary>
/// Asks this PC's user with a Windows notification whether a phone may see and use the screen, and turns the setting on
/// when they say yes.
/// </summary>
public sealed class ScreenPermission
{
    /// <summary>
    /// The notification argument that carries the question's id.
    /// </summary>
    public const string Argument = "screen";

    private const string _tag = "screen-question";

    private readonly ISettingsStore _settings;
    private readonly LocalizationService _localization;
    private readonly ILogger<ScreenPermission> _logger;
    private readonly ScreenQuestion _question = new(TimeProvider.System);

    /// <summary>
    /// Initializes a new instance of the <see cref="ScreenPermission"/> class.
    /// </summary>
    /// <param name="settings">Settings.</param>
    /// <param name="router">Hands on what was pressed on a notification.</param>
    /// <param name="localization">Texts.</param>
    /// <param name="logger">Logger.</param>
    public ScreenPermission(ISettingsStore settings, NotificationRouter router, LocalizationService localization, ILogger<ScreenPermission> logger)
    {
        _settings = settings;
        _localization = localization;
        _logger = logger;
        router.ScreenAnswered += (sender, e) => _question.Answer(e.Question, e.Allow);

        // Turned on in Fenpo's own window while the question stands: that is a yes too.
        settings.Changed += (sender, current) =>
        {
            if (current.PcScreenOnPhone)
            {
                _question.Allow();
            }
        };
    }

    /// <summary>
    /// Gets a value indicating whether the question is on the screen. What the phone types and clicks must not answer it.
    /// </summary>
    public bool IsAsking => _question.IsOpen;

    /// <summary>
    /// Shows the question.
    /// </summary>
    /// <param name="phone">Name of the phone that asks.</param>
    /// <returns>Its id for <see cref="WaitAsync"/>, or null when the user cannot be asked now.</returns>
    public string? Ask(string phone)
    {
        if (_question.Open() is not { } id)
        {
            return null;
        }

        try
        {
            // Stays until it is answered; a banner that goes after five seconds is easily missed.
            var notification = new AppNotificationBuilder()
                .SetScenario(AppNotificationScenario.Reminder)
                .AddText(_localization.Format("ScreenAsk_Title", phone))
                .AddText(_localization.GetString("ScreenAsk_Text"))
                .SetTag(_tag)
                .AddButton(new AppNotificationButton(_localization.GetString("ScreenAsk_Allow")).AddArgument(Argument, id).AddArgument("answer", "allow"))
                .AddButton(new AppNotificationButton(_localization.GetString("ScreenAsk_Deny")).AddArgument(Argument, id).AddArgument("answer", "deny"))
                .BuildNotification();
            AppNotificationManager.Default.Show(notification);
            return id;
        }
        catch (Exception exception)
        {
            _logger.LogWarning("The question about the screen could not be shown: {Reason}", exception.Message);
            _question.TakeBack();
            _ = _question.WaitAsync(id);
            return null;
        }
    }

    /// <summary>
    /// Waits for the answer. A yes turns the setting on before this returns.
    /// </summary>
    /// <param name="id">The question.</param>
    /// <returns>True for yes, false for no, null when the phone took it back.</returns>
    public async Task<bool?> WaitAsync(string id)
    {
        var answer = await _question.WaitAsync(id);
        _ = AppNotificationManager.Default.RemoveByTagAsync(_tag).AsTask();
        _logger.LogInformation("The question about the screen: {Answer}", answer switch { true => "allowed", false => "not allowed", null => "taken back" });

        if (answer == true && !_settings.Current.PcScreenOnPhone)
        {
            _settings.Update(s => s with { PcScreenOnPhone = true });
        }

        return answer;
    }

    /// <summary>
    /// The phone does not ask any more.
    /// </summary>
    public void TakeBack() => _question.TakeBack();
}
