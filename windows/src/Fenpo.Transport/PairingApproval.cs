using Fenpo.Protocol.V1;

namespace Fenpo.Transport;

/// <summary>
/// A phone that presented a valid pairing token and waits for the PC's user to allow it. The user sees the phone's name
/// and platform on the pairing screen (FNP-WIN-02): a token read from a shared screen is not enough by itself.
/// </summary>
public sealed class PairingApproval(string deviceName, DevicePlatform platform)
{
    private readonly TaskCompletionSource<bool> _decision = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>
    /// Gets the phone's name as it reported it.
    /// </summary>
    public string DeviceName { get; } = deviceName;

    /// <summary>
    /// Gets the phone's platform as it reported it.
    /// </summary>
    public DevicePlatform Platform { get; } = platform;

    /// <summary>
    /// Gets a task that completes with the user's answer, or with false when the time to answer ran out. A question
    /// still on the screen then has to go: the phone was told already.
    /// </summary>
    public Task<bool> Decision => _decision.Task;

    /// <summary>
    /// Records the user's answer. Only the first answer counts.
    /// </summary>
    /// <param name="allow">True to pair the phone.</param>
    public void Decide(bool allow) => _decision.TrySetResult(allow);

    /// <summary>
    /// Ends the question without an answer.
    /// </summary>
    /// <returns>False when the user answered just before.</returns>
    internal bool Expire() => _decision.TrySetResult(false);
}
