using System.Text;
using System.Text.Json;
using Fenpo.Core.Channel;
using Fenpo.Core.Settings;
using Fenpo.Core.Storage;
using Fenpo.Protocol.V1;
using Microsoft.Extensions.Logging.Abstractions;

namespace Fenpo.Core.Tests.Storage;

public sealed class StoredFilesTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "fenpo-tests", Guid.NewGuid().ToString());

    public StoredFilesTests() => Directory.CreateDirectory(_folder);

    private string PathOf(string name) => Path.Combine(_folder, name);

    [Fact]
    public void DamagedFileIsReplacedByItsCopyAndSetAside()
    {
        var path = PathOf("a.txt");
        SafeFile.Write(path, "good one");
        SafeFile.Write(path, "good two");
        File.WriteAllText(path, "cut");

        var (value, state) = SafeFile.Read(path, Good);

        Assert.Equal("good one", value);
        Assert.Equal(StoredFileState.Restored, state);
        Assert.Equal("cut", File.ReadAllText(path + ".damaged"));

        // The next change keeps a good copy, not the damaged file.
        SafeFile.Write(path, "good three");
        Assert.Equal("good one", File.ReadAllText(path + ".bak"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("half of it")]
    public void WithoutACopyADamagedFileIsReported(string content)
    {
        File.WriteAllText(PathOf("a.txt"), content);

        Assert.Equal((null, StoredFileState.Damaged), SafeFile.Read(PathOf("a.txt"), Good));
        Assert.Equal((null, StoredFileState.Missing), SafeFile.Read(PathOf("b.txt"), Good));
    }

    [Fact]
    public void CrashBetweenWritingAndReplacingLeavesTheOldFile()
    {
        SafeFile.Write(PathOf("a.txt"), "good one");
        File.WriteAllText(PathOf("a.txt.tmp"), "go");

        Assert.Equal(("good one", StoredFileState.Good), SafeFile.Read(PathOf("a.txt"), Good));
    }

    [Fact]
    public void FileHeldByAnotherProgramIsNotCalledDamaged()
    {
        SafeFile.Write(PathOf("a.txt"), "good one");
        using var held = new FileStream(PathOf("a.txt"), FileMode.Open, FileAccess.Read, FileShare.None);

        Assert.Equal((null, StoredFileState.Unreadable), SafeFile.Read(PathOf("a.txt"), Good));
        Assert.False(File.Exists(PathOf("a.txt.damaged")));
    }

    [Fact]
    public void SettingsKeepThePcIdWhenTheFileIsCut()
    {
        var path = PathOf("settings.json");
        var store = new JsonSettingsStore(path);
        store.Update(s => s with { PcId = "pc" });
        store.Update(s => s with { Theme = AppTheme.Dark });
        File.WriteAllText(path, File.ReadAllText(path)[..40]);

        var again = new JsonSettingsStore(path);

        Assert.Equal("pc", again.Current.PcId);
        Assert.Equal(StoredFileState.Restored, again.State);
    }

    [Fact]
    public void OneBadPhoneEntryLosesOnlyThatPhone()
    {
        var path = PathOf("phones.json");
        var phones = Phones(path);

        foreach (var id in new[] { "a", "b", "c" })
        {
            phones.Save(new PairedAppDevice(id, $"Phone {id}", [1, 2, 3], "ff", DevicePlatform.Ios));
        }

        var entries = JsonSerializer.Deserialize<List<Dictionary<string, object>>>(File.ReadAllText(path))!;
        entries[1]["ProtectedKey"] = "not base64!";
        File.WriteAllText(path, JsonSerializer.Serialize(entries));

        var again = Phones(path);

        Assert.Equal(["a", "c"], again.All.Select(d => d.DeviceId));
        Assert.Equal([1, 2, 3], again.All[0].BleKey);
        Assert.True(again.PhonesLost);
        Assert.False(phones.PhonesLost);
    }

    [Fact]
    public void CountersNeverRepeatAcrossRestarts()
    {
        var path = PathOf("counters.json");
        var first = Counters(path, paired: true);
        first.Reset("phone");
        var used = Enumerable.Range(0, 1500).Select(_ => first.NextSend("phone")).ToList();

        var second = Counters(path, paired: true);

        Assert.Equal(used.Count, used.Distinct().Count());
        Assert.True(second.NextSend("phone") > used.Max());
        Assert.True(second.TryAcceptReceived("phone", 5));
        Assert.False(Counters(path, paired: true).TryAcceptReceived("phone", 5));
        Assert.False(File.Exists(path + ".bak"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("{\"SendReserved\":{\"pho")]
    public void LostCountersStopTheOldKeyUntilThePhonePairsAgain(string? content)
    {
        var path = PathOf("counters.json");

        if (content is not null)
        {
            File.WriteAllText(path, content);
        }

        var counters = Counters(path, paired: true);

        Assert.True(counters.IsLost("old"));
        Assert.Throws<BleCountersLostException>(() => counters.NextSend("old"));
        Assert.Throws<BleCountersLostException>(() => counters.TryAcceptReceived("old", 9));

        counters.Reset("new");
        var restarted = Counters(path, paired: true);

        Assert.False(restarted.IsLost("new"));
        Assert.Equal(1ul, restarted.NextSend("new"));
        Assert.True(restarted.IsLost("old"));

        restarted.Reset("old");
        Assert.False(restarted.IsLost("old"));
    }

    [Fact]
    public void MissingCountersAreAFreshStartWithoutPairedPhones() => Assert.Equal(1ul, Counters(PathOf("counters.json"), paired: false).NextSend("phone"));

    [Fact]
    public void CountersFromEarlierVersionsGoOn()
    {
        File.WriteAllText(PathOf("counters.json"), "{\"SendReserved\":{\"phone\":1001},\"Received\":{\"phone\":7}}");
        var counters = Counters(PathOf("counters.json"), paired: true);

        Assert.Equal(1002ul, counters.NextSend("phone"));
        Assert.False(counters.TryAcceptReceived("phone", 7));

        // Reset left no entry then.
        Assert.False(counters.IsLost("paired but never used"));
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private static string? Good(byte[] content) => Encoding.UTF8.GetString(content) is var text && text.StartsWith("good", StringComparison.Ordinal) ? text : null;

    private static JsonPairedAppDevices Phones(string path) => new(path, key => [.. key.Reverse()], key => [.. key.Reverse()], NullLogger.Instance);

    private static JsonBleCounters Counters(string path, bool paired) => new(path, () => paired, NullLogger.Instance);
}
