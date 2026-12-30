using Fenpo.Protocol.V1;

namespace Fenpo.Core.Media;

/// <summary>
/// How many pictures and bits a screen is sent with.
/// </summary>
public static class ScreenQuality
{
    // What a processor and an ordinary graphics card do without getting behind.
    private const uint _usualPixels = 1920 * 1200;

    /// <summary>
    /// Chooses the format for a screen.
    /// </summary>
    /// <param name="width">Width it is sent in.</param>
    /// <param name="height">Height it is sent in.</param>
    /// <param name="max">What the other side wants at most; what it leaves out is up to the PC.</param>
    /// <returns>The format. Its frame rate is the highest one: a still screen sends nothing.</returns>
    public static VideoFormat Of(uint width, uint height, VideoFormat? max)
    {
        var fps = Math.Clamp(max is { Fps: > 0 } ? max.Fps : 30, 1, width * height <= _usualPixels ? 120u : 60u);

        // Twice the pictures differ less from each other and need about half as much again, not twice as much.
        var kbps = (uint)Math.Clamp(width * (double)height * 0.0039 * Math.Pow(fps / 30d, 0.6), 4000, 32000);
        return new VideoFormat { Codec = VideoCodec.H264, Width = width, Height = height, Fps = fps, BitrateKbps = max is { BitrateKbps: > 0 } ? Math.Min(kbps, Math.Max(1000, max.BitrateKbps)) : kbps };
    }
}
