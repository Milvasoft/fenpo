using Fenpo.Protocol.V1;

namespace Fenpo.Core.Pairing;

/// <summary>
/// Why a phone that asked to pair was not paired. Finer than the protocol's PairingFailure, for the PC's own screen.
/// </summary>
public enum PairingFailureReason
{
    /// <summary>The PC's user said no.</summary>
    Refused,

    /// <summary>Nobody answered the question on the PC in time.</summary>
    NoAnswer,

    /// <summary>The code was this PC's, but ran out or its screen was closed.</summary>
    CodeExpired,

    /// <summary>The code was this PC's, but a phone had used it already.</summary>
    CodeUsed,

    /// <summary>Not a code this PC made lately.</summary>
    CodeForeign,

    /// <summary>The phone's id is paired with another certificate; the user has to forget that phone first.</summary>
    OtherKey,
}

/// <summary>
/// A pairing attempt that failed.
/// </summary>
/// <param name="DeviceName">Phone's name as it reported it.</param>
/// <param name="Platform">Phone's platform as it reported it.</param>
/// <param name="Reason">Why it failed.</param>
/// <param name="KnownAs">Name of the phone that is paired with the same id, for <see cref="PairingFailureReason.OtherKey"/>.</param>
/// <param name="KnownId">That phone's id, so the user can remove it from the failure itself.</param>
public sealed record FailedPairing(string DeviceName, DevicePlatform Platform, PairingFailureReason Reason, string? KnownAs = null, string? KnownId = null);

/// <summary>
/// Turns the PC's reason into the value the phone gets.
/// </summary>
public static class PairingFailures
{
    // The last value of the first released phone apps, which do not send highest_failure.
    private const uint _firstRelease = (uint)PairingFailure.ProtocolMismatch;

    /// <summary>
    /// Gets the value to send. A phone that does not know a newer value gets "rejected", as it always has in these
    /// cases (protocol/README.md, Pairing).
    /// </summary>
    /// <param name="reason">Why the pairing failed.</param>
    /// <param name="highestKnown">PairingRequest.highest_failure; 0 from released apps.</param>
    /// <returns>The value for PairingResult.failure.</returns>
    public static PairingFailure ToWire(PairingFailureReason reason, uint highestKnown)
    {
        var exact = reason switch
        {
            PairingFailureReason.CodeExpired => PairingFailure.TokenExpired,
            PairingFailureReason.CodeUsed or PairingFailureReason.CodeForeign => PairingFailure.TokenInvalid,
            PairingFailureReason.NoAnswer => PairingFailure.NoAnswer,
            PairingFailureReason.OtherKey => PairingFailure.OtherKey,
            _ => PairingFailure.RejectedByUser,
        };

        return (uint)exact > Math.Max(_firstRelease, highestKnown) ? PairingFailure.RejectedByUser : exact;
    }
}
