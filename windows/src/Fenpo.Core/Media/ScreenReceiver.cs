namespace Fenpo.Core.Media;

/// <summary>
/// A program that receives the iPhone's own screen mirroring. Fenpo brings none (DECISIONS #84): it starts and ends the one
/// the user installed.
/// </summary>
/// <param name="Path">The program.</param>
/// <param name="Arguments">What it is started with.</param>
/// <param name="Name">What the iPhone lists; <see langword="null"/> when the program's own settings decide.</param>
public sealed record ScreenReceiver(string Path, IReadOnlyList<string> Arguments, string? Name)
{
    private const string _tray = "uxplay-windows.exe";
    private const string _plain = "uxplay.exe";

    /// <summary>
    /// Finds it: first the one the user pointed at, then where its installer puts it.
    /// </summary>
    /// <param name="chosen">The user's choice, may be empty.</param>
    /// <param name="programFiles">Windows' folder for programs.</param>
    /// <param name="computer">The PC's name.</param>
    /// <param name="exists">Tells whether a file is there.</param>
    /// <returns>The program; <see langword="null"/> when there is none.</returns>
    public static ScreenReceiver? Find(string chosen, string programFiles, string computer, Func<string, bool> exists)
    {
        var path = new[] { chosen, System.IO.Path.Combine(programFiles, "uxplay-windows", _tray) }.FirstOrDefault(p => IsKnown(p) && exists(p));

        if (path is null)
        {
            return null;
        }

        // The one with a tray icon reads a file of its own; the bare one takes what it is told. A new iPhone replaces the one
        // that shows.
        return System.IO.Path.GetFileName(path).Equals(_plain, StringComparison.OrdinalIgnoreCase)
            ? new ScreenReceiver(path, ["-n", computer, "-nh", "-nohold"], computer)
            : new ScreenReceiver(path, [], null);
    }

    /// <summary>
    /// Tells whether a file is a program Fenpo can start for this: nothing else is ever run.
    /// </summary>
    /// <param name="path">The file.</param>
    /// <returns><see langword="true"/> when it is.</returns>
    public static bool IsKnown(string path)
    {
        var name = System.IO.Path.GetFileName(path);
        return System.IO.Path.IsPathFullyQualified(path) && (name.Equals(_tray, StringComparison.OrdinalIgnoreCase) || name.Equals(_plain, StringComparison.OrdinalIgnoreCase));
    }
}
