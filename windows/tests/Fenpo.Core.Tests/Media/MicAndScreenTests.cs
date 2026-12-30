using Fenpo.Core.Media;

namespace Fenpo.Core.Tests.Media;

public sealed class MicAndScreenTests
{
    [Fact]
    public void TheMicrophoneWaitsForItsLeadAndThenPlaysInOrder()
    {
        var buffer = new MicBuffer();
        var into = new short[480];
        buffer.Add(Sound(MicBuffer.Lead - 1));
        Assert.False(buffer.Take(into));
        Assert.All(into, s => Assert.Equal(0, s));

        buffer.Add(Sound(1));
        Assert.True(buffer.Take(into));
        Assert.Equal(1, into[0]);
        Assert.Equal(480, into[479]);
    }

    [Fact]
    public void ARunDryMicrophoneIsSilentUntilTheLeadIsThereAgain()
    {
        var buffer = new MicBuffer();
        buffer.Add(Sound(MicBuffer.Lead));
        Assert.True(buffer.Take(new short[MicBuffer.Lead + 10]));
        buffer.Add(Sound(480));
        Assert.False(buffer.Take(new short[100]));
    }

    [Fact]
    public void ALateMicrophoneCatchesUp()
    {
        var buffer = new MicBuffer();
        buffer.Add(Sound(MicBuffer.Most + 1));
        var into = new short[1];
        Assert.True(buffer.Take(into));

        // Only the lead is left, the newest part of what came.
        Assert.Equal(unchecked((short)(MicBuffer.Most + 1 - MicBuffer.Lead + 1)), into[0]);
    }

    [Fact]
    public void HalfASampleIsLeftOut()
    {
        var buffer = new MicBuffer();
        buffer.Add([1]);
        buffer.Add(Sound(MicBuffer.Lead));
        var into = new short[1];
        buffer.Take(into);
        Assert.Equal(1, into[0]);
    }

    [Fact]
    public void ACableNeedsBothEnds()
    {
        SoundDevice[] speakers = [new("s0", "Hoparlör (Realtek)"), new("s1", "CABLE Input (VB-Audio Virtual Cable)")];

        Assert.Null(VirtualCable.Find(speakers, [new("m0", "Mikrofon (Realtek)")]));
        var cable = VirtualCable.Find(speakers, [new("m0", "Mikrofon (Realtek)"), new("m1", "CABLE Output (VB-Audio Virtual Cable)")]);
        Assert.Equal(("s1", "m1"), (cable?.Speakers.Id, cable?.Microphone.Id));
    }

    [Theory]
    [InlineData(@"\\?\SWD#MMDEVAPI#{0.0.0.00000000}.{aa-bb}#{e6327cad}", "{0.0.0.00000000}.{aa-bb}")]
    [InlineData("{0.0.0.00000000}.{aa-bb}", "{0.0.0.00000000}.{aa-bb}")]
    public void TheEndpointsIdIsTakenOut(string id, string expected) => Assert.Equal(expected, VirtualCable.EndpointId(id));

    [Fact]
    public void TheAddedScreenHasThePhonesShape()
    {
        (int, int)[] sizes = [(1920, 1080), (1600, 900), (1600, 720), (720, 1600), (1600, 1200), (3840, 2160)];

        Assert.Equal((1600, 720), ExtraScreen.Choose(sizes, 2400, 1080));
        Assert.Equal((720, 1600), ExtraScreen.Choose(sizes, 1080, 2400));
        Assert.Equal((1600, 1200), ExtraScreen.Choose(sizes, 2048, 1536));
        Assert.Equal((1600, 900), ExtraScreen.Choose(sizes, 0, 0));
        Assert.Null(ExtraScreen.Choose([], 2400, 1080));
    }

    private static byte[] Sound(int samples) => [.. Enumerable.Range(1, samples).SelectMany(i => BitConverter.GetBytes(unchecked((short)i)))];
}
