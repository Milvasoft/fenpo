namespace Fenpo.Core.Calls;

/// <summary>
/// Whether the sound of the phone's calls can come to the PC (DECISIONS #80).
/// </summary>
public enum CallSoundState
{
    /// <summary>Not turned on.</summary>
    Off,

    /// <summary>This Windows, or this copy of Fenpo, cannot do it.</summary>
    NotOffered,

    /// <summary>No phone that offers its calls over Bluetooth is paired.</summary>
    NoPhone,

    /// <summary>The PC has no microphone, so the other side would hear nothing.</summary>
    NoMicrophone,

    /// <summary>Windows gave the phone's calls to another app, such as Phone Link.</summary>
    TakenElsewhere,

    /// <summary>The phone is away, or did not answer.</summary>
    Waiting,

    /// <summary>Calls come to the PC.</summary>
    Ready,
}

/// <summary>
/// Where a call stands.
/// </summary>
public enum CallStage
{
    /// <summary>The phone rings.</summary>
    Ringing,

    /// <summary>Calling somebody.</summary>
    Dialing,

    /// <summary>Talking.</summary>
    Talking,

    /// <summary>On hold.</summary>
    Held,
}

/// <summary>
/// The call the phone has now, as far as the PC can handle it.
/// </summary>
/// <param name="Id">Windows' id of the call.</param>
/// <param name="Name">The caller's name, or the number.</param>
/// <param name="Stage">Where it stands.</param>
/// <param name="Here">The sound is on the PC.</param>
/// <param name="Muted">The PC's microphone is off for it.</param>
/// <param name="Since">When talking began.</param>
public sealed record OngoingCall(string Id, string Name, CallStage Stage, bool Here, bool Muted, DateTimeOffset? Since);

/// <summary>
/// A sound device as far as calls care.
/// </summary>
/// <param name="Id">Windows' id.</param>
/// <param name="Bluetooth">It is on Bluetooth. The phone's own line shows up as such a device too.</param>
public sealed record CallMicrophone(string Id, bool Bluetooth);

/// <summary>
/// The rules for the sound of calls.
/// </summary>
public static class CallSound
{
    /// <summary>
    /// Picks the phone among those that offer their calls over Bluetooth.
    /// </summary>
    /// <param name="offered">Their names.</param>
    /// <param name="inUse">The name of the phone in use, when known.</param>
    /// <returns>Its place in the list, or -1. With several and none by that name nothing is picked: somebody else's phone
    /// must not send its calls here.</returns>
    public static int Choose(IReadOnlyList<string> offered, string? inUse)
    {
        for (var i = 0; i < offered.Count; i++)
        {
            if (string.Equals(offered[i].Trim(), inUse?.Trim(), StringComparison.CurrentCultureIgnoreCase))
            {
                return i;
            }
        }

        return offered.Count == 1 ? 0 : -1;
    }

    /// <summary>
    /// Tells whether the PC has a microphone to talk into. Windows makes the phone's own line the default one once it is
    /// up, so a Bluetooth default counts only when another one is there.
    /// </summary>
    /// <param name="microphones">The PC's microphones.</param>
    /// <returns><see langword="true"/> when calls can be answered here.</returns>
    public static bool CanTalk(IEnumerable<CallMicrophone> microphones) => microphones.Any(m => !m.Bluetooth);

    /// <summary>
    /// How long to wait before the phone is asked again: soon at first, then every minute.
    /// </summary>
    /// <param name="failures">How often it did not answer.</param>
    /// <returns>The time.</returns>
    public static TimeSpan Pause(int failures) => TimeSpan.FromSeconds(Math.Min(60, 5 * Math.Pow(2, Math.Clamp(failures, 0, 6))));

    /// <summary>
    /// The length of a call as it is shown: 3:07, or 1:02:09.
    /// </summary>
    /// <param name="length">The length.</param>
    /// <returns>The text.</returns>
    public static string Length(TimeSpan length)
    {
        length = length < TimeSpan.Zero ? TimeSpan.Zero : length;
        return length.TotalHours >= 1 ? $"{(int)length.TotalHours}:{length:mm\\:ss}" : $"{length.Minutes}:{length:ss}";
    }
}
