using Fenpo.Protocol.V1;

namespace Fenpo.Transport;

/// <summary>
/// What a look at a session's liveness asks for.
/// </summary>
public enum SessionCheck
{
    /// <summary>Nothing to do.</summary>
    None,

    /// <summary>A ping is due; it has to be sent now.</summary>
    Ping,

    /// <summary>The phone stopped answering; the session has to be closed.</summary>
    Dead,
}

/// <summary>
/// Whether the phone at the other end of a control session is still there. A phone that leaves the Wi‑Fi or is killed
/// does not close its connection, and writing to it goes on succeeding for minutes, so only an answer proves life: the
/// session is pinged when it was quiet for a while and given up after two pings in a row without any message
/// (protocol/README.md, Sessions). Also ranks the sessions of one phone, so a message goes to the one that answers.
/// Holds no timer: the server asks <see cref="Check"/> when <see cref="NextCheck"/> says so.
/// </summary>
/// <param name="time">Clock.</param>
/// <param name="role">Which part of the phone's app opened the session.</param>
public sealed class SessionLiveness(TimeProvider time, SessionRole role = SessionRole.Unspecified)
{
    /// <summary>How long a session may be quiet before it is pinged, and the time from one ping to the next.</summary>
    public static readonly TimeSpan PingInterval = TimeSpan.FromSeconds(15);

    /// <summary>How long the phone has to answer a ping.</summary>
    public static readonly TimeSpan AnswerTime = TimeSpan.FromSeconds(10);

    /// <summary>How long an older session has to answer after its phone opened another one.</summary>
    public static readonly TimeSpan QuickAnswerTime = TimeSpan.FromSeconds(4);

    /// <summary>How long a ping may be on its way before the session counts as doubtful for sending.</summary>
    public static readonly TimeSpan DoubtAfter = TimeSpan.FromSeconds(2);

    /// <summary>Pings in a row without an answer that end the session.</summary>
    public const int MissesAllowed = 2;

    // One order for all sessions, so two of them can be compared without a clock that may not have moved in between.
    private static long _order;

    private readonly TimeProvider _time = time;
    private readonly Lock _lock = new();
    private long _heard = time.GetTimestamp();
    private long _asked;
    private long _moved;
    private long _spoke = Interlocked.Increment(ref _order);

    // Since when the phone owes an answer; null while it does not.
    private long? _unansweredSince;
    private bool _waiting;
    private bool _quick;
    private int _misses;
    private TimeSpan? _roundTrip;

    /// <summary>
    /// Gets a value indicating whether the session belongs to an extension of the phone's app (share sheet, Files,
    /// broadcast). Such a session gets the PC's own messages only when the app has none.
    /// </summary>
    public bool IsExtension { get; } = role is SessionRole.Share or SessionRole.Files or SessionRole.Broadcast;

    /// <summary>
    /// Gets how long the phone took to say something after it was last asked, or null before that.
    /// </summary>
    public TimeSpan? RoundTrip
    {
        get
        {
            lock (_lock)
            {
                return _roundTrip;
            }
        }
    }

    /// <summary>
    /// Gets a value indicating whether a ping has been without an answer for longer than an answer normally takes.
    /// </summary>
    public bool IsDoubtful
    {
        get
        {
            lock (_lock)
            {
                return _unansweredSince is { } since && _time.GetElapsedTime(since) >= DoubtAfter;
            }
        }
    }

    /// <summary>
    /// Records a message from the phone, which answers every ping so far.
    /// </summary>
    /// <param name="ownMessage">False for a Ping or a Pong. Those prove life but do not make the session the one the
    /// phone uses: with two living sessions their pongs would otherwise move the PC's messages back and forth.</param>
    public void Heard(bool ownMessage)
    {
        lock (_lock)
        {
            _heard = _time.GetTimestamp();
            _roundTrip = _waiting ? _time.GetElapsedTime(_asked) : _roundTrip;
            _unansweredSince = null;
            _waiting = false;
            _quick = false;
            _misses = 0;

            if (ownMessage)
            {
                _spoke = Interlocked.Increment(ref _order);
            }
        }
    }

