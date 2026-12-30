using Fenpo.Core.Camera;

namespace Fenpo.Core.Tests.Camera;

public sealed unsafe class Nv12ScaleTests
{
    [Fact]
    public void EveryPixelIsRepeatedAtTwiceTheSize()
    {
        // 4×2 with two bytes of padding a row: luma 1..8, one row of chroma pairs.
        byte[] luma = [1, 2, 3, 4, 0, 0, 5, 6, 7, 8, 0, 0];
        byte[] chroma = [10, 20, 30, 40, 0, 0];

        Assert.Equal(
            [
                1, 1, 2, 2, 3, 3, 4, 4,
                1, 1, 2, 2, 3, 3, 4, 4,
                5, 5, 6, 6, 7, 7, 8, 8,
                5, 5, 6, 6, 7, 7, 8, 8,
                10, 20, 10, 20, 30, 40, 30, 40,
                10, 20, 10, 20, 30, 40, 30, 40,
            ],
            Scale(luma, chroma, 6, 4, 2, 8, 4));
    }

    [Fact]
    public void HalfTheSizeTakesEverySecondPixel()
    {
        byte[] luma = [.. Enumerable.Range(1, 32).Select(i => (byte)i)];
        byte[] chroma = [.. Enumerable.Range(100, 16).Select(i => (byte)i)];

        Assert.Equal([1, 3, 5, 7, 17, 19, 21, 23, 100, 101, 104, 105], Scale(luma, chroma, 8, 8, 4, 4, 2));
    }

    [Theory]
    [InlineData(1920, 1080, 3840, 2160, true)]
    [InlineData(1920, 1088, 3840, 2160, true)]
    [InlineData(1280, 720, 1920, 1080, true)]
    [InlineData(1440, 1080, 1920, 1080, false)]
    [InlineData(1080, 1920, 1920, 1080, false)]
    public void OnlyTheSameShapeIsScaled(int width, int height, int otherWidth, int otherHeight, bool same) => Assert.Equal(same, Nv12Scale.SameShape(width, height, otherWidth, otherHeight));

    private static byte[] Scale(byte[] luma, byte[] chroma, int stride, int width, int height, int targetWidth, int targetHeight)
    {
        var result = new byte[targetWidth * targetHeight * 3 / 2];

        fixed (byte* from = luma, colours = chroma, to = result)
        {
            Nv12Scale.Copy(from, colours, stride, width, height, to, targetWidth, targetHeight);
        }

        return result;
    }
}
