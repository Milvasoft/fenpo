using Fenpo.Protocol.V1;

namespace Fenpo.Core.Commands;

/// <summary>
/// The rules of the commands a phone can start (protocol/README.md, PC commands).
/// </summary>
public static class PcCommands
{
    /// <summary>The target that puts the PC to sleep.</summary>
    public const string Sleep = "fenpo:sleep";

    /// <summary>The target that presses the keys in the arguments (<see cref="CommandKeys"/>).</summary>
    public const string Keys = "fenpo:keys";

    /// <summary>The target that types the text in the arguments.</summary>
    public const string Text = "fenpo:text";

    /// <summary>The target that plays or pauses what the PC plays.</summary>
    public const string PlayPause = "fenpo:play";

    /// <summary>The target that turns the PC's sound off and on.</summary>
    public const string Mute = "fenpo:mute";

    /// <summary>The target that locks the PC.</summary>
    public const string Lock = "fenpo:lock";

    /// <summary>The most commands there can be: the list has to fit a Bluetooth message with ordinary names.</summary>
    public const int Most = 20;

    /// <summary>The longest name.</summary>
    public const int LongestName = 40;

    /// <summary>
    /// Gets the names of the icons both phones can draw (protocol/README.md, PC commands).
    /// </summary>
    public static IReadOnlyList<string> Icons { get; } =
    [
        "terminal", "play", "stop", "folder", "globe", "music", "volume", "mic", "screen", "lock", "moon",
        "power", "camera", "game", "mail", "chat", "code", "print", "star", "home", "light", "keyboard",
    ];

    /// <summary>
    /// Builds what the phone gets to see.
    /// </summary>
    /// <param name="commands">Commands on the PC.</param>
    /// <returns>Ids, names and looks, nothing of what they do.</returns>
    public static PcCommandList ListFor(IReadOnlyList<PcCommandEntry> commands)
    {
        var list = new PcCommandList();
        list.Commands.AddRange(commands.Take(Most).Select(c => new PcCommand { Id = c.Id, Name = c.Name, Confirm = c.Confirm, Icon = c.Icon, Color = c.Color }));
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
    /// <param name="icon">Icon, or empty.</param>
    /// <param name="color">Colour, or 0.</param>
    /// <returns>The entry, or null while something is missing or the keys cannot be read.</returns>
    public static PcCommandEntry? Create(string? id, string name, string target, string arguments, bool confirm, bool whenLocked, string icon = "", uint color = 0)
    {
        var cleanName = name.Trim();
        var cleanTarget = target.Trim().Trim('"').Trim();

        if (cleanName.Length == 0 || cleanTarget.Length == 0 || (cleanTarget == Keys && CommandKeys.Read(arguments) is null) || (cleanTarget == Text && arguments.Length == 0))
        {
            return null;
        }

        return new PcCommandEntry(id ?? Guid.NewGuid().ToString("N"), cleanName.Length > LongestName ? cleanName[..LongestName] : cleanName, cleanTarget, cleanTarget == Text ? arguments : arguments.Trim(), confirm, whenLocked, Icons.Contains(icon) ? icon : string.Empty, color > 8 ? 0 : color);
    }
}
