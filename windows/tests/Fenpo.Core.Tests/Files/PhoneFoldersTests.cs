using Fenpo.Core.Channel;
using Fenpo.Core.Files;
using Fenpo.Protocol.V1;

namespace Fenpo.Core.Tests.Files;

public sealed class PhoneFoldersTests : IDisposable
{
    private readonly string _target = Directory.CreateTempSubdirectory("fenpo-copy").FullName;
    private readonly Dictionary<string, FolderListing> _phone = [];
    private readonly List<int> _asked = [];

    public void Dispose() => Directory.Delete(_target, recursive: true);

    private static FolderEntry Entry(string path, bool isFolder = false, string? name = null) => new() { Path = path, Name = name ?? path[(path.LastIndexOf('/') + 1)..], IsFolder = isFolder };

    private void Folder(string path, params FolderEntry[] entries)
    {
        var listing = new FolderListing { Path = path };
        listing.Entries.AddRange(entries);
        _phone[path] = listing;
    }

    private Task<FolderCopyResult> CopyAsync(string path, string? name = null, bool cancelled = false)
    {
        var copy = new FolderCopy(
            (p, token) => Task.FromResult(_phone.GetValueOrDefault(p)),
            (paths, into, token) =>
            {
                _asked.Add(paths.Count);

                // What is called "gone" does not come.
                var there = paths.Where(p => !p.Contains("gone", StringComparison.Ordinal)).ToList();
                there.ForEach(p => File.WriteAllText(Path.Combine(into, p[(p.LastIndexOf('/') + 1)..]), p));
                return Task.FromResult(there.Count);
            });
        return copy.RunAsync(Entry(path, isFolder: true, name), _target, cancellationToken: new CancellationToken(cancelled));
    }

    [Fact]
    public async Task AFolderComesWithEverythingInIt()
    {
        Folder("k/A", Entry("k/A/B", isFolder: true), Entry("k/A/1.txt"), Entry("k/A/2.txt"));
        Folder("k/A/B", Entry("k/A/B/C", isFolder: true), Entry("k/A/B/3.txt"));
        Folder("k/A/B/C");
        var result = await CopyAsync("k/A");
        Assert.Equal(new FolderCopyResult(Path.Combine(_target, "A"), 3, true), result);
        Assert.Equal("k/A/B/3.txt", File.ReadAllText(Path.Combine(_target, "A", "B", "3.txt")));
        Assert.True(Directory.Exists(Path.Combine(_target, "A", "B", "C")));
    }

    [Fact]
    public async Task WhatDoesNotComeIsReportedAndTheRestGoesOn()
    {
        Folder("k/A", Entry("k/A/gone.txt"), Entry("k/A/1.txt"), Entry("k/A/Lost", isFolder: true), Entry("k/A/Z", isFolder: true));
        Folder("k/A/Z", Entry("k/A/Z/2.txt"));
        var result = await CopyAsync("k/A");
        Assert.Equal((2, false), (result.Copied, result.Complete));
        Assert.True(File.Exists(Path.Combine(_target, "A", "Z", "2.txt")));
    }

    [Fact]
    public async Task WhatThePhoneCannotGiveIsCounted()
    {
        Folder("k/A", Entry("k/A/1.txt"), Entry("k/A/B", isFolder: true));
        Folder("k/A/B");
        _phone["k/A"].LeftOut = 2;
        _phone["k/A/B"].LeftOut = 1;
        var result = await CopyAsync("k/A");
        Assert.Equal((1, true, 3), (result.Copied, result.Complete, result.LeftOut));
    }

    [Fact]
    public async Task ManyFilesAreAskedForInParts()
    {
        Folder("k/A", [.. Enumerable.Range(0, 250).Select(i => Entry($"k/A/{i}.txt"))]);
        Assert.Equal(250, (await CopyAsync("k/A")).Copied);
        Assert.Equal([100, 100, 50], _asked);
    }

    [Fact]
    public async Task ACopyNeverGoesIntoAFolderThatIsThere()
    {
        Directory.CreateDirectory(Path.Combine(_target, "A"));
        Folder("k/A", Entry("k/A/1.txt"));
        Assert.Equal(Path.Combine(_target, "A (2)"), (await CopyAsync("k/A")).Path);
        Assert.Empty(Directory.GetFiles(Path.Combine(_target, "A")));
    }

    [Theory]
    [InlineData("..")]
    [InlineData("../../x")]
    [InlineData("C:\\Windows")]
    [InlineData("a:b")]
    [InlineData("CON")]
    public async Task TheNameOfTheFolderCannotLeadOutOfTheTarget(string name)
    {
        Folder("k/A", Entry("k/A/1.txt"));
        var result = await CopyAsync("k/A", name);
        Assert.Equal(_target, Path.GetDirectoryName(result.Path));
        Assert.True(File.Exists(Path.Combine(result.Path, "1.txt")));
    }

    [Fact]
    public async Task AFolderThatContainsItselfEnds()
    {
        Folder("k", Entry("k", isFolder: true, "a"));
        Assert.False((await CopyAsync("k")).Complete);
    }

    [Fact]
    public async Task CancellingStopsTheCopy()
    {
        Folder("k/A", Entry("k/A/1.txt"));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => CopyAsync("k/A", cancelled: true));
    }

    [Fact]
    public void AListingStaysBelowOneMessage()
    {
        var listing = new FolderListing();
        FolderListings.Fill(listing, Enumerable.Range(0, 5_000).Select(i => Entry(new string('ş', 100) + i)));
        Assert.True(listing.Truncated);
        Assert.InRange(new Envelope { FolderListing = listing }.CalculateSize(), FolderListings.MaxBytes / 2, EnvelopeFraming.MaxLength);

        var small = new FolderListing();
        FolderListings.Fill(small, [Entry("a"), Entry("b")]);
        Assert.Equal((2, false), (small.Entries.Count, small.Truncated));
    }
}
