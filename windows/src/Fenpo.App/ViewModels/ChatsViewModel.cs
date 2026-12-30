using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Fenpo.App.Helpers;
using Fenpo.App.Services;
using Fenpo.Core.Chats;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Media;

namespace Fenpo.App.ViewModels;

/// <summary>
/// A chat in the list.
/// </summary>
/// <param name="chat">The chat.</param>
/// <param name="localization">Texts.</param>
public sealed class ChatRowViewModel(Chat chat, LocalizationService localization)
{
    /// <summary>Gets the chat.</summary>
    public Chat Chat { get; } = chat;

    /// <summary>Gets the person or group.</summary>
    public string Name => Chat.Name;

    /// <summary>Gets the first letter.</summary>
    public string Initial { get; } = Avatar.Initial(chat.Name);

    /// <summary>Gets the circle's colour.</summary>
    public Brush Fill { get; } = Avatar.Fill(chat.Name);

    /// <summary>Gets the app and the last message.</summary>
    public string Preview { get; } = $"{chat.AppName} · {chat.Messages[^1].Text.ReplaceLineEndings(" ")}";

    /// <summary>Gets when that was.</summary>
    public string Time { get; } = NotificationRowViewModel.RelativeTime(chat.Messages[^1].At, localization);

    /// <summary>Gets a value indicating whether something was not seen yet.</summary>
    public bool HasUnread => Chat.HasUnread;

    /// <summary>Gets a value indicating whether the time is shown.</summary>
    public bool ShowTime => !HasUnread;
}

/// <summary>
/// The messengers' chats: the list, the open one and the box to answer.
/// </summary>
public sealed partial class ChatsViewModel : ObservableObject, IDisposable
{
    private static readonly TimeSpan _separatorGap = TimeSpan.FromHours(1);

    private readonly ChatService _chats;
    private readonly LocalizationService _localization;
    private readonly DispatcherQueue _dispatcher = DispatcherQueue.GetForCurrentThread();
    private bool _refreshing;

    /// <summary>
    /// Initializes a new instance of the <see cref="ChatsViewModel"/> class.
    /// </summary>
    /// <param name="chats">The chats.</param>
    /// <param name="localization">Texts.</param>
    public ChatsViewModel(ChatService chats, LocalizationService localization)
    {
        _chats = chats;
        _localization = localization;
        _chats.Changed += OnChanged;
        Refresh();
    }

    /// <summary>
    /// Gets the chats, the newest first.
    /// </summary>
    public ObservableCollection<ChatRowViewModel> Items { get; } = [];

    /// <summary>
    /// Gets the open chat's messages.
    /// </summary>
    public ObservableCollection<BubbleItem> Bubbles { get; } = [];

    /// <summary>Gets or sets the open chat.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection), nameof(ShowPick))]
    [NotifyCanExecuteChangedFor(nameof(SendCommand), nameof(DeleteCommand))]
    public partial ChatRowViewModel? Selected { get; set; }

    /// <summary>Gets or sets a value indicating whether there is no chat.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowPick), nameof(ShowEmpty))]
    public partial bool IsEmpty { get; set; }

    /// <summary>Gets or sets a value indicating whether chats are not collected.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowEmpty))]
    public partial bool IsOff { get; set; }

    /// <summary>Gets or sets the answer.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SendCommand))]
    public partial string Draft { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether the open chat can be answered.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CannotAnswer))]
    [NotifyCanExecuteChangedFor(nameof(SendCommand))]
    public partial bool CanAnswer { get; set; }

    /// <summary>Gets or sets what went wrong with the last answer.</summary>
    [ObservableProperty]
    public partial string SendError { get; set; } = string.Empty;

    /// <summary>Gets a value indicating whether a chat is open.</summary>
    public bool HasSelection => Selected is not null;

    /// <summary>Gets a value indicating whether to say that a chat can be picked.</summary>
    public bool ShowPick => !HasSelection && !IsEmpty;

    /// <summary>Gets a value indicating whether to explain where chats come from.</summary>
    public bool ShowEmpty => IsEmpty && !IsOff;

    /// <summary>Gets a value indicating whether to say why the open chat cannot be answered.</summary>
    public bool CannotAnswer => !CanAnswer;

    /// <inheritdoc/>
    public void Dispose() => _chats.Changed -= OnChanged;

    partial void OnSelectedChanged(ChatRowViewModel? value)
    {
        if (_refreshing)
        {
            return;
        }

        SendError = string.Empty;
        Draft = string.Empty;
        ShowThread();

        if (value is not null)
        {
            _chats.MarkRead(value.Chat.Id);
        }
    }

    [RelayCommand]
    private void Keep() => _chats.Keep();

    private bool CanSend() => Selected is not null && CanAnswer && !string.IsNullOrWhiteSpace(Draft);

    [RelayCommand(CanExecute = nameof(CanSend))]
    private async Task SendAsync()
    {
        if (Selected is not { } selected)
        {
            return;
        }

        var text = Draft.Trim();
        var sent = await _chats.AnswerAsync(selected.Chat.Id, text);
        SendError = sent ? string.Empty : _localization.GetString("Messages_SendFailed");

        // What was typed meanwhile is not lost.
        if (sent && Draft.Trim() == text)
        {
            Draft = string.Empty;
        }
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void Delete()
    {
        if (Selected is { } selected)
        {
            Selected = null;
            _chats.Delete(selected.Chat.Id);
        }
    }

    private void OnChanged(object? sender, EventArgs e) => _dispatcher.Post(Refresh);

    private void Refresh()
    {
        var open = Selected?.Chat.Id;
        var before = Selected?.Chat;
        IsOff = !_chats.IsOn;

        // Taking the rows out ends the selection for a moment; that is not the user's doing.
        _refreshing = true;
        Items.Clear();

        foreach (var chat in _chats.Chats)
        {
            Items.Add(new ChatRowViewModel(chat, _localization));
        }

        IsEmpty = Items.Count == 0;
        Selected = Items.FirstOrDefault(i => i.Chat.Id == open);
        _refreshing = false;

        if (Selected is { } selected)
        {
            CanAnswer = _chats.CanAnswer(selected.Chat.Id);

            if (before?.Messages.Count != selected.Chat.Messages.Count || before.Messages[^1] != selected.Chat.Messages[^1])
            {
                ShowThread();
            }

            // It is on the screen, so what just came is seen.
            if (selected.Chat.HasUnread && App.Current is App { IsMainWindowVisible: true })
            {
                _chats.MarkRead(selected.Chat.Id);
            }
        }
        else if (open is not null)
        {
            ShowThread();
        }
    }

    private void ShowThread()
    {
        Bubbles.Clear();

        if (Selected?.Chat is not { } chat)
        {
            CanAnswer = false;
            return;
        }

        CanAnswer = _chats.CanAnswer(chat.Id);
        DateTimeOffset? previous = null;
        var sender = string.Empty;

        foreach (var message in chat.Messages)
        {
            if (previous is null || message.At - previous > _separatorGap || message.At.LocalDateTime.Date != previous.Value.LocalDateTime.Date)
            {
                Bubbles.Add(new BubbleItem(BubbleKind.Day, MessagesViewModel.DayText(message.At, _localization)));
                sender = string.Empty;
            }

            // In a group each one's first message says who wrote it.
            var name = chat.IsGroup && !message.IsOutgoing && message.Sender != sender ? message.Sender : string.Empty;
            Bubbles.Add(new BubbleItem(message.IsOutgoing ? BubbleKind.Outgoing : BubbleKind.Incoming, message.Text, name));
            sender = message.Sender;
            previous = message.At;
        }
    }
}
