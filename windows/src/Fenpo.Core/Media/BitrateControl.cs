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
    private static readonly TimeSpan _veryLate = TimeSpan.FromMilliseconds(300);
    private static readonly TimeSpan _again = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan _calm = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan _up = TimeSpan.FromSeconds(1);

    private readonly uint _most = most;
    private TimeSpan _changed;
    private TimeSpan _lastLate;

    /// <summary>
    /// Gets the bitrate to encode with, in kbps.
    /// </summary>
    public uint Kbps { get; private set; } = most;

    /// <summary>
    /// Gets the bitrate for the one picture that makes a screen at rest sharp, in kbps: a slow connection may take a moment
    /// for it, as nothing else waits.
    /// </summary>
    public uint KbpsAtRest => Math.Min(_most, Kbps * 4);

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
                Kbps = Math.Max(Math.Min(_least, _most), took > _veryLate ? Kbps / 2 : Kbps * 7 / 10);
            }
        }
        else if (Kbps < _most && now - _lastLate >= _calm && now - _changed >= _up)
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
