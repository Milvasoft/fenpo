namespace Fenpo.Core.Devices;

/// <summary>
/// Says when the phone's battery is worth a word: once at 20 %, once more at 10 %, and again only after it was charged.
/// </summary>
public sealed class LowBatteryWatch
{
    private const int _charged = 30;

    private static readonly int[] _levels = [20, 10];

    private int _toldAt = int.MaxValue;

    /// <summary>
    /// Takes a new reading.
    /// </summary>
    /// <param name="percent">Battery level; null while unknown.</param>
    /// <param name="charging">Whether the phone charges; null while unknown.</param>
    /// <returns>True when the user should be told now.</returns>
    public bool Read(int? percent, bool? charging)
    {
        if (percent is not { } level)
        {
            return false;
        }

        if (charging == true || level >= _charged)
        {
            _toldAt = int.MaxValue;
            return false;
        }

        var reached = _levels.Where(l => level <= l).DefaultIfEmpty(int.MaxValue).Min();

        if (reached >= _toldAt)
        {
            return false;
        }

        _toldAt = reached;
        return true;
    }
}
