namespace Fenpo.Core.Media;

/// <summary>
/// Chooses how large the screen the PC adds for the phone is (DECISIONS #83).
/// </summary>
public static class ExtraScreen
{
    /// <summary>
    /// Picks the size whose shape is closest to the phone's, so that nothing of the phone's screen stays black.
    /// </summary>
    /// <param name="sizes">What the added screen can be.</param>
    /// <param name="width">The phone's width, as it is held; 0 when not known.</param>
    /// <param name="height">Its height.</param>
    /// <returns>The size; <see langword="null"/> without any.</returns>
    public static (int Width, int Height)? Choose(IReadOnlyList<(int Width, int Height)> sizes, uint width, uint height)
    {
        var usable = sizes.Where(s => s is { Width: > 0, Height: > 0 }).Distinct().ToList();

        if (usable.Count == 0)
        {
            return null;
        }

        var shape = width == 0 || height == 0 ? Math.Log(16d / 9) : Math.Log(width / (double)height);

        // Of one shape, about 1600 pixels on the long side: letters stay readable on a phone, and the picture is sharp.
        return usable.OrderBy(s => Math.Round(Math.Abs(Math.Log(s.Width / (double)s.Height) - shape), 2)).ThenBy(s => Math.Abs(Math.Max(s.Width, s.Height) - 1600)).First();
    }
}
