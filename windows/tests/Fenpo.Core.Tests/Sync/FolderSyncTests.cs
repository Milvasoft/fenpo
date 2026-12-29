using System.Text;
using Fenpo.Core.Sync;
using Fenpo.Protocol.V1;
using Google.Protobuf.WellKnownTypes;

namespace Fenpo.Core.Tests.Sync;

public sealed class FolderSyncTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("fenpo-sync").FullName;
    private readonly FakePhone _phone = new();
    private readonly SyncRecord _record = new();
    private readonly List<string> _binned = [];

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public async Task FirstRunBringsBothSidesTogether()
    {
        Pc("a.txt", "from the PC");
        Pc("docs/deep/b.txt", "deep");
        Directory.CreateDirectory(Path.Combine(_root, "empty"));
        _phone.Put("photos/c.jpg", "from the phone");

        var result = await Run();

        Assert.Equal(new SyncResult(SyncEnd.Done, ToPhone: 2, ToPc: 1), result);
        Assert.Equal(["a.txt", "docs/deep/b.txt", "photos/c.jpg"], _phone.Names);
        Assert.Equal("from the phone", Pc("photos/c.jpg"));
        Assert.Contains("empty", _phone.Folders);
        Assert.False(Directory.Exists(Path.Combine(_root, PcFolderScan.Workshop)));
        Assert.Equal(_phone.Files["photos/c.jpg"].At, File.GetLastWriteTimeUtc(Path.Combine(_root, "photos", "c.jpg")));
        await NothingMore();
    }

    [Fact]
    public async Task ChangesGoToTheOtherSide()
    {
        Pc("a.txt", "one");
        _phone.Put("b.txt", "one");
        await Run();
        Pc("a.txt", "one and two");
        _phone.Put("b.txt", "one and two");

        var result = await Run();

        Assert.Equal(new SyncResult(SyncEnd.Done, ToPhone: 1, ToPc: 1), result);
        Assert.Equal("one and two", _phone.Text("a.txt"));
        Assert.Equal("one and two", Pc("b.txt"));
        Assert.Equal(["a.txt", "b.txt"], _phone.Names);
        Assert.Equal(["b.txt"], _binned);
        await NothingMore();
    }

    [Fact]
    public async Task DeletionsGoToTheOtherSideWithTheirFolders()
    {
        Pc("x/a.txt", "a");
        Pc("y/b.txt", "b");
        await Run();
        Directory.Delete(Path.Combine(_root, "x"), recursive: true);
        _phone.Remove("y/b.txt");
        _phone.Folders.Remove("y");

        var result = await Run();

        Assert.Equal(new SyncResult(SyncEnd.Done, Deleted: 2), result);
        Assert.Empty(_phone.Files);
        Assert.Empty(_phone.Folders);
        Assert.Equal(["b.txt"], _binned);
        Assert.False(Directory.Exists(Path.Combine(_root, "y")));
        await NothingMore();
    }

    [Fact]
    public async Task AChangeWeighsMoreThanADeletion()
    {
        Pc("a.txt", "a");
        Pc("b.txt", "b");
        await Run();
        File.Delete(Path.Combine(_root, "a.txt"));
        _phone.Put("a.txt", "a, changed");
        Pc("b.txt", "b, changed");
        _phone.Remove("b.txt");

        await Run();

        Assert.Equal("a, changed", Pc("a.txt"));
        Assert.Equal("b, changed", _phone.Text("b.txt"));
        await NothingMore();
    }

    [Fact]
    public async Task ChangedOnBothSidesIsKeptTwice()
    {
        Pc("plan.txt", "first");
        await Run();
        Pc("plan.txt", "changed on the PC");
        _phone.Put("plan.txt", "changed on the phone");

        var result = await Run();

        Assert.Equal(1, result.Conflicts);
        Assert.Equal("changed on the phone", Pc("plan.txt"));
        Assert.Equal("changed on the PC", Pc("plan (PC).txt"));
        Assert.Equal("changed on the phone", _phone.Text("plan.txt"));
        Assert.Equal("changed on the PC", _phone.Text("plan (PC).txt"));
        Assert.Empty(_binned);
        await NothingMore();
    }

    [Fact]
    public async Task TheSameFileOnBothSidesIsNotKeptTwice()
    {
        Pc("same.txt", "same");
        _phone.Put("same.txt", "same");
        Pc("other.txt", "PC 1");
        _phone.Put("other.txt", "ph 1");

        var result = await Run();

        Assert.Equal(1, result.Conflicts);
        Assert.Equal(["other (PC).txt", "other.txt", "same.txt"], _phone.Names);
        await NothingMore();
    }

    [Fact]
    public async Task OnlyTheTimeChangedOnThePhone()
    {
        Pc("a.txt", "a");
        await Run();
        _phone.Put("a.txt", "a");

        Assert.Equal(new SyncResult(SyncEnd.Done), await Run());
        Assert.Empty(_binned);
        await NothingMore();
    }

    [Fact]
    public async Task ManyDeletionsAreAskedAbout()
    {
        for (var i = 0; i < 12; i++)
        {
            Pc($"{i}.txt", "x");
        }

        await Run();
        Directory.GetFiles(_root).ToList().ForEach(File.Delete);

        Assert.Equal(new SyncResult(SyncEnd.Asks, Deleted: 12), await Run());
        Assert.Equal(12, _phone.Files.Count);
        Assert.Equal(12, (await Run(deleteMany: true)).Deleted);
        Assert.Empty(_phone.Files);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AListThatIsNotWholeDeletesNothing(bool truncated)
    {
        Pc("x/a.txt", "a");
        await Run();
        _phone.Broken = "x";
        _phone.Truncated = truncated;

        Assert.Equal(SyncEnd.NoPhone, (await Run()).End);
        Assert.Equal("a", Pc("x/a.txt"));
    }

    [Fact]
    public async Task HiddenAndUnfinishedFilesStayWhereTheyAre()
    {
        Pc("a.txt", "a");
        Pc(".secret", "s");
        Pc("film.mkv.part", "half");
        await Run();
        File.SetAttributes(Path.Combine(_root, "a.txt"), FileAttributes.Hidden);

        Assert.Equal(new SyncResult(SyncEnd.Done), await Run());
        Assert.Equal(["a.txt"], _phone.Names);
        File.SetAttributes(Path.Combine(_root, "a.txt"), FileAttributes.Normal);
        await NothingMore();
    }

    [Fact]
    public async Task ABrokenReplacementIsRepaired()
    {
        Pc("a.txt", "old");
        Pc("b.txt", "old");
        await Run();
        Pc("a.txt", "newer");
        Pc("b.txt", "newer");
        _phone.LosesAfterSending = 1;

        Assert.Equal(SyncEnd.Partly, (await Run()).End);
        Assert.Contains("a.txt" + PhoneFolderScan.Old, _phone.Names);
        _phone.LosesAfterSending = null;

        Assert.Equal(SyncEnd.Done, (await Run()).End);
        Assert.Equal(["a.txt", "b.txt"], _phone.Names);
        Assert.Equal("newer", _phone.Text("a.txt"));
        Assert.Equal("newer", _phone.Text("b.txt"));
        Assert.Equal("newer", Pc("a.txt"));
        await NothingMore();
    }

    [Fact]
    public async Task AFileThePhoneRenamesIsNotSentForEver()
    {
        Pc("odd.xyz", "odd");
        _phone.Renames = true;

        Assert.Equal(SyncEnd.Partly, (await Run()).End);
        Assert.Empty(_phone.Files);
        Assert.Equal(new SyncResult(SyncEnd.Done), await Run());
        Assert.Equal("odd", Pc("odd.xyz"));

        _phone.Renames = false;
        Pc("odd.xyz", "odd, changed");
        Assert.Equal(1, (await Run()).ToPhone);
    }

    [Fact]
    public async Task AFileInUseWaitsAndTheOthersGo()
    {
        Pc("a.txt", "a");
        Pc("b.txt", "b");

        using (new FileStream(Path.Combine(_root, "a.txt"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.Equal(new SyncResult(SyncEnd.Partly, ToPhone: 1), await Run());
        }

        Assert.Equal(new SyncResult(SyncEnd.Done, ToPhone: 1), await Run());
    }

    [Fact]
    public async Task NamesWindowsCannotHaveAreCounted()
    {
        _phone.Put("a:b.txt", "x");
        _phone.Put("ok.txt", "x");

        Assert.Equal(new SyncResult(SyncEnd.Done, ToPc: 1, LeftOut: 1), await Run());
        await NothingMore(leftOut: 1);
    }

    private async Task NothingMore(int leftOut = 0)
    {
        _phone.Changes = 0;
        Assert.Equal(new SyncResult(SyncEnd.Done, LeftOut: leftOut), await Run());
        Assert.Equal(0, _phone.Changes);
    }

    private Task<SyncResult> Run(bool deleteMany = false) => new FolderSync(_phone, path =>
    {
        _binned.Add(Path.GetFileName(path));
        File.Delete(path);
        return Task.CompletedTask;
    }).RunAsync(_root, "root", _record, () => { }, deleteMany, cancellationToken: TestContext.Current.CancellationToken);

    private string Pc(string path) => File.ReadAllText(Path.Combine(_root, path));

    private void Pc(string path, string text)
    {
        var file = Path.Combine(_root, path);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, text);
    }

    private sealed class FakePhone : ISyncPhone
    {
        private int _clock;

        public Dictionary<string, (byte[] Data, DateTime At)> Files { get; } = [];

        public HashSet<string> Folders { get; } = [];

        public string? Broken { get; set; }

        public bool Truncated { get; set; }

        public bool Renames { get; set; }

        public int? LosesAfterSending { get; set; }

        public int Changes { get; set; }

        public string[] Names => [.. Files.Keys.Order(StringComparer.Ordinal)];

        public string Text(string path) => Encoding.UTF8.GetString(Files[path].Data);

        public void Remove(string path) => Files.Remove(path);

        public void Put(string path, string text) => Put(path, Encoding.UTF8.GetBytes(text));

        public Task<FolderListing?> ListAsync(string path, CancellationToken cancellationToken)
        {
            var folder = Inner(path);

            if ((folder == Broken && !Truncated) || (LosesAfterSending is { } left && left <= 0))
            {
                return Task.FromResult<FolderListing?>(null);
            }

            var listing = new FolderListing { Path = path, Truncated = folder == Broken };
            listing.Entries.AddRange(Folders.Where(f => SyncTree.ParentOf(f) == folder).Select(f => Entry(f)));
            listing.Entries.AddRange(Files.Keys.Where(f => SyncTree.ParentOf(f) == folder).Select(f => Entry(f)));
            return Task.FromResult<FolderListing?>(listing);
        }

        public Task<IReadOnlyList<string>> FetchAsync(IReadOnlyList<string> paths, string folder, CancellationToken cancellationToken)
        {
            var saved = new List<string>();

            foreach (var path in paths.Select(Inner))
            {
                var file = Path.Combine(folder, SyncTree.NameOf(path));
                File.WriteAllBytes(file, Files[path].Data);
                saved.Add(file);
            }

            return Task.FromResult<IReadOnlyList<string>>(saved);
        }

        public Task<bool> SendAsync(IReadOnlyList<string> files, string folder, CancellationToken cancellationToken)
        {
            Changes++;

            foreach (var file in files)
            {
                if (LosesAfterSending is { } left)
                {
                    LosesAfterSending = left - 1;

                    if (left <= 0)
                    {
                        return Task.FromResult(false);
                    }
                }

                var path = SyncTree.Join(Inner(folder), Path.GetFileName(file));
                var stem = path[..^Path.GetExtension(path).Length];

                for (var number = 1; Files.ContainsKey(path) || (Renames && number == 1); number++)
                {
                    path = $"{stem} ({number}){Path.GetExtension(file)}";
                }

                Put(path, File.ReadAllBytes(file));
            }

            return Task.FromResult(true);
        }

        public Task<FolderEntry?> ChangeAsync(FileChangeKind kind, string path, string name)
        {
            Changes++;
            var at = Inner(path);

            switch (kind)
            {
                case FileChangeKind.Delete:
                    return Task.FromResult(Files.Remove(at) || Folders.Remove(at) ? new FolderEntry() : null);
                case FileChangeKind.CreateFolder:
                    Folders.Add(SyncTree.Join(at, name));
                    return Task.FromResult<FolderEntry?>(Entry(SyncTree.Join(at, name)));
                default:
                    var to = SyncTree.Join(SyncTree.ParentOf(at), name);

                    if (!Files.Remove(at, out var file) || Files.ContainsKey(to))
                    {
                        return Task.FromResult<FolderEntry?>(null);
                    }

                    Files[to] = file;
                    return Task.FromResult<FolderEntry?>(Entry(to));
            }
        }

        // The phone's own path for an item says nothing about where it is.
        private static string Inner(string path) => path == "root" ? string.Empty : Encoding.UTF8.GetString(Convert.FromHexString(path));

        private void Put(string path, byte[] data)
        {
            Files[path] = (data, new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddMinutes(++_clock));

            for (var folder = SyncTree.ParentOf(path); folder.Length > 0; folder = SyncTree.ParentOf(folder))
            {
                Folders.Add(folder);
            }
        }

        private FolderEntry Entry(string path) => Files.TryGetValue(path, out var file)
            ? new FolderEntry { Name = SyncTree.NameOf(path), Path = Convert.ToHexString(Encoding.UTF8.GetBytes(path)), Size = (ulong)file.Data.Length, ModifiedAt = Timestamp.FromDateTime(file.At) }
            : new FolderEntry { Name = SyncTree.NameOf(path), Path = Convert.ToHexString(Encoding.UTF8.GetBytes(path)), IsFolder = true };
    }
}
