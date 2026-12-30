using System.Runtime.InteropServices;
using Fenpo.Core.Camera;

namespace Fenpo.Core.Tests.Camera;

public sealed unsafe class CameraRingTests : IDisposable
{
    private readonly byte* _memory = (byte*)NativeMemory.AllocZeroed((nuint)CameraRing.Size);
    private readonly byte[] _buffer = new byte[CameraRing.MaxFrame];

    public CameraRingTests() => CameraRing.Initialize(_memory);

    public void Dispose() => NativeMemory.Free(_memory);

    [Fact]
    public void AReaderStartsAtAKeyFrameAndFollowsInOrder()
    {
        CameraRing.Write(_memory, [9], 0, keyFrame: false);
        CameraRing.Write(_memory, [1, 1], 1000, keyFrame: true);
        CameraRing.Write(_memory, [2], 2000, keyFrame: false);

        Assert.True(CameraRing.TryRead(_memory, 0, _buffer, out var first));
        Assert.True(first.KeyFrame);
        Assert.Equal(1000, first.PtsMicroseconds);
        Assert.Equal(2, first.Length);
        Assert.True(CameraRing.TryRead(_memory, first.Sequence, _buffer, out var second));
        Assert.Equal(2, _buffer[0]);
        Assert.False(CameraRing.TryRead(_memory, second.Sequence, _buffer, out _));
    }

    [Fact]
    public void WithoutAKeyFrameThereIsNothingToStartFrom()
    {
        CameraRing.Write(_memory, [1], 0, keyFrame: false);

        Assert.False(CameraRing.TryRead(_memory, 0, _buffer, out _));
    }

    [Fact]
    public void AReaderFarBehindJumpsToTheNewestKeyFrame()
    {
        CameraRing.Write(_memory, [0], 0, keyFrame: true);
        Assert.True(CameraRing.TryRead(_memory, 0, _buffer, out var start));

        for (var i = 1; i <= 40; i++)
        {
            CameraRing.Write(_memory, [(byte)i], i, keyFrame: i == 35);
        }

        Assert.True(CameraRing.TryRead(_memory, start.Sequence, _buffer, out var jumped));
        Assert.True(jumped.KeyFrame);
        Assert.Equal(35, _buffer[0]);
    }

    [Fact]
    public void AFrameTooBigForASlotIsRefused() => Assert.False(CameraRing.Write(_memory, new byte[CameraRing.MaxFrame + 1], 0, keyFrame: true));

    [Fact]
    public void TheMirrorFlagIsOffUntilTheWriterSetsIt()
    {
        Assert.False(CameraRing.Mirrored(_memory));
        CameraRing.SetMirrored(_memory, mirrored: true);
        Assert.True(CameraRing.Mirrored(_memory));
        CameraRing.SetMirrored(_memory, mirrored: false);
        Assert.False(CameraRing.Mirrored(_memory));
    }

    [Fact]
    public void TheMirrorFlagKeepsTheLayoutOlderMediaSourcesKnow()
    {
        // The first layout: magic, version, reader heartbeat, reader flag, the formerly reserved int, next sequence.
        Assert.Equal(1u, CameraRing.FirstVersion);
        Assert.Equal(16, (int)Marshal.OffsetOf<CameraRing.Header>(nameof(CameraRing.Header.ReaderActive)));
        Assert.Equal(20, (int)Marshal.OffsetOf<CameraRing.Header>(nameof(CameraRing.Header.Mirrored)));
        Assert.Equal(24, (int)Marshal.OffsetOf<CameraRing.Header>(nameof(CameraRing.Header.NextSequence)));
        Assert.Equal(32, (int)Marshal.OffsetOf<CameraRing.Header>(nameof(CameraRing.Header.WriterHeartbeat)));

        // The requested size came after the version 1 fields, in the header's spare room.
        Assert.Equal(40, (int)Marshal.OffsetOf<CameraRing.Header>(nameof(CameraRing.Header.RequestedSize)));
        Assert.Equal(48, sizeof(CameraRing.Header));

        // A media source from before made this mapping: it takes frames up to its own size.
        ((CameraRing.Header*)_memory)->Version = CameraRing.FirstVersion;
        Assert.True(CameraRing.IsReady(_memory));
        Assert.True(CameraRing.Write(_memory, new byte[500 * 1024], 7, keyFrame: true));
        Assert.False(CameraRing.Write(_memory, new byte[600 * 1024], 8, keyFrame: true));
        Assert.Equal(1, *(long*)(_memory + CameraRing.HeaderSize + CameraRing.FirstSlotSize));
        ((CameraRing.Header*)_memory)->Version = CameraRing.Version;

        // Setting it up again keeps the flag, as the media source does on every open.
        CameraRing.SetMirrored(_memory, mirrored: true);
        CameraRing.Initialize(_memory);
        Assert.True(CameraRing.IsReady(_memory));
        Assert.True(CameraRing.Mirrored(_memory));
    }

    [Fact]
    public void TheRequestedSizeIsFullHdUntilTheMediaSourceSaysOtherwise()
    {
        Assert.Equal((1920, 1080), CameraRing.RequestedSize(_memory));
        CameraRing.SetRequestedSize(_memory, 1280, 720);
        Assert.Equal((1280, 720), CameraRing.RequestedSize(_memory));
    }

    [Fact]
    public void TheReaderFlagNeedsAFreshHeartbeat()
    {
        Assert.False(CameraRing.ReaderActive(_memory, TimeSpan.FromSeconds(3)));
        CameraRing.SetReader(_memory, active: true);
        Assert.True(CameraRing.ReaderActive(_memory, TimeSpan.FromSeconds(3)));
        Assert.False(CameraRing.ReaderActive(_memory, TimeSpan.Zero));
    }
}
