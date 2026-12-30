using Fenpo.Core.Chats;
using Fenpo.Core.Notifications;
using Fenpo.Core.Storage;
using Fenpo.Protocol.V1;
using Google.Protobuf.WellKnownTypes;
using PhoneNotification = Fenpo.Core.Notifications.PhoneNotification;
using WireNotification = Fenpo.Protocol.V1.PhoneNotification;

namespace Fenpo.Core.Tests.Chats;

public sealed class ChatBookTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("fenpo-chats").FullName;
    private readonly Clock _time = new();

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public void ANotificationThatRepeatsEarlierMessagesAddsOnlyTheNewOnes()
    {
        var book = Open();

        Assert.True(book.Add(Wire("Deniz", ("Deniz", "Selam", 0))));
        Assert.True(book.Add(Wire("Deniz", ("Deniz", "Selam", 0), ("Deniz", "Neredesin?", 1))));
        Assert.False(book.Add(Wire("Deniz", ("Deniz", "Selam", 0), ("Deniz", "Neredesin?", 1))));

        var chat = Assert.Single(Open().Chats);
        Assert.Equal(["Selam", "Neredesin?"], chat.Messages.Select(m => m.Text));
        Assert.True(chat.HasUnread);
        Assert.False(chat.IsGroup);
    }

    [Fact]
    public void TheAnswerFromThePcIsNotListedAgainWhenThePhoneShowsIt()
    {
        var book = Open();
        book.Add(Wire("Deniz", ("Deniz", "Geliyor musun?", 0)));
        _time.Now += TimeSpan.FromMinutes(5);
        book.AddAnswer(book.Chats[0].Id, "Yoldayım");

        Assert.False(book.Add(Wire("Deniz", ("Deniz", "Geliyor musun?", 0), (string.Empty, "Yoldayım", 6))));
        Assert.Equal([false, true], book.Chats[0].Messages.Select(m => m.IsOutgoing));
    }

    [Fact]
    public void AGroupStaysOneChatWhateverItsCounterSays()
    {
        var book = Open();
        book.Add(Changed(Wire("Ece", ("Ece", "Merhaba", 0)), w => w.ConversationTitle = "Aile"));
        book.Add(Changed(Wire("Can", ("Can", "Selam", 1)), w => w.ConversationTitle = "Aile (2 mesaj)"));

        var chat = Assert.Single(book.Chats);
        Assert.Equal("Aile", chat.Name);
        Assert.True(chat.IsGroup);
    }

    [Fact]
    public void TextMessagesCodesAndHiddenOnesAreLeftOut()
    {
        var book = Open();

        Assert.False(book.Add(Changed(Wire("Banka", ("Banka", "Merhaba", 0)), w => w.AppId = "com.google.android.apps.messaging")));
        Assert.False(book.Add(Changed(Wire("Deniz", ("Deniz", "Merhaba", 0)), w => w.ContentHidden = true)));
        Assert.False(book.Add(Wire("Site", ("Site", "Doğrulama kodunuz: 482913", 0))));
        Assert.False(book.Add(Wire("Haber")));
        Assert.Empty(book.Chats);
    }

    [Fact]
    public void AnIphonesMessengerIsListedToo()
    {
        var book = Open();
        var message = new PhoneNotification { Key = "i:1", AppId = "net.whatsapp.WhatsApp", AppName = "WhatsApp", Title = "Aile", Subtitle = "Ece", Message = "Akşam yemeğe gel", Date = _time.Now };

        Assert.True(book.AddFromIphone(message));
        Assert.False(book.AddFromIphone(message));
        Assert.False(book.AddFromIphone(message with { AppId = "com.apple.news" }));
        Assert.Equal("Ece", Assert.Single(Assert.Single(book.Chats).Messages).Sender);
    }

    [Fact]
    public void ReadChatsAreNotUnreadUntilAnotherMessageComes()
    {
        var book = Open();
        book.Add(Wire("Deniz", ("Deniz", "Selam", 0)));
        var id = book.Chats[0].Id;

        Assert.True(book.MarkRead(id));
        Assert.False(book.MarkRead(id));
        book.Add(Wire("Deniz", ("Deniz", "Orada mısın?", 3)));
        Assert.True(book.Chats[0].HasUnread);

        _time.Now += ChatBook.KeepsFor + TimeSpan.FromDays(1);
        Assert.Empty(book.Chats);
    }

    [Fact]
    public void DeletedChatsAreGone()
    {
        var book = Open();
        book.Add(Wire("Deniz", ("Deniz", "Selam", 0)));
        book.Add(Wire("Ece", ("Ece", "Selam", 1)));

        book.Delete(book.Chats[0].Id);
        Assert.Equal("Deniz", Assert.Single(Open().Chats).Name);
        book.Delete(null);
        Assert.Empty(Open().Chats);
    }

    private ChatBook Open() => new(new PrivateFile<List<Chat>>(Path.Combine(_folder, "chats.dat"), b => b, b => b), _time);

    private WireNotification Wire(string title, params (string Sender, string Text, int Minute)[] messages)
    {
        var wire = new WireNotification { Key = "k", AppId = "com.whatsapp", AppName = "WhatsApp", Title = title, PostedAt = Timestamp.FromDateTimeOffset(_time.Now) };
        wire.Messages.AddRange(messages.Select(m => new NotificationMessage { Sender = m.Sender, Text = m.Text, SentAt = Timestamp.FromDateTimeOffset(Clock.Start.AddMinutes(m.Minute)) }));
        return wire;
    }

    private static WireNotification Changed(WireNotification wire, Action<WireNotification> change)
    {
        change(wire);
        return wire;
    }

    private sealed class Clock : TimeProvider
    {
        public static DateTimeOffset Start { get; } = new(2026, 12, 30, 12, 0, 0, TimeSpan.Zero);

        public DateTimeOffset Now { get; set; } = Start;

        public override DateTimeOffset GetUtcNow() => Now;
    }
}
