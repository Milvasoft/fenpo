using Fenpo.Core.Storage;

namespace Fenpo.Core.Activity;

/// <summary>
/// Something Fenpo did between the PC and a phone.
/// </summary>
public enum ActivityKind
{
    /// <summary>Unknown: written by a newer Fenpo.</summary>
    Other,

    /// <summary>A phone connected.</summary>
    Connected,

    /// <summary>A phone left.</summary>
    Disconnected,

    /// <summary>Files went to the phone.</summary>
    FilesSent,

    /// <summary>Files came from the phone.</summary>
    FilesReceived,

    /// <summary>A transfer did not get through.</summary>
    TransferFailed,

    /// <summary>The phone ran a command on the PC.</summary>
    CommandRun,

    /// <summary>The phone locked the PC.</summary>
    PcLocked,

    /// <summary>The phone looked at the PC's screen.</summary>
    PcScreenShown,

    /// <summary>The PC looked at the phone's screen.</summary>
    PhoneScreenShown,

    /// <summary>The PC's sound played on the phone.</summary>
    PcSoundPlayed,

    /// <summary>The phone's sound played on the PC.</summary>
    PhoneSoundPlayed,

    /// <summary>The mouse and keyboard went to the phone.</summary>
    MouseOnPhone,

    /// <summary>Files were shared with a device without Fenpo.</summary>
    SharedByLink,
}

/// <summary>
/// One line of the list.
/// </summary>
/// <param name="Kind">What.</param>
/// <param name="At">When.</param>
/// <param name="Phone">The phone's name, or empty.</param>
/// <param name="Detail">File or command name, or empty. Never the text of a message or a note.</param>
/// <param name="Count">How many files.</param>
public sealed record ActivityEntry(ActivityKind Kind, DateTimeOffset At, string Phone = "", string Detail = "", int Count = 0);

/// <summary>
/// What Fenpo did in the last weeks, so that the user can look up where a file went or who used the PC. On this PC only,
/// encrypted.
/// </summary>
/// <param name="file">Where it is kept.</param>
/// <param name="time">Clock.</param>
public sealed class ActivityLog(PrivateFile<List<ActivityEntry>> file, TimeProvider time)
{
    private const int _capacity = 500;

    private readonly PrivateFile<List<ActivityEntry>> _file = file;
    private readonly TimeProvider _time = time;
    private readonly Lock _lock = new();
    private List<ActivityEntry>? _entries;

    /// <summary>
    /// Raised when the list changed.
    /// </summary>
    public event EventHandler? Changed;

    /// <summary>
    /// Gets how long a line is kept.
    /// </summary>
    public static TimeSpan KeepsFor { get; } = TimeSpan.FromDays(30);

    /// <summary>
    /// Gets the lines, newest first.
    /// </summary>
    public IReadOnlyList<ActivityEntry> Entries
    {
        get
        {
            lock (_lock)
            {
                return [.. Current().AsEnumerable().Reverse()];
            }
        }
    }

    /// <summary>
    /// Writes a line.
    /// </summary>
    /// <param name="kind">What.</param>
    /// <param name="phone">The phone's name.</param>
    /// <param name="detail">File or command name.</param>
    /// <param name="count">How many files.</param>
    public void Add(ActivityKind kind, string phone = "", string detail = "", int count = 0)
    {
        lock (_lock)
        {
            var entries = Current();

            // A phone that comes back right away never was away for the user.
            if (kind == ActivityKind.Connected && entries.FindLastIndex(e => e.Kind is ActivityKind.Connected or ActivityKind.Disconnected && e.Phone == phone) is var last and >= 0)
            {
                if (entries[last].Kind == ActivityKind.Connected)
                {
                    return;
                }

                if (_time.GetUtcNow() - entries[last].At < TimeSpan.FromMinutes(10))
                {
                    entries.RemoveAt(last);
                    Write(entries);
                    return;
                }
            }

            entries.Add(new ActivityEntry(kind, _time.GetUtcNow(), phone, detail, count));

            if (entries.Count > _capacity)
            {
                entries.RemoveRange(0, entries.Count - _capacity);
            }

            Write(entries);
        }
    }

    /// <summary>
    /// Forgets everything.
    /// </summary>
    public void Clear()
    {
        lock (_lock)
        {
            _entries = [];
            Write(_entries);
        }
    }

    private void Write(List<ActivityEntry> entries)
    {
        try
        {
            _file.Write(entries);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Shown until Fenpo ends; the next line tries again.
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    private List<ActivityEntry> Current()
    {
        _entries ??= _file.Read() ?? [];
        var oldest = _time.GetUtcNow() - KeepsFor;
        _entries.RemoveAll(e => e.At < oldest);
        return _entries;
    }
}
