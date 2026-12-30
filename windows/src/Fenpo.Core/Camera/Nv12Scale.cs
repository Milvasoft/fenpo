namespace Fenpo.Core.Camera;

/// <summary>
/// Fits an NV12 picture of the same shape into a frame of another size, for Fenpo Kamera: the app takes 4K while the phone
/// sends 1080 lines, or the other way round while the phone changes over. Nearest pixel, and a line that repeats is copied,
/// because it runs for every frame. The file is linked into Fenpo.VirtualCamera too, so it uses nothing else from Core.
/// </summary>
public static unsafe class Nv12Scale
{
    /// <summary>
    /// Whether two sizes have the same shape, so that nothing is cut off or left empty.
    /// </summary>
    /// <param name="width">Width of the one.</param>
    /// <param name="height">Its height.</param>
    /// <param name="otherWidth">Width of the other.</param>
    /// <param name="otherHeight">Its height.</param>
    /// <returns>True when they differ by less than two in a hundred.</returns>
    public static bool SameShape(int width, int height, int otherWidth, int otherHeight)
    {
        var one = (long)width * otherHeight;
        var other = (long)height * otherWidth;
        return Math.Abs(one - other) * 50 < Math.Max(one, other);
    }

    /// <summary>
    /// Scales a picture.
    /// </summary>
    /// <param name="luma">First luma row.</param>
    /// <param name="chroma">First row of interleaved chroma.</param>
    /// <param name="stride">Bytes per row of both.</param>
    /// <param name="width">Picture width, even.</param>
    /// <param name="height">Picture height, even.</param>
    /// <param name="target">Receives the picture without gaps between the rows.</param>
    /// <param name="targetWidth">Frame width, even.</param>
    /// <param name="targetHeight">Frame height, even.</param>
    public static void Copy(byte* luma, byte* chroma, int stride, int width, int height, byte* target, int targetWidth, int targetHeight)
    {
        Plane(luma, stride, width, height, target, targetWidth, targetHeight, targetWidth, pairs: false);
        Plane(chroma, stride, width / 2, height / 2, target + ((long)targetWidth * targetHeight), targetWidth / 2, targetHeight / 2, targetWidth, pairs: true);
    }

    private static void Plane(byte* source, int stride, int width, int height, byte* target, int targetWidth, int targetHeight, int targetStride, bool pairs)
    {
        var step = (int)(((long)width << 16) / targetWidth);
        var last = -1;

        for (var row = 0; row < targetHeight; row++)
        {
            var from = (int)((long)row * height / targetHeight);
            var line = target + ((long)row * targetStride);

            if (from == last)
            {
                Buffer.MemoryCopy(line - targetStride, line, targetStride, targetStride);
                continue;
            }

            last = from;
            var pixels = source + ((long)from * stride);

            if (pairs)
            {
                var to = (ushort*)line;
                var colours = (ushort*)pixels;

                for (int column = 0, at = 0; column < targetWidth; column++, at += step)
                {
                    to[column] = colours[at >> 16];
                }
            }
            else
            {
                for (int column = 0, at = 0; column < targetWidth; column++, at += step)
                {
                    line[column] = pixels[at >> 16];
                }
            }
        }
    }
}
