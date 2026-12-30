using Fenpo.Core.Media;
using Fenpo.Core.Settings;
using Microsoft.Extensions.Logging;
using Microsoft.Windows.AppNotifications;
using Microsoft.Windows.AppNotifications.Builder;

namespace Fenpo.App.Services;

/// <summary>
/// Asks this PC's user with a Windows notification whether a phone may see and use the screen. One yes allows both.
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
    private volatile bool _forInput;
    private volatile bool _inputRefused;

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
            if (IsAllowed(current))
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
    /// Shows the question because the phone touched or typed and may not. After a no it is not shown again before the phone
    /// opens the screen anew.
    /// </summary>
    /// <param name="phone">Name of the phone.</param>
    /// <returns>A task that ends with the answer.</returns>
    public async Task AskForInputAsync(string phone)
    {
        if (!_inputRefused && Ask(phone, forInput: true) is { } id)
        {
            _inputRefused = await WaitAsync(id) == false;
        }
    }

    /// <summary>
    /// The phone opened the screen: its touches may ask again.
    /// </summary>
    public void Renew() => _inputRefused = false;

    /// <summary>
    /// Shows the question.
    /// </summary>
    /// <param name="phone">Name of the phone that asks.</param>
    /// <param name="forInput">It wants to touch and type, not only to see.</param>
    /// <returns>Its id for <see cref="WaitAsync"/>, or null when the user cannot be asked now.</returns>
    public string? Ask(string phone, bool forInput = false)
    {
        if (_question.Open() is not { } id)
        {
            return null;
        }

        _forInput = forInput;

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

        // Allowed in Fenpo's window meanwhile: what the user chose there stays as it is.
        if (answer == true && !IsAllowed(_settings.Current))
        {
            _settings.Update(s => s.WithPhone(PhoneControl.SeeAndUse));
        }

        return answer;
    }

    /// <summary>
    /// The phone does not ask any more.
    /// </summary>
    public void TakeBack() => _question.TakeBack();

    private bool IsAllowed(AppSettings settings) => _forInput ? settings.PcInputEnabled : settings.PcScreenOnPhone;
}
