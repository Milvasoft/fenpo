namespace Fenpo.Core.Commands;

/// <summary>
/// Something the PC's user lets the phone start. What it does (<see cref="Target"/> and
/// <see cref="Arguments"/>) never leaves the PC.
/// </summary>
/// <param name="Id">Stable id.</param>
/// <param name="Name">What the user called it.</param>
/// <param name="Target">Program, file, folder or link; one of the targets in <see cref="PcCommands"/> for what Fenpo does itself.</param>
/// <param name="Arguments">Arguments for a program, the keys or the text, or empty.</param>
/// <param name="Confirm">Whether the phone asks first.</param>
/// <param name="WhenLocked">Whether it also runs while the PC is locked.</param>
/// <param name="Icon">One of <see cref="PcCommands.Icons"/>, or empty.</param>
/// <param name="Color">1 to 8 (protocol/README.md, PC commands), or 0 for the phone's choice.</param>
public sealed record PcCommandEntry(string Id, string Name, string Target, string Arguments = "", bool Confirm = false, bool WhenLocked = false, string Icon = "", uint Color = 0);
