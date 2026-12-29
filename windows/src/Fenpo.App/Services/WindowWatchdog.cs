using System.Diagnostics;
using System.Globalization;
using Fenpo.Core.Health;
using Fenpo.Protocol.V1;
using Fenpo.Transport.LocalSend;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Dispatching;
using Microsoft.Windows.AppLifecycle;
using Microsoft.Windows.AppNotifications;
using Microsoft.Windows.AppNotifications.Builder;
using Windows.Storage;

namespace Fenpo.App.Services;

/// <summary>
/// Notices when Fenpo's window hangs. The services go on without it, so a hanging window would otherwise stay unnoticed
/// in the tray until someone clicks it. After ten seconds it is written to crash.log; after a minute Fenpo starts itself
/// again, at most once an hour, and not while files move or an app uses the phone's camera.
/// </summary>
public sealed class WindowWatchdog(FileTransferService transfers, LocalSendServer localSend, CameraService camera, ILogger<WindowWatchdog> logger) : IDisposable
{
    private static readonly TimeSpan _patience = TimeSpan.FromSeconds(2);

    private readonly FileTransferService _transfers = transfers;
    private readonly LocalSendServer _localSend = localSend;
    private readonly CameraService _camera = camera;
    private readonly ILogger<WindowWatchdog> _logger = logger;
    private readonly ManualResetEvent _stopped = new(false);
    private int _answered;
    private int _threadId;
    private TimeSpan _cpuAtNote;
    private nint _window;
    private bool _toldWhyNot;

    /// <summary>
    /// Gets the file with the last restart.
    /// </summary>
    public static string RecordPath => Path.Combine(ApplicationData.Current.LocalFolder.Path, "last-hang.json");

    /// <summary>
    /// Gets or sets how often to look.
    /// </summary>
    internal TimeSpan Every { get; set; } = TimeSpan.FromSeconds(2);

    /// <summary>
    /// Gets or sets what starts Fenpo again. It comes back only when that failed, with false.
    /// </summary>
    internal Func<bool> StartAgain { get; set; } = Restart;

    /// <summary>
    /// Starts watching. Call once, on the thread to watch.
    /// </summary>
    /// <param name="dispatcher">The thread's queue.</param>
    /// <param name="window">The main window's handle.</param>
    public void Watch(DispatcherQueue dispatcher, nint window)
    {
        _threadId = (int)NativeMethods.GetCurrentThreadId();
        _window = window;
        new Thread(() => Run(dispatcher)) { IsBackground = true, Name = "Window watchdog" }.Start();
    }

    /// <summary>
    /// Tells the user after the restart what happened.
    /// </summary>
    /// <param name="localization">Strings.</param>
    public void SayRestarted(LocalizationService localization)
    {
        try
        {
            var notification = new AppNotificationBuilder().AddText(localization.GetString("Hang_Title")).AddText(localization.GetString("Hang_Text")).AddArgument("page", "Home").SetTag("hang").BuildNotification();
            notification.ExpiresOnReboot = true;
            AppNotificationManager.Default.Show(notification);
        }
        catch (Exception exception)
        {
            _logger.LogDebug(exception, "Showing that Fenpo started again failed");
        }
    }

    /// <inheritdoc/>
    public void Dispose() => _stopped.Set();

    // The call ends this process. One that hangs in the wrong place can hold that up: then it is ended the hard way. A
    // call that comes back failed, and Fenpo stays as it is: its services still work, without it there would be nothing.
    private static bool Restart()
    {
        using var failed = new ManualResetEventSlim();
        var guard = new Thread(() =>
        {
            if (!failed.Wait(TimeSpan.FromSeconds(10)))
            {
                Process.GetCurrentProcess().Kill();
            }
        }) { IsBackground = true };
        guard.Start();
        AppInstance.Restart(string.Empty);
        failed.Set();
        guard.Join();
        return false;
    }

