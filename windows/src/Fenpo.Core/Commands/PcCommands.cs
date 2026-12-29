using Fenpo.Protocol.V1;

namespace Fenpo.Core.Commands;

/// <summary>
/// The rules of the commands a phone can start (protocol/README.md, PC commands).
/// </summary>
public static class PcCommands
{
    /// <summary>The target that puts the PC to sleep.</summary>
    public const string Sleep = "fenpo:sleep";

    /// <summary>The most commands there can be: the list has to fit a Bluetooth message with ordinary names.</summary>
    public const int Most = 20;

    /// <summary>The longest name.</summary>
    public const int LongestName = 40;

    /// <summary>
    /// Builds what the phone gets to see.
    /// </summary>
    /// <param name="commands">Commands on the PC.</param>
    /// <returns>Ids and names, nothing of what they do.</returns>
    public static PcCommandList ListFor(IReadOnlyList<PcCommandEntry> commands)
    {
        var list = new PcCommandList();
        list.Commands.AddRange(commands.Take(Most).Select(c => new PcCommand { Id = c.Id, Name = c.Name, Confirm = c.Confirm }));
        return list;
    }

    /// <summary>
    /// Decides about a request from the phone.
    /// </summary>
    /// <param name="commands">Commands on the PC.</param>
    /// <param name="id">Id from the phone.</param>
    /// <param name="locked">Whether the PC is locked.</param>
    /// <returns>The command to start, or why not.</returns>
    public static (PcCommandEntry? Command, PcCommandOutcome Outcome) Decide(IReadOnlyList<PcCommandEntry> commands, string id, bool locked) => commands.FirstOrDefault(c => c.Id == id) switch
    {
        null => (null, PcCommandOutcome.Unknown),
        { WhenLocked: false } when locked => (null, PcCommandOutcome.Locked),
        var command => (command, PcCommandOutcome.Started),
    };

    /// <summary>
    /// Makes an entry from what the user typed.
    /// </summary>
    /// <param name="id">Id of the entry that is edited, or null for a new one.</param>
    /// <param name="name">Name.</param>
    /// <param name="target">Program, file, folder or link; quotes around it are taken off.</param>
    /// <param name="arguments">Arguments.</param>
    /// <param name="confirm">Whether the phone asks first.</param>
    /// <param name="whenLocked">Whether it also runs while the PC is locked.</param>
    /// <returns>The entry, or null while the name or the target is missing.</returns>
    public static PcCommandEntry? Create(string? id, string name, string target, string arguments, bool confirm, bool whenLocked)
    {
        var cleanName = name.Trim();
        var cleanTarget = target.Trim().Trim('"').Trim();

        if (cleanName.Length == 0 || cleanTarget.Length == 0)
        {
            return null;
        }

        return new PcCommandEntry(id ?? Guid.NewGuid().ToString("N"), cleanName.Length > LongestName ? cleanName[..LongestName] : cleanName, cleanTarget, arguments.Trim(), confirm, whenLocked);
    }
}
