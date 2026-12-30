namespace Fenpo.Transport.Share;

/// <summary>
/// Names of files that come from somebody else's device.
/// </summary>
internal static class IncomingName
{
    /// <summary>
    /// Keeps only a file name Windows takes: no folders, so nothing leads out of the incoming folder.
    /// </summary>
    /// <param name="name">What the sender calls the file.</param>
    /// <param name="fallback">Used when nothing is left of it.</param>
    /// <returns>The name.</returns>
    public static string Clean(string name, string fallback)
    {
        var last = Path.GetFileName(name.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries).LastOrDefault() ?? string.Empty);
        last = string.Concat(last.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)).TrimEnd('.', ' ');
        return string.IsNullOrWhiteSpace(last) ? fallback : last.Length > 180 ? Path.GetFileNameWithoutExtension(last)[..150] + (Path.GetExtension(last) is { Length: < 20 } extension ? extension : string.Empty) : last;
    }

    /// <summary>
    /// Finds a path in a folder that is not taken: "name (2).ext" and so on.
    /// </summary>
    /// <param name="folder">Folder.</param>
    /// <param name="name">Clean name.</param>
    /// <returns>The path.</returns>
    public static string UniquePath(string folder, string name)
    {
        var path = Path.Combine(folder, name);

        for (var index = 2; File.Exists(path); index++)
        {
            path = Path.Combine(folder, $"{Path.GetFileNameWithoutExtension(name)} ({index}){Path.GetExtension(name)}");
        }

        return path;
    }
}
