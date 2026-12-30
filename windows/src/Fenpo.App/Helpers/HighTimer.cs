using System.Runtime.InteropServices;

namespace Fenpo.App.Helpers;

/// <summary>
/// Waits to the half millisecond. Windows' ordinary timers go in steps of 15, which is a whole picture at 60 a second.
/// </summary>
public sealed partial class HighTimer : IDisposable
{
    private const uint _highResolution = 2; // CREATE_WAITABLE_TIMER_HIGH_RESOLUTION
    private const uint _allAccess = 0x1F0003;

    private readonly nint _timer = CreateWaitableTimerExW(0, 0, _highResolution, _allAccess);

    /// <summary>
    /// Holds the thread for a moment.
    /// </summary>
    /// <param name="time">How long; not more than a second.</param>
    public void Wait(TimeSpan time)
    {
        var due = -time.Ticks;

        if (_timer == 0 || SetWaitableTimer(_timer, in due, 0, 0, 0, 0) == 0)
        {
            Thread.Sleep(time);
            return;
        }

        _ = WaitForSingleObject(_timer, 1000);
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (_timer != 0)
        {
            _ = CloseHandle(_timer);
        }
    }

    [LibraryImport("kernel32.dll")]
    private static partial nint CreateWaitableTimerExW(nint security, nint name, uint flags, uint access);

    [LibraryImport("kernel32.dll")]
    private static partial int SetWaitableTimer(nint timer, in long due, int period, nint routine, nint argument, int resume);

    [LibraryImport("kernel32.dll")]
    private static partial uint WaitForSingleObject(nint handle, uint most);

    [LibraryImport("kernel32.dll")]
    private static partial int CloseHandle(nint handle);
}
