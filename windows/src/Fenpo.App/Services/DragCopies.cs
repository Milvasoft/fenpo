using Microsoft.Extensions.Logging;
using Windows.Storage;

namespace Fenpo.App.Services;

/// <summary>
/// Copies of the phone's files made for a drop on another program. That program reads them after the drop, so they stay
/// for a day and go when Fenpo starts.
/// </summary>
internal static class DragCopies
{
    /// <summary>The kind for photos.</summary>
    public const string Photos = "photos";

    /// <summary>The kind for files and folders.</summary>
    public const string Files = "phone-files";

    private static readonly TimeSpan _keep = TimeSpan.FromDays(1);

    /// <summary>
    /// Names a new folder for one drop.
    /// </summary>
    /// <param name="kind">Kind.</param>
    /// <returns>A path nothing is at yet.</returns>
    public static string NewFolder(string kind) => Path.Combine(ApplicationData.Current.TemporaryFolder.Path, kind, Guid.NewGuid().ToString("N"));

    /// <summary>
    /// Deletes the copies of earlier days.
    /// </summary>
    /// <param name="logger">Logger.</param>
    public static void DropOld(ILogger logger)
    {
        try
        {
            foreach (var kind in new[] { Photos, Files })
            {
                var parent = new DirectoryInfo(Path.Combine(ApplicationData.Current.TemporaryFolder.Path, kind));

                foreach (var folder in parent.Exists ? parent.GetDirectories() : [])
                {
                    if (DateTime.UtcNow - folder.CreationTimeUtc > _keep)
                    {
                        folder.Delete(recursive: true);
                    }
                }
            }
        }
        catch (Exception exception)
        {
            // Another program has one open: next time.
            logger.LogInformation("Old copies stay for now: {Reason}", exception.Message);
        }
    }
}
