namespace Fenpo.Core.Media;

/// <summary>
/// Fits the bitrate of a live picture to the connection: down at once when a picture waits to be sent, up again slowly.
/// </summary>
/// <param name="most">Bitrate on a good connection, in kbps.</param>
public sealed class BitrateControl(uint most)
{
    private const uint _least = 800;

    // A picture that takes longer than this to leave has others waiting in front of it.
    private static readonly TimeSpan _late = TimeSpan.FromMilliseconds(60);
    private static readonly TimeSpan _again = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan _calm = TimeSpan.FromSeconds(3);

    private readonly uint _most = most;
    private TimeSpan _changed;
    private TimeSpan _lastLate;

    /// <summary>
    /// Gets the bitrate to encode with, in kbps.
    /// </summary>
    public uint Kbps { get; private set; } = most;

    /// <summary>
    /// Says how long a picture took to leave.
    /// </summary>
    /// <param name="took">From its first byte to its last.</param>
    /// <param name="now">Time, from any start.</param>
    /// <returns>True when <see cref="Kbps"/> changed.</returns>
    public bool Sent(TimeSpan took, TimeSpan now)
    {
        var before = Kbps;

        if (took > _late)
        {
            _lastLate = now;

            if (now - _changed >= _again)
            {
                Kbps = Math.Max(Math.Min(_least, _most), Kbps * 7 / 10);
            }
        }
        else if (Kbps < _most && now - _lastLate >= _calm && now - _changed >= _calm)
        {
            Kbps = Math.Min(_most, (Kbps * 5 / 4) + 1);
        }

        if (Kbps == before)
        {
            return false;
        }

        _changed = now;
        return true;
    }
}
