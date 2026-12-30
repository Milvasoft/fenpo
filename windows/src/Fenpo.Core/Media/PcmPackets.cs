namespace Fenpo.Core.Media;

/// <summary>
/// 20 ms of sound.
/// </summary>
/// <param name="TimeUs">Its place in the stream in microseconds.</param>
/// <param name="Data">16-bit little-endian samples, left and right in turn.</param>
public sealed record PcmPacket(ulong TimeUs, byte[] Data);

/// <summary>
/// Cuts sound of any length into packets of 20 ms (protocol/README.md, Sound).
/// </summary>
public sealed class PcmPackets
{
    /// <summary>
    /// Samples a second.
    /// </summary>
    public const uint Rate = 48000;

    /// <summary>
    /// Left and right.
    /// </summary>
    public const ushort Channels = 2;

    /// <summary>
    /// Bytes of a packet.
    /// </summary>
    public const int Length = (int)Rate / 50 * Channels * 2;

    private byte[] _open = new byte[Length];
    private int _filled;
    private ulong _count;

    /// <summary>
    /// Adds sound.
    /// </summary>
    /// <param name="data">Samples.</param>
    /// <returns>The packets that are full now.</returns>
    public IReadOnlyList<PcmPacket> Add(ReadOnlySpan<byte> data)
    {
        var full = new List<PcmPacket>();

        while (data.Length > 0)
        {
            var part = Math.Min(data.Length, Length - _filled);
            data[..part].CopyTo(_open.AsSpan(_filled));
            data = data[part..];
            _filled += part;

            if (_filled == Length)
            {
                full.Add(new PcmPacket(_count++ * 20_000, _open));
                _open = new byte[Length];
                _filled = 0;
            }
        }

        return full;
    }
}
