namespace Fenpo.Core.Media;

/// <summary>
/// The question whether a phone may see this PC's screen (CAPABILITY_PC_SCREEN_ASK): one at a time, no answer is a no, and
/// after a no it rests, so that a phone cannot wear its user down.
/// </summary>
/// <param name="time">Clock.</param>
/// <param name="patience">How long the user has; 60 seconds when null.</param>
public sealed class ScreenQuestion(TimeProvider time, TimeSpan? patience = null)
{
    private static readonly TimeSpan _rest = TimeSpan.FromSeconds(30);

    private readonly TimeProvider _time = time;
    private readonly TimeSpan _patience = patience ?? TimeSpan.FromSeconds(60);
    private readonly Lock _lock = new();
    private TaskCompletionSource<bool?>? _answer;
    private string? _id;
    private DateTimeOffset _restsUntil;

    /// <summary>
    /// Gets a value indicating whether the user is being asked now.
    /// </summary>
    public bool IsOpen
    {
        get
        {
            lock (_lock)
            {
                return _answer is not null;
            }
        }
    }

    /// <summary>
    /// Opens the question.
    /// </summary>
    /// <returns>Its id, or null while another one is open or it rests after a no.</returns>
    public string? Open()
    {
        lock (_lock)
        {
            if (_answer is not null || _time.GetUtcNow() < _restsUntil)
            {
                return null;
            }

            _answer = new TaskCompletionSource<bool?>(TaskCreationOptions.RunContinuationsAsynchronously);
            return _id = Guid.NewGuid().ToString("N");
        }
    }

    /// <summary>
    /// Waits for the answer to the open question and closes it.
    /// </summary>
    /// <param name="id">Its id.</param>
    /// <returns>True for yes, false for no or no answer, null when it was taken back.</returns>
    public async Task<bool?> WaitAsync(string id)
    {
        TaskCompletionSource<bool?>? answer;

        lock (_lock)
        {
            answer = _id == id ? _answer : null;
        }

        if (answer is null)
        {
            return null;
        }

        await Task.WhenAny(answer.Task, Task.Delay(_patience, _time));
        answer.TrySetResult(false);
        var said = await answer.Task;

        lock (_lock)
        {
            _answer = null;
            _id = null;

            if (said == false)
            {
                _restsUntil = _time.GetUtcNow() + _rest;
            }
        }

        return said;
    }

    /// <summary>
    /// The user answered.
    /// </summary>
    /// <param name="id">The question that was on the screen; an older one counts for nothing.</param>
    /// <param name="yes">Whether the phone may.</param>
    public void Answer(string id, bool yes)
    {
        lock (_lock)
        {
            if (_id == id)
            {
                _answer?.TrySetResult(yes);
            }
        }
    }

    /// <summary>
    /// The user allowed it somewhere else than on the question.
    /// </summary>
    public void Allow()
    {
        lock (_lock)
        {
            _answer?.TrySetResult(true);
        }
    }

    /// <summary>
    /// The phone does not want to know any more.
    /// </summary>
    public void TakeBack()
    {
        lock (_lock)
        {
            _answer?.TrySetResult(null);
        }
    }
}
