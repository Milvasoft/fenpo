using System.Collections.ObjectModel;
using Fenpo.Core.Contacts;
using Fenpo.Core.Messages;
using Fenpo.Core.Notifications;
using Fenpo.Core.Search;
using Fenpo.Core.Settings;
using Microsoft.Extensions.Logging;

namespace Fenpo.App.Services;

/// <summary>
/// What the search box in the side bar can find: pages, actions, settings, people, messages, notifications, calls, files
/// and copied text. Everything is searched on this PC; nothing typed here leaves it.
/// </summary>
public sealed class SearchService(
    IMessageSource messages,
    MessageContacts contacts,
    SentMessages sentMessages,
    IContactSource phoneBook,
    NotificationStore notifications,
    NotificationHistory history,
    ISettingsStore settings,
    CallService calls,
    FileTransferService transfers,
    ClipboardSync clipboard,
    PhoneActions actions,
    PhoneCaptureService capture,
    LocalizationService localization,
    ILogger<SearchService> logger)
{
    /// <summary>Target that rings the phone.</summary>
    public const string Ring = "ring";

    /// <summary>Target that asks the phone for a photo.</summary>
    public const string Photo = "photo";

    /// <summary>Target that asks the phone for a scanned document.</summary>
    public const string Document = "document";

    /// <summary>Target that opens the notifications of the last days.</summary>
    public const string History = "history";

    /// <summary>Target that picks files to send.</summary>
    public const string SendFile = "send";

    /// <summary>Target of "Share with a QR code".</summary>
    public const string Share = "share";

    /// <summary>Target of the short tour.</summary>
    public const string Tour = "tour";

    /// <summary>Target that opens the pairing wizard.</summary>
    public const string Pair = "Pairing";

    /// <summary>Target that opens the connection check.</summary>
    public const string Check = "Connection";

    /// <summary>Target that asks for the page the phone has open.</summary>
    public const string PhonePage = "page";

    private const int _messageCount = 100;

    private static readonly TimeSpan _fresh = TimeSpan.FromMinutes(1);
    private static readonly string[] _pages = ["Home", "Notifications", "Messages", "Calls", "Files", "Clipboard", "Camera", "Control", "Computers", "Notes", "Activity", "Settings"];

    // Row labels of the settings page (x:Uid); the page scrolls to the row with the same label.
    private static readonly string[] _settings =
    [
        "Settings_Theme", "Settings_Language", "Layout_Menu", "Layout_Cards", "Settings_Startup", "Settings_Notifications", "Settings_Calls", "Settings_CallRing", "Settings_Clipboard", "Settings_Media",
        "Settings_PcInput", "Settings_OpenPage", "Settings_HideCapture", "Rules_Apps", "Rules_HideText", "Rules_Quiet", "Rules_Codes", "Rules_Battery", "Rules_Away", "Sharing_PcNotifications",
        "Sharing_Folders", "Sharing_LocalSend", "Sharing_Vpn", "Backup_Take", "Commands_Own", "Settings_ProximityLock", "Settings_Focus", "Settings_IncomingFiles",
    ];

    private List<SearchItem>? _places;
    private IReadOnlyList<Conversation> _conversations = [];
    private DateTimeOffset _loadedAt;
    private bool _loading;

    /// <summary>
    /// Reads the messages again when the last reading is old. Called when the user goes to the search box, so the first
    /// letters already find them.
    /// </summary>
    /// <returns>A task that completes when they are read.</returns>
    public async Task PrepareAsync()
    {
        if (_loading || messages.Availability != MessagesAvailability.Ready || DateTimeOffset.Now - _loadedAt < _fresh)
        {
            return;
        }

        _loading = true;

        try
        {
            var inbox = await messages.ListAsync(MessageFolder.Inbox, _messageCount);
            var sent = await messages.ListAsync(MessageFolder.Sent, _messageCount);
            _conversations = Conversations.Build([.. inbox, .. sent, .. sentMessages.All], contacts.All, phoneBook.NamesByNumber);
            _loadedAt = DateTimeOffset.Now;
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException or TimeoutException or OperationCanceledException)
        {
            logger.LogInformation("Messages could not be read for the search: {Reason}", exception.Message);
        }
        finally
        {
            _loading = false;
        }
    }

    /// <summary>
    /// Finds what the user typed.
    /// </summary>
    /// <param name="query">Text of the search box.</param>
    /// <returns>Results, best first.</returns>
    public IReadOnlyList<SearchItem> Find(string query) => SearchMatch.Find(query, All());

    // The same for the whole run: a new language takes a restart.
    private List<SearchItem> Places()
    {
        return
        [
            .. _pages.Select(page => new SearchItem(SearchGroup.Page, Text($"Nav_{page}/Content"), Target: page)),
            new SearchItem(SearchGroup.Action, Text("Action_SendFileText/Text"), Target: SendFile),
            new SearchItem(SearchGroup.Action, Text("Settings_AddDevice/Text"), Text("Settings_AddDeviceHint/Text"), Pair),
            new SearchItem(SearchGroup.Action, Text("Settings_Check/Text"), Text("Settings_CheckHint/Text"), Check),
            new SearchItem(SearchGroup.Action, Text("Files_Share/Text"), Text("Files_ShareHint/Text"), Share),
            new SearchItem(SearchGroup.Action, Text("Shortcut_PhonePage"), Target: PhonePage),
            new SearchItem(SearchGroup.Action, Text("Settings_Tour/Text"), Text("Settings_TourHint/Text"), Tour),
            .. _settings.Select(setting => new SearchItem(SearchGroup.Setting, Text($"{setting}/Text"), Text($"{setting}Hint/Text"))),
        ];
    }

    private IEnumerable<SearchItem> All()
    {
        var current = settings.Current;

        // Nothing of a part that is off is found.
        foreach (var place in (_places ??= Places()).Where(p => p.Group is not (SearchGroup.Page or SearchGroup.Action) || IsOn(current, p.Target)))
        {
            yield return place;
        }

        if (actions.CanRing)
        {
            yield return new SearchItem(SearchGroup.Action, Text("Action_RingText/Text"), Target: Ring);
        }

        if (capture.Available)
        {
            yield return new SearchItem(SearchGroup.Action, Text("Capture_Photo/Content"), Text("Capture_Hint/Text"), Photo);
            yield return new SearchItem(SearchGroup.Action, Text("Capture_Document/Content"), Text("Capture_Hint/Text"), Document);
        }

        var known = new HashSet<string>();

        foreach (var conversation in current.IsOn(AppPart.Messages) ? _conversations : [])
        {
            var number = PhoneNumbers.Normalize(conversation.Address);
            known.Add(number);
            yield return new SearchItem(SearchGroup.Person, conversation.Name, OneLine(conversation.Last.Text), number, conversation.Last.Date);

            foreach (var message in conversation.Messages)
            {
                yield return new SearchItem(SearchGroup.Message, conversation.Name, OneLine(message.Text), number, message.Date);
            }
        }

        foreach (var (number, name) in current.IsOn(AppPart.Messages) ? phoneBook.NamesByNumber : ReadOnlyDictionary<string, string>.Empty)
        {
            if (!known.Contains(number))
            {
                yield return new SearchItem(SearchGroup.Person, name, number, number);
            }
        }

        foreach (var notification in current.IsOn(AppPart.Notifications) ? notifications.Items.Select(i => i.Notification) : [])
        {
            yield return new SearchItem(SearchGroup.Notification, notification.Title.Length > 0 ? notification.Title : notification.AppName, OneLine($"{notification.AppName} · {notification.Message}"), At: notification.Date ?? notification.ReceivedAt);
        }

        if (current.KeepNotificationHistory && current.IsOn(AppPart.Notifications))
        {
            var listed = notifications.Items.Select(i => (i.Notification.Title, i.Notification.Message)).ToHashSet();

            foreach (var past in history.Items.Where(p => !listed.Contains((p.Title, p.Message))))
            {
                yield return new SearchItem(SearchGroup.Notification, past.Title.Length > 0 ? past.Title : past.AppName, OneLine($"{past.AppName} · {past.Message}"), History, past.At);
            }
        }

        foreach (var call in current.IsOn(AppPart.Calls) ? calls.Log.Entries : [])
        {
            yield return new SearchItem(SearchGroup.Call, call.Name, At: call.Time);
        }

        foreach (var transfer in current.IsOn(AppPart.Files) ? transfers.Transfers : [])
        {
            foreach (var file in transfer.Files)
            {
                yield return new SearchItem(SearchGroup.File, file.Name, At: transfer.StartedAt);
            }
        }

        foreach (var entry in current.IsOn(AppPart.Clipboard) ? clipboard.History.Where(e => e.Text is not null) : [])
        {
            yield return new SearchItem(SearchGroup.Clipboard, OneLine(entry.Text!), At: entry.At);
        }
    }

    private static bool IsOn(AppSettings current, string target) => target is SendFile or Share ? current.IsOn(AppPart.Files) : !Enum.TryParse<AppPart>(target, out var part) || current.IsOn(part);

    // A missing hint is an empty second line, not the key.
    private string Text(string key) => localization.GetString(key) is { } text && text != key ? text : string.Empty;

    private static string OneLine(string text)
    {
        var line = text.ReplaceLineEndings(" ").Trim();
        return line.Length <= 200 ? line : line[..(char.IsHighSurrogate(line[199]) ? 199 : 200)];
    }
}
