namespace Fenpo.Core.Media;

/// <summary>
/// Holds the phone's microphone back a little, so that Wi‑Fi's bursts are not heard, and never lets it get late: when
/// more than <see cref="Most"/> waits, the oldest goes. 16-bit samples at 48 kHz, one channel. Safe for several threads.
/// </summary>
public sealed class MicBuffer
{
    /// <summary>Samples a second.</summary>
    public const int Rate = 48000;

    /// <summary>What waits before it begins to play: 60 ms.</summary>
    public const int Lead = Rate * 60 / 1000;

    /// <summary>The most that waits: 200 ms.</summary>
    public const int Most = Rate * 200 / 1000;

    private readonly Lock _lock = new();
    private readonly Queue<short> _samples = new(Most * 2);
    private bool _playing;

    /// <summary>
    /// Adds what came from the phone.
    /// </summary>
    /// <param name="data">Samples, low byte first. Half a sample at the end is left out.</param>
    public void Add(ReadOnlySpan<byte> data)
    {
        lock (_lock)
        {
            for (var i = 0; i + 1 < data.Length; i += 2)
            {
                _samples.Enqueue((short)(data[i] | (data[i + 1] << 8)));
            }

            if (_samples.Count > Most)
            {
                while (_samples.Count > Lead)
                {
                    _samples.Dequeue();
                }
            }
        }
    }

    /// <summary>
    /// Takes what is to be played next. Silence while too little waits.
    /// </summary>
    /// <param name="into">Filled as a whole.</param>
    /// <returns>True when there was sound.</returns>
    public bool Take(Span<short> into)
    {
        into.Clear();

        lock (_lock)
        {
            if (!_playing && _samples.Count < Lead)
            {
                return false;
            }

            _playing = true;

            for (var i = 0; i < into.Length; i++)
            {
                if (!_samples.TryDequeue(out into[i]))
                {
                    // Ran dry: wait for the lead again instead of crackling along.
                    _playing = false;
                    return i > 0;
                }
            }

            return true;
        }
    }
}
