using Google.Protobuf;

namespace Fenpo.Core.Channel;

/// <summary>
/// A media stream whose connection may be replaced by another one while the stream goes on: when it breaks, reading and
/// writing wait until the phone opened the stream again (protocol/README.md, "A session that goes on").
/// </summary>
/// <param name="stream">The first connection, past its first frame.</param>
/// <param name="goesOn">How long a stream without a connection is waited for; zero ends it with its connection.</param>
/// <param name="time">Clock.</param>
/// <param name="datagrams">Where its pictures may go as datagrams, when that was offered.</param>
public sealed class MediaConnection(Stream stream, TimeSpan goesOn, TimeProvider time, DatagramPlace? datagrams = null)
{
    // The phone closed it. It either ends the stream or is about to open it again.
    private static readonly TimeSpan _afterClosing = TimeSpan.FromSeconds(2);

    private readonly TimeSpan _goesOn = goesOn;
    private readonly TimeProvider _time = time;
    private readonly Lock _lock = new();
    private readonly TaskCompletionSource _ended = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private Stream _stream = stream;
    private TaskCompletionSource _renewed = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>
    /// Gets how often the connection was replaced. A writer starts with a key frame when this changed.
    /// </summary>
    public int Renewals { get; private set; }

    /// <summary>
    /// Gets where the pictures of the connection now may go as datagrams, or null.
    /// </summary>
    public DatagramPlace? Datagrams { get; private set; } = datagrams;

    /// <summary>
    /// Gets a task that completes when the stream is over.
    /// </summary>
    public Task Ended => _ended.Task;

    /// <summary>
    /// Goes on with another connection. The one before is closed.
    /// </summary>
    /// <param name="stream">The new connection, past its first frame.</param>
    /// <param name="datagrams">Where its pictures may go as datagrams.</param>
    /// <returns>False when the stream is over.</returns>
    public bool Renew(Stream stream, DatagramPlace? datagrams = null)
    {
        Stream before;
        TaskCompletionSource renewed;

        lock (_lock)
        {
            if (_ended.Task.IsCompleted)
            {
                return false;
            }

            before = _stream;
            _stream = stream;
            Datagrams = datagrams;
            Renewals++;
            renewed = _renewed;
            _renewed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        before.Dispose();
        renewed.TrySetResult();
        return true;
    }

    /// <summary>
    /// Ends the stream; a connection that comes for it later is not taken.
    /// </summary>
    public void End() => _ended.TrySetResult();

    /// <summary>
    /// Reads one frame.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The frame, or null when the stream is over.</returns>
    public async Task<byte[]?> ReadAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
            var (stream, renewed) = Current();
            var broken = true;

            try
            {
                if (await EnvelopeFraming.ReadFrameAsync(stream, EnvelopeFraming.MaxMediaLength, cancellationToken) is { } frame)
                {
                    return frame;
                }

                broken = false;
            }
            catch (Exception exception) when (exception is IOException or ObjectDisposedException && _goesOn > TimeSpan.Zero)
            {
            }

            if (!await WaitAsync(renewed, broken, cancellationToken))
            {
                return null;
            }
        }
    }

    /// <summary>
    /// Writes one frame. One that could not be written before the connection was replaced is left out: the receiver gets a
    /// key frame next.
    /// </summary>
    /// <param name="message">Frame.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>False when the stream is over.</returns>
    public async Task<bool> WriteAsync(IMessage message, CancellationToken cancellationToken)
    {
        var (stream, renewed) = Current();

        if (_ended.Task.IsCompleted)
        {
            return false;
        }

        try
        {
            await EnvelopeFraming.WriteFrameAsync(stream, message, cancellationToken);
            return true;
        }
        catch (Exception exception) when (exception is IOException or ObjectDisposedException)
        {
            return await WaitAsync(renewed, broken: true, cancellationToken);
        }
    }

    /// <summary>
    /// For a stream the PC writes: watches the phone's silent side, which is the only way to notice that it left while there
    /// is nothing to write.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when the stream is over or the watching was cancelled.</returns>
    public async Task WatchAsync(CancellationToken cancellationToken)
    {
        var buffer = new byte[256];

        while (!_ended.Task.IsCompleted)
        {
            var (stream, renewed) = Current();
            var broken = false;

            try
            {
                while (await stream.ReadAsync(buffer, cancellationToken) > 0)
                {
                }
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception exception) when (exception is IOException or ObjectDisposedException)
            {
                broken = true;
            }

            try
            {
                if (!await WaitAsync(renewed, broken, cancellationToken))
                {
                    return;
                }
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    private (Stream Stream, Task Renewed) Current()
    {
        lock (_lock)
        {
            return (_stream, _renewed.Task);
        }
    }

    private async Task<bool> WaitAsync(Task renewed, bool broken, CancellationToken cancellationToken)
    {
        var wait = _goesOn == TimeSpan.Zero ? TimeSpan.Zero : broken ? _goesOn : _afterClosing;

        if (wait > TimeSpan.Zero && !renewed.IsCompleted)
        {
            await Task.WhenAny(renewed, _ended.Task, Task.Delay(wait, _time, cancellationToken));
        }

        cancellationToken.ThrowIfCancellationRequested();

        lock (_lock)
        {
            // Under the lock: a connection that comes at this moment either replaced this one or is refused.
            if (renewed.IsCompleted && !_ended.Task.IsCompleted)
            {
                return true;
            }

            if (_renewed.Task == renewed)
            {
                _ended.TrySetResult();
                return false;
            }

            return !_ended.Task.IsCompleted;
        }
    }
}
