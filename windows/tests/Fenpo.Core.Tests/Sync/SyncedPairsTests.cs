using Fenpo.Core.Sync;

namespace Fenpo.Core.Tests.Sync;

public sealed class SyncedPairsTests
{
    private static readonly SyncedPair _known = new("1", "phone", "ab12/primary:Documents", "Documents", @"C:\Users\me\Documents\Phone");

    [Theory]
    [InlineData(@"D:\", "x/primary:Work", PairProblem.TooWide)]
    [InlineData(@"C:\Users", "x/primary:Work", PairProblem.TooWide)]
    [InlineData(@"C:\Users\me\", "x/primary:Work", PairProblem.TooWide)]
    [InlineData(@"C:\Users\me\Documents", "x/primary:Work", PairProblem.Overlaps)]
    [InlineData(@"c:\users\me\documents\phone\Inner", "x/primary:Work", PairProblem.Overlaps)]
    [InlineData(@"D:\Work", "ab12/primary:Documents/Inner", PairProblem.Overlaps)]
    [InlineData(@"D:\Work", "ab12/primary:Documents", PairProblem.Overlaps)]
    [InlineData(@"D:\Work", "ab12/primary:Documents2", PairProblem.None)]
    [InlineData(@"C:\Users\me\Documents\Phone 2", "x/primary:Work", PairProblem.None)]
    public void PairsMustNotOverlap(string folder, string phonePath, PairProblem expected)
    {
        Assert.Equal(expected, SyncedPairs.Check([_known], new SyncedPair("2", "phone", phonePath, "x", folder), [@"C:\Users\me", @"C:\Windows"]));
    }

    [Fact]
    public void AnotherPhoneMayUseTheSamePath()
    {
        Assert.Equal(PairProblem.None, SyncedPairs.Check([_known], new SyncedPair("2", "other", _known.PhonePath, "x", @"D:\Work"), []));
    }
}
