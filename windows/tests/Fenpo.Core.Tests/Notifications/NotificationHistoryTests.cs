using System.Text;
using Fenpo.Core.Notifications;
using Fenpo.Core.Storage;

namespace Fenpo.Core.Tests.Notifications;

public sealed class NotificationHistoryTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("fenpo-history-").FullName;
    private readonly Clock _time = new();

    private string Encrypted => Path.Combine(_folder, "list.dat");

    private string Plain => Path.Combine(_folder, "list.json");

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public void KeepsAWeekAcrossRestarts()
    {
        Open().Add(Message("eski", -6.9));
        Open().Add(Message("yeni", 0));

        Assert.Equal(["yeni", "eski"], Open().Items.Select(i => i.Message));

        _time.Now += TimeSpan.FromHours(3);
        Assert.Equal(["yeni"], Open().Items.Select(i => i.Message));
    }

    [Fact]
    public void DoesNotKeepCodesAndCalls()
    {
        var history = Open();

        Assert.False(history.Add(Message("Doğrulama kodunuz 482913", 0)));
        Assert.False(history.Add(Message("Annem", 0) with { Category = NotificationCategory.IncomingCall }));
        Assert.Empty(history.Items);
    }

    [Fact]
    public void ClearingLeavesNothingBehind()
    {
        var history = Open();
        history.Add(Message("bir", 0));
        history.Add(Message("iki", 0));

        history.Clear();

        Assert.Empty(Directory.GetFiles(_folder));
        Assert.Empty(Open().Items);
    }

    [Fact]
    public void AFileFromAnEarlierVersionIsTakenOverOnce()
    {
        System.IO.File.WriteAllText(Plain, """["a","b"]""");

        Assert.Equal(["a", "b"], File<List<string>>().Read());
        Assert.False(System.IO.File.Exists(Plain));
        Assert.DoesNotContain("\"a\"", Encoding.UTF8.GetString(System.IO.File.ReadAllBytes(Encrypted)), StringComparison.Ordinal);
        Assert.Equal(["a", "b"], File<List<string>>().Read());
    }

    [Fact]
    public void ADamagedEarlierFileIsSetAsideEncrypted()
    {
        System.IO.File.WriteAllText(Plain, "not json");

        Assert.Null(File<List<string>>().Read());
        Assert.False(System.IO.File.Exists(Plain));
        Assert.False(System.IO.File.Exists(Plain + ".damaged"));
        Assert.Equal("not json", Encoding.UTF8.GetString(Flip(System.IO.File.ReadAllBytes(Encrypted + ".damaged"))));
    }

    [Fact]
    public void AnEarlierFileHeldByAnotherProgramIsTakenOverLater()
    {
        System.IO.File.WriteAllText(Plain, "[\"a\"]");
        var file = File<List<string>>();

        using (System.IO.File.Open(Plain, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.Null(file.Read());
            Assert.Throws<IOException>(() => file.Write(["new"]));
        }

        Assert.Equal(["a"], File<List<string>>().Read());
        Assert.False(System.IO.File.Exists(Plain));
    }

    [Fact]
    public void AnEarlierFileThatCannotBeDeletedYetIsStillTakenOver()
    {
        System.IO.File.WriteAllText(Plain, "[\"a\"]");
        var file = File<List<string>>();

        using (System.IO.File.Open(Plain, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Assert.Equal(["a"], file.Read());
            file.Write(["a", "b"]);
        }

        Assert.Equal(["a", "b"], File<List<string>>().Read());
        Assert.False(System.IO.File.Exists(Plain));
    }

    [Fact]
    public void TurningTheHistoryOffWhileTheFileIsHeldDeletesItLater()
    {
        var history = Open();
        Assert.True(history.Add(Message("one", 0)));

        using (System.IO.File.Open(Encrypted, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Assert.False(history.Clear());
        }

        Assert.False(history.Add(Message("two", 0), () => false));
        Assert.True(history.Clear());
        Assert.False(System.IO.File.Exists(Encrypted));
        Assert.Empty(Open().Items);
    }

    private static byte[] Flip(byte[] content) => [.. content.Select(b => (byte)~b)];

    private PhoneNotification Message(string text, double days) => new() { Key = "k", AppId = "app", AppName = "App", Title = "Ayşe", Message = text, Date = _time.GetUtcNow().AddDays(days) };

    private NotificationHistory Open() => new(File<List<PastNotification>>(), _time);

    private PrivateFile<T> File<T>()
        where T : class => new(Encrypted, Flip, Flip, Plain);

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 29, 12, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => Now;
    }
}
