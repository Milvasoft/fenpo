namespace Fenpo.Core.Sync;

/// <summary>
/// A file as one side has it.
/// </summary>
/// <param name="Size">Bytes.</param>
/// <param name="Modified">Last change in milliseconds since 1970; 0 when that side does not say.</param>
public readonly record struct SyncStamp(long Size, long Modified);

/// <summary>
/// The files and folders below a synced folder on one side. Paths are relative with "/" between parts; upper and lower
/// case are the same, as on Windows and in a phone's shared storage.
/// </summary>
public sealed class SyncTree
{
    /// <summary>
    /// Gets the files.
    /// </summary>
    public Dictionary<string, SyncStamp> Files { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Gets the folders, without the synced one itself.
    /// </summary>
    public HashSet<string> Folders { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Gets the folders that hold something Fenpo leaves alone, such as hidden files. They are never deleted.
    /// </summary>
    public HashSet<string> Kept { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Gets what is there and not synced: hidden items and links. It is not missing, so nothing happens to it.
    /// </summary>
    public HashSet<string> Ignored { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Gets a value indicating whether a path or a folder it is in is not synced.
    /// </summary>
    /// <param name="path">The path.</param>
    /// <returns>True when it is left alone.</returns>
    public bool Ignores(string path)
    {
        for (; path.Length > 0; path = ParentOf(path))
        {
            if (Ignored.Contains(path))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Gets how many files are left out because the other side could not have them under their name.
    /// </summary>
    public int LeftOut { get; internal set; }

    /// <summary>
    /// Gets the folder a path is in.
    /// </summary>
    /// <param name="path">A path.</param>
    /// <returns>The folder; empty for the synced folder itself.</returns>
    public static string ParentOf(string path) => path.LastIndexOf('/') is var at and > 0 ? path[..at] : string.Empty;

    /// <summary>
    /// Gets a path's last part.
    /// </summary>
    /// <param name="path">A path.</param>
    /// <returns>The name.</returns>
    public static string NameOf(string path) => path[(path.LastIndexOf('/') + 1)..];

    /// <summary>
    /// Puts a name behind a folder's path.
    /// </summary>
    /// <param name="folder">The folder; empty for the synced folder itself.</param>
    /// <param name="name">The name.</param>
    /// <returns>The path.</returns>
    public static string Join(string folder, string name) => folder.Length == 0 ? name : $"{folder}/{name}";
}

/// <summary>
/// What both sides had when they were last the same.
/// </summary>
public sealed class SyncRecord
{
    /// <summary>
    /// Gets or sets the files that were the same on both sides.
    /// </summary>
    public Dictionary<string, SyncedFile> Files { get; set; } = [];

    /// <summary>
    /// Gets or sets the folders both sides had.
    /// </summary>
    public HashSet<string> Folders { get; set; } = [];

    /// <summary>
    /// Gets or sets files of the PC that the phone did not take under their name. They are tried again once they change.
    /// </summary>
    public Dictionary<string, SyncStamp> Refused { get; set; } = [];

    /// <summary>
    /// Makes the names compare as Windows does; a file that was read back does not.
    /// </summary>
    /// <returns>The same record.</returns>
    public SyncRecord Ready()
    {
        Files = new Dictionary<string, SyncedFile>(Files, StringComparer.OrdinalIgnoreCase);
        Folders = new HashSet<string>(Folders, StringComparer.OrdinalIgnoreCase);
        Refused = new Dictionary<string, SyncStamp>(Refused, StringComparer.OrdinalIgnoreCase);
        return this;
    }
}

/// <summary>
/// A file that was the same on both sides.
/// </summary>
/// <param name="Pc">As the PC had it.</param>
/// <param name="Phone">As the phone had it.</param>
public readonly record struct SyncedFile(SyncStamp Pc, SyncStamp Phone);
