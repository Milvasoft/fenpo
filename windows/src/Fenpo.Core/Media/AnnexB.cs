namespace Fenpo.Core.Media;

/// <summary>
/// One encoded picture, taken apart the way the phones want it.
/// </summary>
/// <param name="Config">The parameter sets, or empty.</param>
/// <param name="Picture">The picture itself.</param>
/// <param name="KeyFrame">Whether decoding can start here.</param>
public sealed record EncodedPicture(byte[] Config, byte[] Picture, bool KeyFrame);

/// <summary>
/// Reads H.264 in the form with start codes.
/// </summary>
public static class AnnexB
{
    /// <summary>
    /// Takes one picture apart.
    /// </summary>
    /// <param name="data">What the encoder wrote for it.</param>
    /// <returns>The parts; units a decoder does not need are left out.</returns>
    public static EncodedPicture Read(ReadOnlySpan<byte> data)
    {
        var config = new List<byte>();
        var picture = new List<byte>(data.Length);
        var key = false;
        var start = Next(data, 0, out var body);

        while (start >= 0)
        {
            var end = Next(data, body, out var following);
            var unit = data[start..(end < 0 ? data.Length : end)];
            var kind = body < data.Length ? data[body] & 0x1F : 0;

            if (kind is 7 or 8)
            {
                config.AddRange(unit);
            }
            else if (kind is not (0 or 9))
            {
                key |= kind == 5;
                picture.AddRange(unit);
            }

            start = end;
            body = following;
        }

        return new EncodedPicture([.. config], [.. picture], key);
    }

    // The next start code (three or four bytes) and where its unit begins.
    private static int Next(ReadOnlySpan<byte> data, int from, out int body)
    {
        for (var i = from; i + 2 < data.Length; i++)
        {
            if (data[i] == 0 && data[i + 1] == 0 && data[i + 2] == 1)
            {
                body = i + 3;
                return i > from && data[i - 1] == 0 ? i - 1 : i;
            }
        }

        body = data.Length;
        return -1;
    }
}
