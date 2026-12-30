using Fenpo.Core.Transfers;

namespace Fenpo.Core.Sync;

/// <summary>
/// Reads the PC's side of a synced folder.
/// </summary>
public static class PcFolderScan
{
    /// <summary>
    /// Folder inside the synced one where files arrive before they take their place.
    /// </summary>
    public const string Workshop = ".fenpo-sync";

    // More than anybody wants to have on a phone and here; reading it every few minutes would be felt.
    internal const int MostFiles = 20_000;
    internal const int MostDepth = 40;

    private static readonly HashSet<string> _unwanted = new(StringComparer.OrdinalIgnoreCase) { ".tmp", ".crdownload", ".part", ".partial", ".download", ".fenpo-part", PhoneFolderScan.Old };

    /// <summary>
    /// Reads the folder.
    /// </summary>
    /// <param name="root">The folder.</param>
    /// <returns>What is in it.</returns>
    /// <exception cref="IOException">A folder in it cannot be read, or it is too large.</exception>
    /// <exception cref="UnauthorizedAccessException">A folder in it cannot be read.</exception>
    public static SyncTree Read(string root)
    {
        var tree = new SyncTree();
        Read(new DirectoryInfo(root), string.Empty, tree, 0);
        return tree;
    }

    /// <summary>
    /// Gets a value indicating whether a name can be synced: both sides show it and can have it.
    /// </summary>
    /// <param name="name">A file's or folder's name.</param>
    /// <returns>True when it can.</returns>
    public static bool Takes(string name) => name.Length > 0 && name[0] != '.' && !name.StartsWith("~$", StringComparison.Ordinal) && IncomingFileNames.Safe(name) == name && !_unwanted.Contains(Path.GetExtension(name));

    /// <summary>
    /// Gets how a file is now.
    /// </summary>
    /// <param name="path">The file.</param>
    /// <returns>Size and time, or null when it is not there.</returns>
    public static SyncStamp? Stamp(string path) => new FileInfo(path) is { Exists: true } file ? Stamp(file) : null;

    private static SyncStamp Stamp(FileInfo file) => new(file.Length, new DateTimeOffset(file.LastWriteTimeUtc).ToUnixTimeMilliseconds());

    private static void Read(DirectoryInfo folder, string path, SyncTree tree, int depth)
    {
        if (depth > MostDepth)
        {
            throw new IOException("The folder is nested too deep");
        }

        foreach (var item in folder.EnumerateFileSystemInfos())
        {
            if ((item.Attributes & (FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint)) != 0 || !Takes(item.Name))
            {
                if (item.Name != Workshop)
                {
                    tree.Kept.Add(path);
                    tree.Ignored.Add(SyncTree.Join(path, item.Name));
                }

                continue;
            }

            var inner = SyncTree.Join(path, item.Name);

            if (item is DirectoryInfo directory)
            {
                tree.Folders.Add(inner);
                Read(directory, inner, tree, depth + 1);
            }
            else if (item is FileInfo file)
            {
                tree.Files[inner] = Stamp(file);

                if (tree.Files.Count > MostFiles)
                {
                    throw new SyncTooLargeException();
                }
            }
        }
    }
}

/// <summary>
/// A synced folder has more files than Fenpo keeps in step.
/// </summary>
public sealed class SyncTooLargeException : IOException
{
    /// <summary>
    /// Initializes a new instance of the <see cref="SyncTooLargeException"/> class.
    /// </summary>
    public SyncTooLargeException()
        : base("The folder has too many files")
    {
    }
}
