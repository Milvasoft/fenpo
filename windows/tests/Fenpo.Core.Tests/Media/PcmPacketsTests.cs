using Fenpo.Core.Media;

namespace Fenpo.Core.Tests.Media;

public sealed class PcmPacketsTests
{
    [Fact]
    public void SoundOfAnyLengthComesOutInPacketsOf20Milliseconds()
    {
        var packets = new PcmPackets();
        var sound = Enumerable.Range(0, (PcmPackets.Length * 5) + 7).Select(i => (byte)(i * 7)).ToArray();
        var full = sound.Chunk(1000).SelectMany(part => packets.Add(part)).ToList();

        Assert.Equal(3840, PcmPackets.Length);
        Assert.Equal([0ul, 20_000, 40_000, 60_000, 80_000], full.Select(p => p.TimeUs));
        Assert.Equal(sound[..(PcmPackets.Length * 5)], full.SelectMany(p => p.Data));
        Assert.Empty(packets.Add([]));
    }
}
