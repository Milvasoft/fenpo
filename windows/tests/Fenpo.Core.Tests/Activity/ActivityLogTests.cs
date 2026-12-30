using Fenpo.Core.Activity;
using Fenpo.Core.Storage;

namespace Fenpo.Core.Tests.Activity;

public sealed class ActivityLogTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("fenpo-activity").FullName;
    private readonly Clock _time = new();

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public void LinesAreKeptForAMonth()
    {
        var log = Open();
        log.Add(ActivityKind.FilesSent, "Pixel", "a.pdf", 1);
        _time.Now += TimeSpan.FromDays(20);
        log.Add(ActivityKind.CommandRun, "Pixel", "Müzik");

        Assert.Equal([ActivityKind.CommandRun, ActivityKind.FilesSent], Open().Entries.Select(e => e.Kind));
        _time.Now += TimeSpan.FromDays(11);
        Assert.Equal("Müzik", Assert.Single(Open().Entries).Detail);
        log.Clear();
        Assert.Empty(Open().Entries);
    }

    [Fact]
    public void AShortGapInTheConnectionIsNotWorthALine()
    {
        var log = Open();
        log.Add(ActivityKind.Connected, "Pixel");
        log.Add(ActivityKind.Connected, "Pixel");
        log.Add(ActivityKind.Disconnected, "Pixel");
        _time.Now += TimeSpan.FromMinutes(1);
        log.Add(ActivityKind.Connected, "Pixel");
        Assert.Equal([ActivityKind.Connected], log.Entries.Select(e => e.Kind));

        log.Add(ActivityKind.Disconnected, "Pixel");
        log.Add(ActivityKind.Connected, "iPhone");
        _time.Now += TimeSpan.FromHours(1);
        log.Add(ActivityKind.Connected, "Pixel");
        Assert.Equal(["Pixel", "iPhone", "Pixel", "Pixel"], log.Entries.Select(e => e.Phone));
    }

    [Fact]
    public void TheListDoesNotGrowForever()
    {
        var log = Open();

        for (var i = 0; i < 520; i++)
        {
            log.Add(ActivityKind.FilesSent, "Pixel", $"{i}", 1);
        }

        Assert.Equal((500, "519"), (log.Entries.Count, log.Entries[0].Detail));
    }

    private ActivityLog Open() => new(new PrivateFile<List<ActivityEntry>>(Path.Combine(_folder, "log"), b => b, b => b), _time);

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 30, 12, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => Now;
    }
}
