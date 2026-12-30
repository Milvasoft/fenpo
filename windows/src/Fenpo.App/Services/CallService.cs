using System.Security.Cryptography;
using Fenpo.App.Helpers;
using Fenpo.Core.Calls;
using Fenpo.Core.Notifications;
using Fenpo.Core.Settings;
using Fenpo.Core.Storage;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Dispatching;
using Microsoft.Win32;
using Windows.Media.Control;
using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.Storage;

namespace Fenpo.App.Services;

/// <summary>
/// Incoming calls: shows the island and rings the PC while the phone rings, sends Answer and Decline to the phone, pauses
/// what the PC is playing for the length of the call and keeps the recent calls list.
/// </summary>
public sealed class CallService(
    NotificationStore notifications,
    NotificationRouter router,
    ISettingsStore settings,
    LocalizationService localization,
    CallSoundService sound,
    PrivateStorage storage,
    ILogger<CallService> logger) : IHostedService
{
    private readonly NotificationStore _notifications = notifications;
    private readonly NotificationRouter _router = router;
    private readonly ISettingsStore _settings = settings;
    private readonly LocalizationService _localization = localization;
    private readonly CallSoundService _sound = sound;
    private readonly ILogger<CallService> _logger = logger;
    private readonly PrivateFile<List<CallEntry>> _logFile = storage.Open<List<CallEntry>>("calls");
    private DispatcherQueue? _dispatcher;
    private IslandWindow? _island;
    private string? _ringingId;
    private string? _lineCall;
    private bool _talking;
    private GlobalSystemMediaTransportControlsSession? _pausedSession;
    private MediaPlayer? _ringer;

    /// <summary>
    /// Gets the recent calls.
    /// </summary>
    public CallLog Log { get; private set; } = new();

    /// <summary>
    /// Creates the island on the UI thread. Call once after the main window exists.
    /// </summary>
    /// <param name="dispatcher">UI thread dispatcher.</param>
    public void AttachUi(DispatcherQueue dispatcher)
    {
        _dispatcher = dispatcher;
        _island = new IslandWindow();
        App.GetService<CaptureGuard>().Register(_island);
        _island.Responded += (sender, answer) => _ = RespondAsync(answer);
        _island.MuteAsked += (sender, muted) => _ = _sound.MuteAsync(muted);
    }

    /// <summary>
    /// Shows a sample call on the island, for the screenshot checks.
    /// </summary>
    public void ShowSample() => _island?.ShowCall("Fenpo", _localization.GetString("Island_CallOnPhone"), canAnswer: true);

    /// <inheritdoc/>
    public Task StartAsync(CancellationToken cancellationToken)
    {
        Log = new CallLog(LoadLog());
        Log.Changed += (sender, e) => SaveLog();
        _notifications.Arrived += (sender, stored) => OnArrived(stored);
        _notifications.Dismissed += (sender, id) => OnDismissed(id);
        _sound.Changed += (sender, e) => OnLineCall(_sound.Call);
        _settings.Changed += (sender, current) =>
        {
            if (_ringingId is { } ringing && !current.IsOn(AppPart.Calls))
            {
                OnDismissed(ringing);
            }
        };
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    private void OnArrived(StoredNotification stored)
    {
        var notification = stored.Notification;
        var caller = string.IsNullOrEmpty(notification.Title) ? notification.Message : notification.Title;

        if (!_settings.Current.IsOn(AppPart.Calls))
        {
            return;
        }

        switch (notification.Category)
        {
            case NotificationCategory.IncomingCall:
                Log.Ringing(caller, notification.Date ?? notification.ReceivedAt);

                // A game or another full-screen app is left alone: no window on top, no sound, nothing paused. The phone
                // still rings and the call is in the list.
                if (NativeMethods.IsFullScreenAppInFront())
                {
                    _logger.LogInformation("A full-screen app is in front, so the PC stays quiet for this call");
                    break;
                }

                if (_settings.Current.ShowIncomingCalls)
                {
                    _ringingId = stored.Id;
                    var here = _sound.State == CallSoundState.Ready;
                    var detail = string.IsNullOrEmpty(notification.Subtitle)
                        ? _localization.GetString(here ? "Island_CallHere" : "Island_CallOnPhone")
                        : _localization.Format(here ? "Island_CallHereWith" : "Island_CallOnPhoneWith", notification.Subtitle);
                    _dispatcher?.Post(() => _island?.ShowCall(caller, detail, notification.PositiveActionLabel is not null));
                }

                _ = PausePcMediaAsync();

                if (_settings.Current.RingForCalls)
                {
                    _ringingId ??= stored.Id;
                    Ring();
                }

                break;
            case NotificationCategory.MissedCall:
                Log.Missed(caller, notification.Date ?? notification.ReceivedAt);
                break;
        }
    }

    private void OnDismissed(string id)
    {
        // The phone removes the call notification when the call is answered, declined or stops ringing.
        if (id != _ringingId)
        {
            return;
        }

        _ringingId = null;
        StopRinging();

        // The notification goes when the call is answered; while it goes on here, the island stays with it.
        if (_sound.Call is { Here: true, Stage: not CallStage.Ringing })
        {
            return;
        }

        _dispatcher?.Post(() => _island?.Hide());
        _ = ResumePcMediaAsync();
    }

    // A call on the phone's own line, known without a notification. It rings here too when none came for it, and while its
    // sound is on the PC the island shows it with its microphone and its end.
    private void OnLineCall(OngoingCall? call)
    {
        if (call is null)
        {
            if (_lineCall is null && !_talking)
            {
                return;
            }

            _lineCall = null;
            _talking = false;
            StopRinging();
            _dispatcher?.Post(() => _island?.Hide());
            _ = ResumePcMediaAsync();
            return;
        }

        var quiet = NativeMethods.IsFullScreenAppInFront();
        var name = call.Name.Length > 0 ? call.Name : _localization.GetString("Calls_Unknown");

        if (call.Stage == CallStage.Ringing)
        {
            if (_lineCall != call.Id && _ringingId is null)
            {
                _lineCall = call.Id;
                _ = RingForLineAsync(call.Id, name, quiet);
            }

            return;
        }

        _lineCall = call.Id;
        StopRinging();

        if (!call.Here)
        {
            if (_talking)
            {
                _talking = false;
                _dispatcher?.Post(() => _island?.Hide());
            }

            return;
        }

        if (!_talking)
        {
            _talking = true;
            _ = PausePcMediaAsync();
        }

        if (!quiet && _settings.Current.ShowIncomingCalls)
        {
            _dispatcher?.Post(() => _island?.ShowTalking(name, call.Since, call.Muted));
        }
    }

    // The notification says who calls and usually comes within a moment; without one the line's own name has to do.
    private async Task RingForLineAsync(string id, string name, bool quiet)
    {
        await Task.Delay(TimeSpan.FromSeconds(1.5));

        if (_ringingId is not null || _sound.Call is not { Stage: CallStage.Ringing } call || call.Id != id)
        {
            return;
        }

        Log.Ringing(name, DateTimeOffset.Now);

        if (quiet)
        {
            return;
        }

        if (_settings.Current.ShowIncomingCalls)
        {
            _dispatcher?.Post(() => _island?.ShowCall(name, _localization.GetString("Island_CallHere"), canAnswer: true));
        }

        _ = PausePcMediaAsync();

        if (_settings.Current.RingForCalls)
        {
            Ring();
        }
    }

    private async Task RespondAsync(bool answer)
    {
        if (_sound.Call is not null)
        {
            StopRinging();

            if (await (answer ? _sound.AnswerAsync() : _sound.EndAsync()))
            {
                return;
            }
        }

        if (_ringingId is not { } id)
        {
            return;
        }

        StopRinging();
        var accepted = await _router.PerformActionAsync(id, answer);
        _logger.LogInformation("Call {Action}: {Accepted}", answer ? "answer" : "decline", accepted);
    }

    // The sound picked for calls in Windows' sound settings, played until the phone stops ringing.
    private void Ring()
    {
        try
        {
            _ringer ??= new MediaPlayer { IsLoopingEnabled = true, AudioCategory = MediaPlayerAudioCategory.Alerts };
            _ringer.Source = MediaSource.CreateFromUri(new Uri(CallSoundPath()));
            _ringer.Play();
        }
        catch (Exception exception) when (exception is System.Runtime.InteropServices.COMException or UriFormatException)
        {
            _logger.LogWarning(exception, "Ringing on the PC failed");
        }
    }

    private void StopRinging()
    {
        try
        {
            _ringer?.Pause();
        }
        catch (System.Runtime.InteropServices.COMException exception)
        {
            _logger.LogWarning(exception, "Stopping the ring failed");
        }
    }

    private static string CallSoundPath()
    {
        var media = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Media");
        var chosen = Registry.GetValue(@"HKEY_CURRENT_USER\AppEvents\Schemes\Apps\.Default\Notification.Looping.Call\.Current", null, null) as string;
        chosen = string.IsNullOrEmpty(chosen) ? null : Environment.ExpandEnvironmentVariables(chosen);

        // A bare name is a file in the Media folder. "None" (empty) still rings: Fenpo's own setting turns the ring off.
        if (chosen is not null && !Path.IsPathRooted(chosen))
        {
            chosen = Path.Combine(media, chosen);
        }

        return chosen is not null && File.Exists(chosen) ? chosen : Path.Combine(media, "Ring01.wav");
    }

    private async Task PausePcMediaAsync()
    {
        if (!_settings.Current.PauseMediaDuringCalls)
        {
            return;
        }

        try
        {
            var manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            var session = manager.GetCurrentSession();

            // Fenpo's own session mirrors the phone, which pauses by itself during a call.
            if (session is null || session.SourceAppUserModelId.StartsWith("Milvasoft.Fenpo", StringComparison.Ordinal)
                || session.GetPlaybackInfo().PlaybackStatus != GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing)
            {
                return;
            }

            if (await session.TryPauseAsync())
            {
                _pausedSession = session;
            }
        }
        catch (Exception exception) when (exception is System.Runtime.InteropServices.COMException or UnauthorizedAccessException)
        {
            _logger.LogWarning(exception, "Pausing PC media for the call failed");
        }
    }

    private async Task ResumePcMediaAsync()
    {
        if (Interlocked.Exchange(ref _pausedSession, null) is not { } session)
        {
            return;
        }

        try
        {
            await session.TryPlayAsync();
        }
        catch (Exception exception) when (exception is System.Runtime.InteropServices.COMException or UnauthorizedAccessException)
        {
            _logger.LogWarning(exception, "Resuming PC media after the call failed");
        }
    }

    private List<CallEntry> LoadLog()
    {
        try
        {
            return _logFile.Read() ?? [];
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or CryptographicException)
        {
            _logger.LogWarning(exception, "Recent calls could not be read; starting empty");
            return [];
        }
    }

    private void SaveLog()
    {
        try
        {
            _logFile.Write([.. Log.Entries]);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or CryptographicException)
        {
            _logger.LogWarning(exception, "Saving recent calls failed");
        }
    }
}
