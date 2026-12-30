namespace Fenpo.Core.Status;

/// <summary>
/// How busy the processor was between two readings of Windows' counters.
/// </summary>
public sealed class ProcessorMeter
{
    private (ulong Idle, ulong Total)? _last;

    /// <summary>
    /// Adds a reading.
    /// </summary>
    /// <param name="idle">Time spent idle, all processors together.</param>
    /// <param name="kernel">Time in the kernel; Windows counts the idle time in it.</param>
    /// <param name="user">Time in programs.</param>
    /// <returns>Percent since the reading before; 0 for the first.</returns>
    public uint Read(ulong idle, ulong kernel, ulong user)
    {
        var now = (Idle: idle, Total: kernel + user);
        var before = _last;
        _last = now;

        if (before is not { } last || now.Total <= last.Total || now.Idle < last.Idle)
        {
            return 0;
        }

        var total = now.Total - last.Total;
        var idled = Math.Min(now.Idle - last.Idle, total);
        return (uint)Math.Round((total - idled) * 100d / total);
    }
}