    /// <summary>
    /// Records that bytes moved on another connection of the same phone (a file, the camera). The phone is there, so
    /// no ping counts as missed meanwhile; that this very session works is still not proved.
    /// </summary>
    public void DataMoved()
    {
        lock (_lock)
        {
            _moved = _time.GetTimestamp();
        }
    }

    /// <summary>
    /// Asks the phone now instead of when it was quiet for a while. The caller sends the ping.
    /// </summary>
    /// <param name="quick">True after the phone opened another session: this one is closed after
    /// <see cref="QuickAnswerTime"/> without an answer. False to start the normal check early (after sleep, when the
    /// network may need a moment).</param>
    public void Ask(bool quick)
    {
        lock (_lock)
        {
            // More new sessions meanwhile do not give a silent one more time.
            if (_waiting && _quick)
            {
                return;
            }

            _asked = _time.GetTimestamp();
            _unansweredSince ??= _asked;
            _waiting = true;
            _quick = quick;
            _misses = 0;
        }
    }

    /// <summary>
    /// Judges a ping whose time ran out and says whether the next one is due.
    /// </summary>
    /// <returns>What the server has to do.</returns>
    public SessionCheck Check()
    {
        lock (_lock)
        {
            if (_waiting)
            {
                if (_time.GetElapsedTime(_asked) < (_quick ? QuickAnswerTime : AnswerTime))
                {
                    return SessionCheck.None;
                }

                if (_moved > _asked)
                {
                    _misses = 0;
                }
                else if (_quick || ++_misses >= MissesAllowed)
                {
                    return SessionCheck.Dead;
                }

                _waiting = false;
                _quick = false;
            }

            if (_time.GetElapsedTime(Math.Max(_heard, _asked)) < PingInterval)
            {
                return SessionCheck.None;
            }

            _asked = _time.GetTimestamp();
            _unansweredSince ??= _asked;
            _waiting = true;
            return SessionCheck.Ping;
        }
    }

    /// <summary>
    /// Gets how long until something about this session can change by itself.
    /// </summary>
    /// <returns>Time until the next useful <see cref="Check"/>.</returns>
    public TimeSpan NextCheck()
    {
        lock (_lock)
        {
            var next = _waiting
                ? (_quick ? QuickAnswerTime : AnswerTime) - _time.GetElapsedTime(_asked)
                : PingInterval - _time.GetElapsedTime(Math.Max(_heard, _asked));

            // The moment a session becomes doubtful can move sending to another one.
            if (_unansweredSince is { } since && DoubtAfter - _time.GetElapsedTime(since) is var doubt && doubt > TimeSpan.Zero && doubt < next)
            {
                next = doubt;
            }

            return next > TimeSpan.Zero ? next : TimeSpan.Zero;
        }
    }

    /// <summary>
    /// Orders the sessions of one phone, the best one to send to first: one that answers before a doubtful one, the
    /// app's before an extension's, then the one the phone used last. Released phones do not say which session is the
    /// app's, so the last rule decides for them.
    /// </summary>
    /// <typeparam name="T">Session type.</typeparam>
    /// <param name="sessions">Open sessions.</param>
    /// <param name="livenessOf">Gets a session's liveness.</param>
    /// <returns>The sessions, best first.</returns>
    public static IReadOnlyList<T> BestFirst<T>(IEnumerable<T> sessions, Func<T, SessionLiveness> livenessOf) => [.. sessions
        .OrderBy(s => livenessOf(s).IsDoubtful)
        .ThenBy(s => livenessOf(s).IsExtension)
        .ThenByDescending(s => Interlocked.Read(ref livenessOf(s)._spoke))];
}
