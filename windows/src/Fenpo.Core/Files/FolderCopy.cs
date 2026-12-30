using Fenpo.Core.Transfers;
using Fenpo.Protocol.V1;

namespace Fenpo.Core.Files;

/// <summary>
/// What became of a copied folder.
/// </summary>
/// <param name="Path">The new folder on the PC.</param>
/// <param name="Copied">Files that arrived.</param>
/// <param name="Complete">False when a file or a folder in it did not come.</param>
/// <param name="LeftOut">What the phone cannot give at all: hidden files, documents without a file.</param>
public sealed record FolderCopyResult(string Path, int Copied, bool Complete, int LeftOut = 0);

/// <summary>
/// Copies a folder of the phone with everything in it to the PC: the phone gives listings and files, the PC makes the
/// folders. What does not come is left out and reported; the rest goes on.
/// </summary>
/// <param name="list">Lists a folder by its path; null when the phone did not answer or the folder is gone.</param>
/// <param name="fetch">Copies files, by their paths, into a folder on the PC; answers how many arrived.</param>
public sealed class FolderCopy(Func<string, CancellationToken, Task<FolderListing?>> list, Func<IReadOnlyList<string>, string, CancellationToken, Task<int>> fetch)
{
    /// <summary>
    /// Files asked for in one transfer (files.proto FileFetch).
    /// </summary>
    public const int FilesAtOnce = 100;

    // Deeper than anybody nests folders; a storage app that lists a folder inside itself ends here.
    private const int _maxDepth = 40;

    private readonly Func<string, CancellationToken, Task<FolderListing?>> _list = list;
    private readonly Func<IReadOnlyList<string>, string, CancellationToken, Task<int>> _fetch = fetch;

    /// <summary>
    /// Copies one folder.
    /// </summary>
    /// <param name="folder">The phone's folder.</param>
    /// <param name="target">Folder on the PC the copy is made in, under a name that is free.</param>
    /// <param name="progress">Called with the number of files that arrived so far.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Where it is and whether all of it came.</returns>
    /// <exception cref="IOException">The folder could not be made on the PC.</exception>
    public async Task<FolderCopyResult> RunAsync(FolderEntry folder, string target, Action<int>? progress = null, CancellationToken cancellationToken = default)
    {
        var copied = 0;
        var complete = true;
        var leftOut = 0;

        async Task CopyAsync(string path, string into, int depth)
        {
            if (depth > _maxDepth || await _list(path, cancellationToken) is not { } listing)
            {
                complete = false;
                return;
            }

            complete &= !listing.Truncated;
            leftOut += (int)listing.LeftOut;

            foreach (var files in listing.Entries.Where(e => !e.IsFolder).Select(e => e.Path).Chunk(FilesAtOnce))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var arrived = await _fetch(files, into, cancellationToken);
                copied += arrived;
                complete &= arrived == files.Length;
                progress?.Invoke(copied);
            }

            foreach (var inner in listing.Entries.Where(e => e.IsFolder))
            {
                cancellationToken.ThrowIfCancellationRequested();

                try
                {
                    await CopyAsync(inner.Path, Make(into, inner.Name), depth + 1);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    // Too long a path for Windows, for example.
                    complete = false;
                }
            }
        }

        var root = Make(target, folder.Name);
        await CopyAsync(folder.Path, root, 0);
        return new FolderCopyResult(root, copied, complete, leftOut);
    }

    // The phone chooses the name, so it is made safe; never into a folder that is there already.
    private static string Make(string parent, string name)
    {
        var safe = IncomingFileNames.Safe(name);
        var path = Path.Combine(parent, safe);

        for (var number = 2; Path.Exists(path); number++)
        {
            path = Path.Combine(parent, $"{safe} ({number})");
        }

        return Directory.CreateDirectory(path).FullName;
    }
}
