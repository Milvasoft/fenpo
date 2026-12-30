namespace Fenpo.Transport.Peers;

/// <summary>
/// How an attempt to pair two PCs ended.
/// </summary>
public enum PcPairingEnd
{
    /// <summary>Both users said yes.</summary>
    Paired,

    /// <summary>One of them said no.</summary>
    Refused,

    /// <summary>Nobody answered in time, or the connection broke.</summary>
    Lost,

    /// <summary>The other PC could not be reached.</summary>
    Unreachable,

    /// <summary>The other PC takes no pairing now: its page for it is not open, or it is busy with another one.</summary>
    NotReady,
}

/// <summary>
/// Two PCs that show the same six digits and wait for both users.
/// </summary>
/// <param name="name">The other PC's name.</param>
/// <param name="code">The digits.</param>
/// <param name="asked">Whether this PC asked.</param>
public sealed class PcPairing(string name, string code, bool asked)
{
    private readonly TaskCompletionSource<bool> _answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource<PcPairingEnd> _end = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>
    /// Gets the other PC's name, as it says it.
    /// </summary>
    public string Name { get; } = name;

    /// <summary>
    /// Gets the six digits.
    /// </summary>
    public string Code { get; } = code;

    /// <summary>
    /// Gets a value indicating whether this PC asked for it.
    /// </summary>
    public bool Asked { get; } = asked;

    /// <summary>
    /// Gets how it ended.
    /// </summary>
    public Task<PcPairingEnd> End => _end.Task;

    /// <summary>
    /// Gets this PC's user's answer.
    /// </summary>
    internal Task<bool> Answer => _answer.Task;

    /// <summary>
    /// Says whether the digits are the same.
    /// </summary>
    /// <param name="same">True to pair.</param>
    public void Decide(bool same) => _answer.TrySetResult(same);

    /// <summary>
    /// Ends it.
    /// </summary>
    /// <param name="end">How.</param>
    internal void Finish(PcPairingEnd end) => _end.TrySetResult(end);
}
