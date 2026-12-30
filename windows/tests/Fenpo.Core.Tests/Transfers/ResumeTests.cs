using System.Security.Cryptography;
using System.Text;
using Fenpo.Core.Transfers;
using Google.Protobuf;
using TransferFile = Fenpo.Protocol.V1.FileInfo;

namespace Fenpo.Core.Tests.Transfers;

public sealed class ResumeTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("fenpo-resume-").FullName;

    private string Incoming => Path.Combine(_folder, "in");

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    [InlineData(5)]
    [InlineData(9)]
    [InlineData(12)]
    public async Task GoesOnAfterABreakAnywhere(int breakAt)
    {
        var all = "helloworld!!";
        var token = TestContext.Current.CancellationToken;
        using var batch = new IncomingBatch([Offer("a.txt", "hello"), Offer("b.txt", "world!!")], Incoming);

        if (breakAt < all.Length)
        {
            await Assert.ThrowsAsync<EndOfStreamException>(() => batch.ReceiveAsync(Wire(all[..breakAt]), _ => { }, token));
        }
        else
        {
            await batch.ReceiveAsync(Wire(all), _ => { }, token);
        }

        Assert.Equal((ulong)breakAt, batch.Kept);
        ulong last = batch.Kept;
        await batch.ReceiveAsync(Wire(all[breakAt..]), done => last = done, token);

        Assert.Equal((ulong)all.Length, last);
        Assert.Equal(["hello", "world!!"], batch.Saved.Select(File.ReadAllText));
        Assert.Equal(2, Directory.GetFiles(Incoming).Length);
    }

    [Theory]
    [InlineData(0, "helloworld")]
    [InlineData(2, "lloworld")]
    [InlineData(5, "world")]
    [InlineData(7, "rld")]
    [InlineData(10, "")]
    public async Task SenderStartsAfterWhatTheReceiverHas(int offset, string expected)
    {
        var first = Write("a.txt", "hello");
        var second = Write("b.txt", "world");
        using var wire = new MemoryStream();
        ulong last = 0;

        await TransferStreams.SendAsync(wire, [(first, 5), (second, 5)], done => last = done, TestContext.Current.CancellationToken, (ulong)offset);

        Assert.Equal(expected, Encoding.ASCII.GetString(wire.ToArray()));
        Assert.Equal(expected.Length == 0 ? 0ul : 10ul, last);
    }

    [Fact]
    public async Task AnotherFileWithTheSameNameDoesNotTouchAPausedOne()
    {
        var token = TestContext.Current.CancellationToken;
        using var paused = new IncomingBatch([Offer("a.txt", "hello")], Incoming);
        using var other = new IncomingBatch([Offer("a.txt", "WORLD!")], Incoming);
        await Assert.ThrowsAsync<EndOfStreamException>(() => paused.ReceiveAsync(Wire("hel"), _ => { }, token));

        await other.ReceiveAsync(Wire("WORLD!"), _ => { }, token);
        await paused.ReceiveAsync(Wire("lo"), _ => { }, token);

        Assert.Equal("WORLD!", File.ReadAllText(other.Saved[0]));
        Assert.Equal("hello", File.ReadAllText(paused.Saved[0]));
    }

    [Fact]
    public async Task DoesNotGoOnWithoutTheFirstPart()
    {
        var token = TestContext.Current.CancellationToken;
        using var batch = new IncomingBatch([Offer("a.txt", "hello")], Incoming);
        await Assert.ThrowsAsync<EndOfStreamException>(() => batch.ReceiveAsync(Wire("hel"), _ => { }, token));
        File.Delete(Assert.Single(Directory.GetFiles(Incoming)));

        await Assert.ThrowsAsync<InvalidDataException>(() => batch.ReceiveAsync(Wire("lo"), _ => { }, token));
        Assert.Empty(Directory.GetFiles(Incoming));
    }

    [Fact]
    public async Task AFolderThatCannotBeUsedIsNoBrokenConnection()
    {
        var blocked = Write("file", "x");
        using var batch = new IncomingBatch([Offer("a.txt", "hello")], Path.Combine(blocked, "in"));

        await Assert.ThrowsAsync<InvalidDataException>(() => batch.ReceiveAsync(Wire("hello"), _ => { }, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task HashCoversThePartFromBeforeTheBreak()
    {
        var offer = Offer("a.txt", "hello");
        var token = TestContext.Current.CancellationToken;
        using var batch = new IncomingBatch([offer], Incoming);
        await Assert.ThrowsAsync<EndOfStreamException>(() => batch.ReceiveAsync(Wire("hXl"), _ => { }, token));

        await Assert.ThrowsAsync<InvalidDataException>(() => batch.ReceiveAsync(Wire("lo"), _ => { }, token));
        batch.Discard();

        Assert.Empty(Directory.GetFiles(Incoming));
        Assert.Equal(0ul, batch.Kept);
    }

    [Fact]
    public async Task DiscardTakesCompleteFilesToo()
    {
        using var batch = new IncomingBatch([Offer("a.txt", "hello"), Offer("b.txt", "world")], Incoming);
        await Assert.ThrowsAsync<EndOfStreamException>(() => batch.ReceiveAsync(Wire("hellowo"), _ => { }, TestContext.Current.CancellationToken));
        Assert.Equal(2, Directory.GetFiles(Incoming).Length);

        batch.Discard();

        Assert.Empty(Directory.GetFiles(Incoming));
    }

    [Fact]
    public void ChangedFilesAreAnotherTransfer()
    {
        using var batch = new IncomingBatch([Offer("a.txt", "hello")], Incoming);

        Assert.True(batch.Matches([Offer("a.txt", "hello")]));
        Assert.False(batch.Matches([Offer("a.txt", "hallo")]));
        Assert.False(batch.Matches([Offer("a.txt", "hello!")]));
        Assert.False(batch.Matches([Offer("a.txt", "hello"), Offer("b.txt", "x")]));
    }

    [Fact]
    public async Task AFileThatTookTheNameMeanwhileStays()
    {
        var token = TestContext.Current.CancellationToken;
        using var batch = new IncomingBatch([Offer("a.txt", "hello")], Incoming);
        await Assert.ThrowsAsync<EndOfStreamException>(() => batch.ReceiveAsync(Wire("he"), _ => { }, token));
        await File.WriteAllTextAsync(Path.Combine(Incoming, "a.txt"), "other", token);

        await batch.ReceiveAsync(Wire("llo"), _ => { }, token);

        Assert.Equal("other", await File.ReadAllTextAsync(Path.Combine(Incoming, "a.txt"), token));
        Assert.Equal("a (2).txt", Path.GetFileName(Assert.Single(batch.Saved)));
    }

    [Fact]
    public void BackupSortsByMonthAndKnowsWhatItHas()
    {
        var taken = new DateTimeOffset(new DateTime(2026, 3, 31, 12, 0, 0, DateTimeKind.Local));
        var folder = PhotoBackupFolder.Of(_folder, taken);
        Assert.Equal(Path.Combine(_folder, "2026", "03"), folder);
        Assert.Equal(_folder, PhotoBackupFolder.Of(_folder, null));
        Assert.False(PhotoBackupFolder.Has(folder, "IMG_1.HEIC", 5));

        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "IMG_1.HEIC"), "other one");
        Assert.False(PhotoBackupFolder.Has(folder, "IMG_1.HEIC", 5));

        File.WriteAllText(Path.Combine(folder, "IMG_1 (2).HEIC"), "hello");
        Assert.True(PhotoBackupFolder.Has(folder, "IMG_1.HEIC", 5));
    }

    [Fact]
    public void WaitingFilesSurviveARestart()
    {
        var path = Path.Combine(_folder, "waiting.json");
        var first = new WaitingFiles(path);
        var kept = first.Add([@"C:\a.txt", @"C:\b.txt"], DateTimeOffset.UnixEpoch);
        var taken = first.Add([@"C:\c.txt"], DateTimeOffset.UnixEpoch);
        Assert.Equal(taken, first.Take(taken.Id));
        Assert.Null(first.Take(taken.Id));

        var entry = Assert.Single(new WaitingFiles(path).All);

        Assert.Equal(kept.Id, entry.Id);
        Assert.Equal([@"C:\a.txt", @"C:\b.txt"], entry.Paths);
    }

    private static MemoryStream Wire(string text) => new(Encoding.ASCII.GetBytes(text));

    private static TransferFile Offer(string name, string content) => new()
    {
        Name = name,
        Size = (ulong)content.Length,
        Sha256 = ByteString.CopyFrom(SHA256.HashData(Encoding.ASCII.GetBytes(content))),
    };

    private string Write(string name, string content)
    {
        var path = Path.Combine(_folder, name);
        File.WriteAllText(path, content);
        return path;
    }
}
