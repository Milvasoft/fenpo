using Fenpo.Core.Notes;
using Fenpo.Core.Storage;
using Fenpo.Protocol.V1;
using Google.Protobuf.WellKnownTypes;

namespace Fenpo.Core.Tests.Notes;

public sealed class NoteBookTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("fenpo-notes").FullName;
    private readonly Clock _time = new();

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public void ANoteIsKeptChangedAndDeleted()
    {
        var book = Open("pc");
        var note = book.Write(null, "  milk ")!;
        _time.Now += TimeSpan.FromMinutes(1);
        Assert.Null(book.Write(note.Id, "milk"));
        Assert.NotNull(book.Write(note.Id, "milk and bread"));

        var kept = Assert.Single(Open("pc").Items);
        Assert.Equal(("milk and bread", "pc", note.Created), (kept.Text, kept.WrittenOn, kept.Created));

        Assert.True(book.Delete(note.Id)!.Deleted);
        Assert.Empty(Open("pc").Items);
        Assert.Null(book.Delete(note.Id));
        Assert.Null(book.Write(null, "   "));
    }

    [Fact]
    public void BothSidesEndWithTheSameList()
    {
        var pc = Open("pc");
        var phone = Open("phone");
        var shared = pc.Write(null, "first")!;
        phone.Take(pc.All().Notes_);
        _time.Now += TimeSpan.FromSeconds(1);
        pc.Write(shared.Id, "from the pc");
        _time.Now += TimeSpan.FromSeconds(1);
        phone.Write(shared.Id, "from the phone");
        phone.Write(null, "only on the phone");

        var fromPc = pc.All();
        Assert.True(pc.Take(phone.All().Notes_));
        phone.Take(fromPc.Notes_);

        Assert.Equal(pc.Items.OrderBy(n => n.Id), phone.Items.OrderBy(n => n.Id));
        Assert.Contains(pc.Items, n => n.Text == "from the phone");
        Assert.False(pc.Take(phone.All().Notes_));
    }

    [Theory]
    [InlineData("a", false, "b", false, "b")]
    [InlineData("b", false, "a", false, "b")]
    [InlineData("z", false, "", true, null)]
    [InlineData("", true, "z", false, null)]
    public void AtTheSameTimeBothChooseTheSame(string first, bool firstDeleted, string second, bool secondDeleted, string? kept)
    {
        var book = Open("pc");
        book.Take([Note("n", "older", -10)]);
        book.Take([Note("n", first, 0, firstDeleted)]);
        book.Take([Note("n", second, 0, secondDeleted)]);

        Assert.Equal(kept, book.Items.SingleOrDefault()?.Text);
    }

    [Fact]
    public void AnOldPhoneDoesNotBringADeletedNoteBack()
    {
        var book = Open("pc");
        book.Take([Note("n", "old", -100)]);
        book.Delete("n");

        Assert.False(book.Take([Note("n", "old", -100)]));
        Assert.Empty(book.Items);
        Assert.True(Assert.Single(book.All().Notes_).Deleted);

        _time.Now += TimeSpan.FromDays(31);
        Assert.Empty(book.All().Notes_);
    }

    [Fact]
    public void WhatIsTooLongOrBrokenIsLeftOut()
    {
        var book = Open("pc");
        Assert.False(book.Take([Note("n", new string('x', NoteBook.LongestText + 1), 0), new Note { Id = "m", Text = "no time" }, Note(string.Empty, "no id", 0), Note("gone", string.Empty, 0, deleted: true)]));
        Assert.Equal(NoteBook.LongestText, book.Write(null, new string('x', 5000))!.Text.Length);
    }

    [Fact]
    public void AMessageHoldsTheNewestOnly()
    {
        var book = Open("pc");
        book.Take(Enumerable.Range(0, 250).Select(i => Note($"{i}", $"note {i}", i)));

        var sent = book.All().Notes_;
        Assert.Equal(NoteBook.MostSent, sent.Count);
        Assert.Equal("note 249", sent[0].Text);
        Assert.Equal(250, book.Items.Count);
    }

    [Fact]
    public void ManyLongNotesGoInSeveralMessages()
    {
        var book = Open("pc");
        Assert.Empty(Assert.Single(book.AllInParts()).Notes_);
        book.Take(Enumerable.Range(0, NoteBook.MostSent).Select(i => Note($"{i}", new string('ş', NoteBook.LongestText), i)));

        var parts = book.AllInParts();
        Assert.True(parts.Count > 1);
        Assert.All(parts, p => Assert.InRange(p.CalculateSize(), 1, 300 * 1024));
        Assert.Equal(book.All().Notes_, parts.SelectMany(p => p.Notes_));
    }

    private Note Note(string id, string text, int seconds, bool deleted = false) => new() { Id = id, Text = text, EditedAt = Timestamp.FromDateTimeOffset(_time.Now.AddSeconds(seconds)), Deleted = deleted, WrittenOn = "phone" };

    private NoteBook Open(string device) => new(new PrivateFile<List<StoredNote>>(Path.Combine(_folder, device), b => b, b => b), _time, device);

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 30, 12, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => Now;
    }
}
