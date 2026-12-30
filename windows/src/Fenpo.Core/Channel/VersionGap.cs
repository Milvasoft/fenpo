using Fenpo.Protocol.V1;

namespace Fenpo.Core.Channel;

/// <summary>
/// Which side of a connection runs an older Fenpo.
/// </summary>
public enum OlderSide
{
    /// <summary>Neither, as far as the two can tell.</summary>
    None,

    /// <summary>The phone lacks something this version's phone apps have.</summary>
    Phone,

    /// <summary>The phone offers something this PC does not know.</summary>
    Pc,
}

/// <summary>
/// Reads from a phone's Hello which side is older. Version numbers do not tell: each app counts its own.
/// </summary>
public static class VersionGap
{
    /// <summary>
    /// Compares what the phone offers with what this version knows.
    /// </summary>
    /// <param name="offered">Capabilities of the phone's Hello.</param>
    /// <returns>The older side.</returns>
    public static OlderSide Of(IReadOnlyCollection<Capability> offered)
    {
        if (offered.Any(c => !Enum.IsDefined(c)))
        {
            return OlderSide.Pc;
        }

        // Most features go away with a permission. Albums came later than photos and need the same one.
        return offered.Contains(Capability.Photos) && !offered.Contains(Capability.PhotoAlbums) ? OlderSide.Phone : OlderSide.None;
    }
}
