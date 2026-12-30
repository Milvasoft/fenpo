using System.Text.Json;

namespace Fenpo.Core.Motion;

/// <summary>
/// A list of numbers that changes over time: keyframes with a cubic easing curve between each pair.
/// </summary>
internal sealed class KeyframeTrack
{
    private readonly Keyframe[] _keyframes;

    private KeyframeTrack(Keyframe[] keyframes)
    {
        _keyframes = keyframes;
    }

    /// <summary>Gets how many numbers the track holds.</summary>
    public int Size => _keyframes[0].Values.Length;

    /// <summary>
    /// Reads a Lottie property, animated or not.
    /// </summary>
    /// <param name="property">The property with its "a" and "k".</param>
    /// <param name="readValue">Turns one value into numbers.</param>
    /// <returns>The track.</returns>
    public static KeyframeTrack Parse(JsonElement property, Func<JsonElement, double[]> readValue)
    {
        var value = property.GetProperty("k");

        if (property.GetProperty("a").GetInt32() == 0)
        {
            return new KeyframeTrack([new Keyframe(0, readValue(value), 0, 0, 1, 1)]);
        }

        var keyframes = value.EnumerateArray().Select(keyframe =>
        {
            var values = readValue(keyframe.GetProperty("s"));
            var time = keyframe.GetProperty("t").GetDouble();

            // The last keyframe has no easing: nothing follows it.
            return keyframe.TryGetProperty("o", out var start) && keyframe.TryGetProperty("i", out var end)
                ? new Keyframe(time, values, Number(start, "x"), Number(start, "y"), Number(end, "x"), Number(end, "y"))
                : new Keyframe(time, values, 0, 0, 1, 1);
        }).ToArray();

        return new KeyframeTrack(keyframes);
    }

    /// <summary>
    /// Writes the values at a frame.
    /// </summary>
    /// <param name="frame">Frame number, may be between two frames.</param>
    /// <param name="values">Receives <see cref="Size"/> numbers.</param>
    public void Read(double frame, Span<double> values)
    {
        var index = Array.FindLastIndex(_keyframes, keyframe => keyframe.Time <= frame);

        if (index < 0 || index == _keyframes.Length - 1)
        {
            _keyframes[Math.Max(index, 0)].Values.CopyTo(values);
            return;
        }

        var from = _keyframes[index];
        var to = _keyframes[index + 1];
        var progress = Ease((frame - from.Time) / (to.Time - from.Time), from);

        for (var i = 0; i < values.Length; i++)
        {
            values[i] = from.Values[i] + ((to.Values[i] - from.Values[i]) * progress);
        }
    }

    private static double Number(JsonElement easing, string axis)
    {
        var value = easing.GetProperty(axis);
        return value.ValueKind == JsonValueKind.Array ? value[0].GetDouble() : value.GetDouble();
    }

    // The curve gives time on x and progress on y: find the point with this time by halving.
    private static double Ease(double time, Keyframe easing)
    {
        double low = 0;
        double high = 1;

        for (var i = 0; i < 24; i++)
        {
            var middle = (low + high) / 2;

            if (Curve(middle, easing.StartX, easing.EndX) < time)
            {
                low = middle;
            }
            else
            {
                high = middle;
            }
        }

        return Curve((low + high) / 2, easing.StartY, easing.EndY);
    }

    private static double Curve(double t, double first, double second) => (3 * (1 - t) * (1 - t) * t * first) + (3 * (1 - t) * t * t * second) + (t * t * t);

    private sealed record Keyframe(double Time, double[] Values, double StartX, double StartY, double EndX, double EndY);
}
