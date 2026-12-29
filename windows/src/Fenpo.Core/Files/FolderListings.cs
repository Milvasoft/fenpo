using Fenpo.Protocol.V1;

namespace Fenpo.Core.Files;

/// <summary>
/// Folder listings that fit into one message (files.proto FolderListing.truncated).
/// </summary>
public static class FolderListings
{
    /// <summary>
    /// How many bytes of entries one listing holds; the message itself may be 1 MiB (EnvelopeFraming).
    /// </summary>
    public const int MaxBytes = 900_000;

    // Protobuf puts a tag and a length before each entry.
    private const int _perEntry = 8;

    /// <summary>
    /// Adds entries as long as they fit, and marks the listing as truncated when some did not.
    /// </summary>
    /// <param name="listing">Listing to fill.</param>
    /// <param name="entries">Entries, in the order that matters most.</param>
    /// <param name="maxBytes">Limit.</param>
    public static void Fill(FolderListing listing, IEnumerable<FolderEntry> entries, int maxBytes = MaxBytes)
    {
        var bytes = 0;

        foreach (var entry in entries)
        {
            bytes += entry.CalculateSize() + _perEntry;

            if (bytes > maxBytes)
            {
                listing.Truncated = true;
                return;
            }

            listing.Entries.Add(entry);
        }
    }
}
