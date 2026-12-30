using System.Globalization;

namespace Fenpo.Core.Transfers;

/// <summary>
/// Where the phone's photos go when they come by themselves: a folder for each year with one for each month in it.
/// </summary>
public static class PhotoBackupFolder
{
    /// <summary>
    /// Gets the folder of one item.
    /// </summary>
    /// <param name="root">Backup folder.</param>
    /// <param name="takenAt">When it was taken; null when the phone does not know.</param>
    /// <returns>The folder, such as <c>2026\12</c> under the root.</returns>
    public static string Of(string root, DateTimeOffset? takenAt) => takenAt is { } at
        ? Path.Combine(root, at.LocalDateTime.Year.ToString("0000", CultureInfo.InvariantCulture), at.LocalDateTime.Month.ToString("00", CultureInfo.InvariantCulture))
        : root;

    /// <summary>
    /// Says whether an item is there already, under its own name or numbered ("IMG_1 (2).HEIC").
    /// </summary>
    /// <param name="folder">Folder of the item.</param>
    /// <param name="name">Its name on the phone.</param>
    /// <param name="size">Its size.</param>
    /// <returns>True when a file with this name and size exists.</returns>
    public static bool Has(string folder, string name, ulong size)
    {
        var safe = IncomingFileNames.Safe(name);
        var stem = Path.GetFileNameWithoutExtension(safe);
        var extension = Path.GetExtension(safe);

        for (var number = 1; ; number++)
        {
            var file = new FileInfo(Path.Combine(folder, number == 1 ? safe : $"{stem} ({number}){extension}"));

            if (!file.Exists)
            {
                return false;
            }

            if ((ulong)file.Length == size)
            {
                return true;
            }
        }
    }
}
