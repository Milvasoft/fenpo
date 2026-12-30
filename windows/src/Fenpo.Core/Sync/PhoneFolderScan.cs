using Fenpo.Protocol.V1;

namespace Fenpo.Core.Sync;

/// <summary>
/// The phone, as a synced folder needs it. Everything returns null or false when the phone does not answer.
/// </summary>
public interface ISyncPhone
{
    /// <summary>Lists a folder.</summary>
    /// <param name="path">The phone's path.</param>
    /// <param name="cancellationToken">Ends the wait.</param>
    /// <returns>What is in it, or null.</returns>
    Task<FolderListing?> ListAsync(string path, CancellationToken cancellationToken);

    /// <summary>Fetches files into a folder of the PC.</summary>
    /// <param name="paths">The phone's paths.</param>
    /// <param name="folder">An empty folder.</param>
    /// <param name="cancellationToken">Ends the transfer.</param>
    /// <returns>Where the files are that came.</returns>
    Task<IReadOnlyList<string>> FetchAsync(IReadOnlyList<string> paths, string folder, CancellationToken cancellationToken);

    /// <summary>Sends files into a folder of the phone and waits for the end.</summary>
    /// <param name="files">Files of the PC.</param>
    /// <param name="folder">The phone's path.</param>
    /// <param name="cancellationToken">Ends the transfer.</param>
    /// <returns>True when all went.</returns>
    Task<bool> SendAsync(IReadOnlyList<string> files, string folder, CancellationToken cancellationToken);

    /// <summary>Deletes, renames or creates.</summary>
    /// <param name="kind">What to do.</param>
    /// <param name="path">The phone's path.</param>
    /// <param name="name">The new name.</param>
    /// <returns>The item as it is now, or null when it was not done.</returns>
    Task<FolderEntry?> ChangeAsync(FileChangeKind kind, string path, string name);
}

/// <summary>
/// The phone's side of a synced folder with the paths the phone knows its items by.
/// </summary>
public sealed class PhoneFolderScan
{
    /// <summary>
    /// End of the name a file of the phone has while its new version is on the way.
    /// </summary>
    public const string Old = ".fenpo-old";

    private PhoneFolderScan(string root) => Paths[string.Empty] = root;

    /// <summary>
    /// Gets what is in the folder.
    /// </summary>
    public SyncTree Tree { get; } = new();

    /// <summary>
    /// Gets the phone's path for every relative one.
    /// </summary>
    public Dictionary<string, string> Paths { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Reads the folder with everything below. A part that cannot be read makes the whole useless: what is missing would
    /// look deleted.
    /// </summary>
    /// <param name="phone">The phone.</param>
    /// <param name="root">The phone's path.</param>
    /// <param name="cancellationToken">Ends it.</param>
    /// <returns>The phone's side, or null.</returns>
    public static async Task<PhoneFolderScan?> ReadAsync(ISyncPhone phone, string root, CancellationToken cancellationToken)
    {
        var scan = new PhoneFolderScan(root);
        return await scan.ReadAsync(phone, root, string.Empty, 0, cancellationToken) ? scan : null;
    }

    /// <summary>
    /// Turns a phone's entry into size and time.
    /// </summary>
    /// <param name="entry">The entry.</param>
    /// <returns>Its stamp.</returns>
    public static SyncStamp Stamp(FolderEntry entry) => new((long)entry.Size, entry.ModifiedAt is { } at ? at.ToDateTimeOffset().ToUnixTimeMilliseconds() : 0);

    private async Task<bool> ReadAsync(ISyncPhone phone, string path, string relative, int depth, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (depth > PcFolderScan.MostDepth || await phone.ListAsync(path, cancellationToken) is not { Truncated: false } listing)
        {
            return false;
        }

        if (listing.LeftOut > 0)
        {
            Tree.Kept.Add(relative);
        }

        var entries = await RecoverAsync(phone, listing.Entries);

        if (entries is null)
        {
            return false;
        }

        foreach (var entry in entries)
        {
            var inner = SyncTree.Join(relative, entry.Name);

            if (!PcFolderScan.Takes(entry.Name) || !Paths.TryAdd(inner, entry.Path))
            {
                Tree.Kept.Add(relative);
                Tree.LeftOut++;
                continue;
            }

            if (!entry.IsFolder)
            {
                Tree.Files[inner] = Stamp(entry);

                if (Tree.Files.Count > PcFolderScan.MostFiles)
                {
                    throw new SyncTooLargeException();
                }

                continue;
            }

            Tree.Folders.Add(inner);

            if (!await ReadAsync(phone, entry.Path, inner, depth + 1, cancellationToken))
            {
                return false;
            }
        }

        return true;
    }

    // The connection broke while a file was replaced: with its new version there the old one goes, else it gets its name back.
    private static async Task<List<FolderEntry>?> RecoverAsync(ISyncPhone phone, IEnumerable<FolderEntry> entries)
    {
        var list = entries.ToList();

        foreach (var old in list.Where(e => !e.IsFolder && e.Name.EndsWith(Old, StringComparison.OrdinalIgnoreCase)).ToList())
        {
            var name = old.Name[..^Old.Length];
            list.Remove(old);

            if (list.Any(e => e.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
            {
                await phone.ChangeAsync(FileChangeKind.Delete, old.Path, string.Empty);
            }
            else if (await phone.ChangeAsync(FileChangeKind.Rename, old.Path, name) is { } back)
            {
                list.Add(back);
            }
            else
            {
                return null;
            }
        }

        return list;
    }
}
