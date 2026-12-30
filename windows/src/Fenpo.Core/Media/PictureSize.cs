namespace Fenpo.Core.Media;

/// <summary>
/// The size a screen is sent in.
/// </summary>
public static class PictureSize
{
    /// <summary>
    /// Fits a screen into what the phone wants without changing its shape; never larger than it is.
    /// </summary>
    /// <param name="width">The screen's width.</param>
    /// <param name="height">The screen's height.</param>
    /// <param name="most">The longest side.</param>
    /// <returns>An even width and height.</returns>
    public static (uint Width, uint Height) Fit(int width, int height, uint most)
    {
        var scale = Math.Min(1, most / (double)Math.Max(width, height));
        return (Even(width * scale), Even(height * scale));
    }

    private static uint Even(double length) => Math.Max(16, (uint)Math.Round(length / 2) * 2);
}
