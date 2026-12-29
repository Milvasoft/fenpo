using Fenpo.Core.Commands;
using Fenpo.Protocol.V1;

namespace Fenpo.Core.Tests.Commands;

public sealed class PcCommandsTests
{
    private static readonly PcCommandEntry[] _commands =
    [
        new("1", "Müzik", @"C:\music.exe", "--play secret"),
        new("2", "Kapat", "shutdown.exe", "/s", Confirm: true, WhenLocked: true),
    ];

    [Theory]
    [InlineData("1", false, PcCommandOutcome.Started)]
    [InlineData("1", true, PcCommandOutcome.Locked)]
    [InlineData("2", true, PcCommandOutcome.Started)]
    [InlineData("3", false, PcCommandOutcome.Unknown)]
    [InlineData("", true, PcCommandOutcome.Unknown)]
    [InlineData(@"C:\music.exe", false, PcCommandOutcome.Unknown)]
    public void OnlyWhatIsAllowedRuns(string id, bool locked, PcCommandOutcome expected)
    {
        var (command, outcome) = PcCommands.Decide(_commands, id, locked);

        Assert.Equal(expected, outcome);
        Assert.Equal(expected == PcCommandOutcome.Started, command is not null);
    }

    [Fact]
    public void ThePhoneNeverSeesWhatACommandDoes()
    {
        var list = PcCommands.ListFor(_commands);

        Assert.Equal(["Müzik", "Kapat"], list.Commands.Select(c => c.Name));
        Assert.Equal([false, true], list.Commands.Select(c => c.Confirm));
        Assert.DoesNotContain("music.exe", list.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("secret", list.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void TheListHasALimit() => Assert.Equal(PcCommands.Most, PcCommands.ListFor([.. Enumerable.Range(0, 50).Select(i => new PcCommandEntry($"{i}", "x", "y"))]).Commands.Count);

    [Theory]
    [InlineData("", "a.exe", false)]
    [InlineData("  ", "a.exe", false)]
    [InlineData("A", " \"\" ", false)]
    [InlineData(" A ", "\"C:\\Program Files\\a.exe\"", true)]
    public void NameAndTargetAreNeeded(string name, string target, bool valid)
    {
        var entry = PcCommands.Create(null, name, target, " -x ", confirm: false, whenLocked: false);

        Assert.Equal(valid, entry is not null);

        if (entry is not null)
        {
            Assert.Equal(("A", @"C:\Program Files\a.exe", "-x"), (entry.Name, entry.Target, entry.Arguments));
            Assert.Equal("7", PcCommands.Create("7", name, target, "", false, false)?.Id);
        }
    }
}
