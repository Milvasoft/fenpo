namespace Fenpo.Core.Sync;

/// <summary>
/// A folder of the phone and one of the PC that are kept the same.
/// </summary>
/// <param name="Id">Unique.</param>
/// <param name="PhoneId">The phone's device id.</param>
/// <param name="PhonePath">Path the phone gave the folder.</param>
/// <param name="Name">The folder's name on the phone.</param>
/// <param name="PcFolder">The PC's folder.</param>
public sealed record SyncedPair(string Id, string PhoneId, string PhonePath, string Name, string PcFolder);

/// <summary>
/// Why a folder cannot be synced.
/// </summary>
public enum PairProblem
{
    /// <summary>It can.</summary>
    None,

    /// <summary>The PC's folder is a whole drive or belongs to Windows or the user account itself.</summary>
    TooWide,

    /// <summary>One of the two is synced already, or lies in or around one that is.</summary>
    Overlaps,
}

/// <summary>
/// Rules for synced folders.
/// </summary>
public static class SyncedPairs
{
    /// <summary>
    /// Checks a new pair.
    /// </summary>
    /// <param name="pairs">The pairs there are.</param>
    /// <param name="pair">The new one.</param>
    /// <param name="wide">Folders that must not be synced themselves, such as the user's own.</param>
    /// <returns>What is wrong.</returns>
    public static PairProblem Check(IReadOnlyList<SyncedPair> pairs, SyncedPair pair, IEnumerable<string> wide)
    {
        var folder = Plain(pair.PcFolder);

        // Around one of them as well: "C:\Users" holds the user's folder.
        if (Path.GetPathRoot(pair.PcFolder) is not { } root || Plain(root) == folder || wide.Where(w => w.Length > 0).Any(w => Within(Plain(w), folder)))
        {
            return PairProblem.TooWide;
        }

        return pairs.Any(p => Within(Plain(p.PcFolder), folder) || Within(folder, Plain(p.PcFolder)) || (p.PhoneId == pair.PhoneId && (Within(PhonePlain(p.PhonePath), PhonePlain(pair.PhonePath)) || Within(PhonePlain(pair.PhonePath), PhonePlain(p.PhonePath)))))
            ? PairProblem.Overlaps
            : PairProblem.None;
    }

    private static string Plain(string folder) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)).TrimEnd('\\').ToUpperInvariant();

    private static string PhonePlain(string path) => path.TrimEnd('/').Replace('/', '\\');

    private static bool Within(string inner, string outer) => inner == outer || inner.StartsWith(outer + "\\", StringComparison.Ordinal);
}
