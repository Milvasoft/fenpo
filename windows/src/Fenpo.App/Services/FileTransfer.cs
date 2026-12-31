using Fenpo.Core.Transfers;

namespace Fenpo.App.Services;

/// <summary>
/// Where a file transfer stands.
/// </summary>
public enum FileTransferState
{
    /// <summary>Offered, waiting for the other side to accept or for the phone to connect.</summary>
    Waiting,

    /// <summary>Bytes are moving.</summary>
    InProgress,

    /// <summary>The connection broke; the transfer goes on by itself when the phone is back.</summary>
    Paused,

    /// <summary>Sent while the phone was away; goes out when it comes.</summary>
    Queued,

    /// <summary>Every file arrived.</summary>
    Completed,

    /// <summary>The phone said no.</summary>
    Declined,

    /// <summary>Stopped on either side.</summary>
    Cancelled,

    /// <summary>The connection broke or a file did not check out.</summary>
    Failed,
}

/// <summary>
/// One transfer of one or more files between the PC and the phone, as the Files page shows it.
/// </summary>
public sealed class FileTransfer
{
    private readonly Lock _lock = new();
    private ulong _bytesDone;
    private FileTransferState _state = FileTransferState.Waiting;
    private long _lastByteAt = Environment.TickCount64;
    private TaskCompletionSource? _hold;

    /// <summary>
    /// Initializes a new instance of the <see cref="FileTransfer"/> class.
    /// </summary>
    /// <param name="id">Transfer id.</param>
    /// <param name="deviceId">Phone id.</param>
    /// <param name="incoming">True for phone to PC.</param>
    /// <param name="files">Files from the offer.</param>
    /// <param name="sourcePaths">Files on the PC for an outgoing transfer; empty for incoming.</param>
    public FileTransfer(string id, string deviceId, bool incoming, IReadOnlyList<Protocol.V1.FileInfo> files, IReadOnlyList<string> sourcePaths)
    {
        Id = id;
        DeviceId = deviceId;
        Incoming = incoming;
        Files = files;
        SourcePaths = sourcePaths;
        TotalBytes = files.Aggregate(0ul, (sum, f) => sum + f.Size);
    }

    /// <summary>
    /// Raised from any thread when the state or the progress changed.
    /// </summary>
    public event EventHandler? Changed;

    /// <summary>Gets the transfer id.</summary>
    public string Id { get; }

    /// <summary>Gets when the transfer was offered.</summary>
    public DateTimeOffset StartedAt { get; } = DateTimeOffset.Now;

    /// <summary>Gets the phone id.</summary>
    public string DeviceId { get; }

    /// <summary>Gets a value indicating whether the files come from the phone.</summary>
    public bool Incoming { get; }

    /// <summary>Gets the files from the offer.</summary>
    public IReadOnlyList<Protocol.V1.FileInfo> Files { get; }

    /// <summary>Gets the PC files of an outgoing transfer (for "Retry").</summary>
    public IReadOnlyList<string> SourcePaths { get; }

    /// <summary>Gets the phone's folder an outgoing transfer goes into (files.proto); empty for the phone's own choice.</summary>
    public string Destination { get; init; } = string.Empty;

    /// <summary>Gets where the received files were saved.</summary>
    public IReadOnlyList<string> SavedPaths { get; private set; } = [];

    /// <summary>Gets the size of all files.</summary>
    public ulong TotalBytes { get; }

    /// <summary>Gets the bytes moved so far.</summary>
    public ulong BytesDone => Interlocked.Read(ref _bytesDone);

    /// <summary>Gets the state.</summary>
    public FileTransferState State
    {
        get
        {
            lock (_lock)
            {
                return _state;
            }
        }
    }

    /// <summary>Gets a value indicating whether the transfer has ended.</summary>
    public bool IsFinished => HasEnded(State);

    /// <summary>Gets how long no new byte moved.</summary>
    internal TimeSpan SinceLastByte => TimeSpan.FromMilliseconds(Environment.TickCount64 - Interlocked.Read(ref _lastByteAt));

