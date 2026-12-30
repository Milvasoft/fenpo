using Fenpo.Core.Pairing;
using Fenpo.Protocol.V1;

namespace Fenpo.Core.Tests.Pairing;

public sealed class PairingFailuresTests
{
    // Released apps send no highest_failure; they have to get exactly the values they know.
    [Theory]
    [InlineData(PairingFailureReason.Refused, PairingFailure.RejectedByUser)]
    [InlineData(PairingFailureReason.NoAnswer, PairingFailure.RejectedByUser)]
    [InlineData(PairingFailureReason.OtherKey, PairingFailure.RejectedByUser)]
    [InlineData(PairingFailureReason.CodeExpired, PairingFailure.TokenExpired)]
    [InlineData(PairingFailureReason.CodeUsed, PairingFailure.TokenInvalid)]
    [InlineData(PairingFailureReason.CodeForeign, PairingFailure.TokenInvalid)]
    public void AReleasedPhoneGetsWhatItKnows(PairingFailureReason reason, PairingFailure expected) => Assert.Equal(expected, PairingFailures.ToWire(reason, 0));

    [Theory]
    [InlineData(PairingFailureReason.Refused, PairingFailure.RejectedByUser)]
    [InlineData(PairingFailureReason.NoAnswer, PairingFailure.NoAnswer)]
    [InlineData(PairingFailureReason.OtherKey, PairingFailure.OtherKey)]
    [InlineData(PairingFailureReason.CodeExpired, PairingFailure.TokenExpired)]
    public void ANewerPhoneGetsTheExactReason(PairingFailureReason reason, PairingFailure expected) => Assert.Equal(expected, PairingFailures.ToWire(reason, 99));

    [Fact]
    public void AReasonAboveWhatThePhoneKnowsFallsBack()
    {
        const uint knows = (uint)PairingFailure.NoAnswer;

        Assert.Equal(PairingFailure.NoAnswer, PairingFailures.ToWire(PairingFailureReason.NoAnswer, knows));
        Assert.Equal(PairingFailure.RejectedByUser, PairingFailures.ToWire(PairingFailureReason.OtherKey, knows));
    }
}