    private void Run(DispatcherQueue dispatcher)
    {
        var watch = new HangWatch(noteAfter: 5, restartAfter: 30);
        bool Ask() => dispatcher.TryEnqueue(() => Volatile.Write(ref _answered, 1));

        // The queue takes nothing once the window is gone for good.
        if (!Ask())
        {
            return;
        }

        while (!_stopped.WaitOne(Every))
        {
            var answered = Interlocked.Exchange(ref _answered, 0) == 1;

            if (answered && !Ask())
            {
                return;
            }

            // Stopped at a breakpoint is not hanging.
            if (Debugger.IsAttached || NativeMethods.IsDebuggerPresent())
            {
                watch.Look(answered: true);
                continue;
            }

            switch (watch.Look(answered))
            {
                case HangStep.Noted:
                    _cpuAtNote = CpuTime();
                    Note("The window does not answer");
                    break;
                case HangStep.Recovered:
                    _toldWhyNot = false;
                    Note("The window answers again");
                    break;
                case HangStep.Restart:
                    TryRestart(watch.Missed);
                    break;
            }
        }
    }

    private void TryRestart(int missed)
    {
        var reason = !HangWatch.MayRestart(HangRecord.Read(RecordPath)?.At, DateTimeOffset.Now) ? "Fenpo already started itself again within the hour"
            : InUse() ? "files are moving or the phone's camera is in use"
            : null;

        if (reason is not null)
        {
            if (!_toldWhyNot)
            {
                _toldWhyNot = true;
                Note($"Not starting again: {reason}");
            }

            return;
        }

        // Without the record it could go on for ever.
        var record = new HangRecord(DateTimeOffset.Now, NativeMethods.IsWindowVisible(_window));

        if (!record.Write(RecordPath))
        {
            return;
        }

        // Busy all the time or waiting for something: the first thing to know about a hang.
        var busy = (CpuTime() - _cpuAtNote).TotalSeconds;
        Note(string.Create(CultureInfo.InvariantCulture, $"Starting again after {missed} looks; the window's thread worked {busy:0.0} s meanwhile and is {ThreadState()}"));

        if (StartAgain())
        {
            _stopped.Set();
            return;
        }

        // It did not start again, so there is nothing to tell later. The hour counts all the same.
        (record with { Said = true }).Write(RecordPath);
        Note("Starting again failed");
    }

    // None of this waits for a lock the window may hold. Should it hang all the same, so do the services, and starting
    // again is all that helps.
    private bool InUse()
    {
        var asking = Task.Run(() => _camera.State is CameraState.Starting or CameraState.Streaming || _transfers.IsMoving || _localSend.IsReceiving);
        return asking.Wait(_patience) && asking.Result;
    }

    private TimeSpan CpuTime()
    {
        try
        {
            return Find()?.TotalProcessorTime ?? TimeSpan.Zero;
        }
        catch (Exception exception) when (exception is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return TimeSpan.Zero;
        }
    }

    private string ThreadState()
    {
        try
        {
            return Find() is not { } thread ? "gone" : thread.ThreadState == System.Diagnostics.ThreadState.Wait ? $"waiting ({thread.WaitReason})" : thread.ThreadState.ToString();
        }
        catch (InvalidOperationException)
        {
            return "gone";
        }
    }

    private ProcessThread? Find()
    {
        using var process = Process.GetCurrentProcess();
        return process.Threads.Cast<ProcessThread>().FirstOrDefault(t => t.Id == _threadId);
    }

    // To crash.log as well, which the user finds without knowing about logs. Neither may hold up this thread for long.
    private void Note(string text)
    {
        var writing = Task.Run(() =>
        {
            _logger.LogWarning("{Text}", text);
            File.AppendAllText(Path.Combine(ApplicationData.Current.LocalFolder.Path, "crash.log"), $"{DateTimeOffset.Now:O} {text}{Environment.NewLine}");
        });

        try
        {
            writing.Wait(_patience);
        }
        catch (AggregateException)
        {
            // The disk is full or the file is open elsewhere: watching matters more than the note.
        }
    }
}