    /// <summary>Gets or sets the current offer and its data connection.</summary>
    internal TransferAttempt Attempt { get; set; } = new();

    /// <summary>Gets or sets the PC's own request this incoming transfer answers, or null.</summary>
    internal Expected? Expected { get; set; }

    /// <summary>Gets or sets a value indicating whether the phone backs up a photo with it.</summary>
    internal bool Backup { get; set; }

    /// <summary>Gets or sets what arrived so far of an incoming transfer.</summary>
    internal IncomingBatch? Batch { get; set; }

    /// <summary>
    /// Gets or sets the folder an incoming transfer is saved to; null for the incoming folder.
    /// </summary>
    internal string? Folder { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the transfer stays out of the Files list and its notifications (a file
    /// the phone's Files app opened, a photo the PC asked for).
    /// </summary>
    internal bool Quiet { get; set; }

    /// <summary>Gets or sets a value indicating whether the phone's user threw the photos (CAPABILITY_THROW).</summary>
    internal bool Thrown { get; set; }

    /// <summary>Gets or sets a value indicating whether files that were sent and not thrown fly in all the same.</summary>
    internal bool Flies { get; set; }

    /// <summary>Gets the cancellation source for the whole transfer.</summary>
    internal CancellationTokenSource Cancellation { get; } = new();

    /// <summary>
    /// Gets a value indicating whether the user paused it, here or on the phone.
    /// </summary>
    public bool OnHold => _hold is not null;

    /// <summary>
    /// Gets a value indicating whether it can go on where it stopped, so it can be paused.
    /// </summary>
    public bool CanResume { get; internal set; }

    /// <summary>
    /// Gets or sets a value indicating whether the phone does not know yet that it was paused or goes on.
    /// </summary>
    internal bool HoldUntold { get; set; }

    /// <summary>
    /// Pauses it or lets it go on.
    /// </summary>
    /// <param name="hold">Paused.</param>
    /// <returns>False when it already was so or has ended.</returns>
    internal bool SetHold(bool hold)
    {
        TaskCompletionSource? before;

        lock (_lock)
        {
            if (hold == OnHold || (hold && HasEnded(_state)))
            {
                return false;
            }

            before = _hold;
            _hold = hold ? new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously) : null;
        }

        // The time it stood still does not count.
        Interlocked.Exchange(ref _lastByteAt, Environment.TickCount64);
        before?.TrySetResult();
        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    /// <summary>
    /// Waits until it may go on.
    /// </summary>
    /// <param name="most">Longest wait.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>False when nobody let it go on.</returns>
    internal async Task<bool> WaitForHoldAsync(TimeSpan most, CancellationToken cancellationToken = default)
    {
        try
        {
            while (_hold is { } hold)
            {
                await hold.Task.WaitAsync(most, cancellationToken);
            }

            return true;
        }
        catch (TimeoutException)
        {
            return false;
        }
    }

    /// <summary>
    /// Moves to a new state unless the transfer already ended.
    /// </summary>
    /// <param name="state">New state.</param>
    /// <returns>True when the state changed.</returns>
    internal bool SetState(FileTransferState state)
    {
        lock (_lock)
        {
            if (_state == state || HasEnded(_state))
            {
                return false;
            }

            _state = state;
        }

        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    /// <summary>
    /// Records progress.
    /// </summary>
    /// <param name="bytes">Bytes moved so far.</param>
    internal void SetProgress(ulong bytes)
    {
        if (Interlocked.Exchange(ref _bytesDone, bytes) != bytes)
        {
            Interlocked.Exchange(ref _lastByteAt, Environment.TickCount64);
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Records the saved files of an incoming transfer.
    /// </summary>
    /// <param name="paths">Paths.</param>
    internal void SetSaved(IReadOnlyList<string> paths) => SavedPaths = paths;

    private static bool HasEnded(FileTransferState state) => state is not (FileTransferState.Waiting or FileTransferState.InProgress or FileTransferState.Paused or FileTransferState.Queued);
}
