namespace Fenpo.Core.Media;

/// <summary>
/// Speakers or a microphone, as Windows names them.
/// </summary>
/// <param name="Id">Windows' id.</param>
/// <param name="Name">The name the user sees.</param>
public sealed record SoundDevice(string Id, string Name);

/// <summary>
/// A virtual sound cable: what plays on its speakers comes out of its microphone. Fenpo has none of its own and uses the
/// one the user installed (DECISIONS #82).
/// </summary>
/// <param name="Speakers">Where Fenpo plays the phone's microphone.</param>
/// <param name="Microphone">What the user picks in other apps.</param>
public sealed record VirtualCable(SoundDevice Speakers, SoundDevice Microphone)
{
    // How the known ones name their two ends, best first.
    private static readonly (string Speakers, string Microphone)[] _known =
    [
        ("CABLE Input", "CABLE Output"),
        ("CABLE In", "CABLE Output"),
        ("CABLE-A Input", "CABLE-A Output"),
        ("CABLE-B Input", "CABLE-B Output"),
        ("Hi-Fi Cable Input", "Hi-Fi Cable Output"),
        ("Voicemeeter AUX Input", "Voicemeeter AUX Output"),
        ("Voicemeeter Input", "Voicemeeter Output"),
        ("Line 1 (Virtual Audio Cable)", "Line 1 (Virtual Audio Cable)"),
    ];

    /// <summary>
    /// Finds a cable.
    /// </summary>
    /// <param name="speakers">The PC's speakers.</param>
    /// <param name="microphones">Its microphones.</param>
    /// <returns>The cable; <see langword="null"/> when there is none with both ends.</returns>
    public static VirtualCable? Find(IReadOnlyList<SoundDevice> speakers, IReadOnlyList<SoundDevice> microphones)
    {
        foreach (var (output, input) in _known)
        {
            if (Named(speakers, output) is { } into && Named(microphones, input) is { } from)
            {
                return new VirtualCable(into, from);
            }
        }

        return null;
    }

    /// <summary>
    /// Takes Windows' id of a sound device out of the longer one its device list gives.
    /// </summary>
    /// <param name="id">E.g. <c>\\?\SWD#MMDEVAPI#{0.0.0.00000000}.{…}#{…}</c>.</param>
    /// <returns>E.g. <c>{0.0.0.00000000}.{…}</c>; the id itself when it is no such.</returns>
    public static string EndpointId(string id)
    {
        const string mark = "MMDEVAPI#";
        var start = id.IndexOf(mark, StringComparison.OrdinalIgnoreCase);

        if (start < 0)
        {
            return id;
        }

        start += mark.Length;
        var end = id.IndexOf('#', start);
        return end < 0 ? id[start..] : id[start..end];
    }

    private static SoundDevice? Named(IReadOnlyList<SoundDevice> devices, string start) => devices.FirstOrDefault(d => d.Name.StartsWith(start, StringComparison.OrdinalIgnoreCase));
}
