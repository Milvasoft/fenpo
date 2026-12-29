namespace Fenpo.Core.Commands;

/// <summary>
/// Something the PC's user lets the phone start. Only <see cref="Id"/>, <see cref="Name"/> and <see cref="Confirm"/>
/// ever leave the PC.
/// </summary>
/// <param name="Id">Stable id.</param>
/// <param name="Name">What the user called it.</param>
/// <param name="Target">Program, file, folder or link; <see cref="PcCommands.Sleep"/> for sleep.</param>
/// <param name="Arguments">Arguments for a program, or empty.</param>
/// <param name="Confirm">Whether the phone asks first.</param>
/// <param name="WhenLocked">Whether it also runs while the PC is locked.</param>
public sealed record PcCommandEntry(string Id, string Name, string Target, string Arguments = "", bool Confirm = false, bool WhenLocked = false);
