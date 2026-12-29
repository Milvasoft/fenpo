using Fenpo.Core.Channel;
using Fenpo.Protocol.V1;

namespace Fenpo.App.Services;

/// <summary>
/// One offer of a transfer with its data connection. A transfer that breaks gets a new attempt when the phone is back.
/// </summary>
internal sealed class TransferAttempt
{
    private int _taken;

    /// <summary>Gets or sets where in the transfer the bytes start.</summary>
    public ulong Offset { get; set; }

    /// <summary>Gets a value indicating whether the data connection was taken, or none is wanted any more.</summary>
    public bool Taken => Volatile.Read(ref _taken) != 0;

    /// <summary>Gets the source that stops only this attempt, because the phone offers the transfer again.</summary>
    public CancellationTokenSource Cancellation { get; } = new();

    /// <summary>Gets the phone's answer to an outgoing offer.</summary>
    public TaskCompletionSource<TransferAccept> Accepted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Gets the end of the data connection.</summary>
    public TaskCompletionSource DataDone { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Gets the phone's final report on an outgoing transfer.</summary>
    public TaskCompletionSource<TransferState> Confirmed { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>
    /// Takes the data connection; only the first caller gets it.
    /// </summary>
    /// <returns>True for the first caller.</returns>
    public bool TryTake() => Interlocked.Exchange(ref _taken, 1) == 0;
}

/// <summary>
/// Notices that a phone's Wi‑Fi connection went, or came anew: whatever was asked on the old one gets no answer.
/// </summary>
internal sealed class WifiWatch : IDisposable
{
    private readonly PhoneChannel _channel;
    private readonly string _deviceId;
    private readonly TaskCompletionSource _gone = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>
    /// Initializes a new instance of the <see cref="WifiWatch"/> class.
    /// </summary>
    /// <param name="channel">Channel.</param>
    /// <param name="deviceId">Phone.</param>
    public WifiWatch(PhoneChannel channel, string deviceId)
    {
        _channel = channel;
        _deviceId = deviceId;
        _channel.Changed += OnChanged;
        _channel.HelloReceived += OnHello;
        OnChanged(null, EventArgs.Empty);
    }

    /// <summary>
    /// Waits for an answer as long as the connection lives.
    /// </summary>
    /// <typeparam name="T">Kind of answer.</typeparam>
    /// <param name="answer">Answer.</param>
    /// <param name="limit">Longest wait.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The answer.</returns>
    /// <exception cref="IOException">The connection went first.</exception>
    /// <exception cref="TimeoutException">The phone is there but does not answer.</exception>
    public async Task<T> WaitAsync<T>(Task<T> answer, TimeSpan limit, CancellationToken cancellationToken)
    {
        await Task.WhenAny(answer, _gone.Task, Task.Delay(limit, cancellationToken));

        if (answer.IsCompleted)
        {
            return await answer;
        }

        cancellationToken.ThrowIfCancellationRequested();
        throw _gone.Task.IsCompleted ? new IOException("The phone left Wi-Fi") : new TimeoutException("The phone did not answer");
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        _channel.Changed -= OnChanged;
        _channel.HelloReceived -= OnHello;
    }

    private void OnChanged(object? sender, EventArgs e)
    {
        if (_channel.Phone?.DeviceId != _deviceId || !_channel.WifiConnected)
        {
            _gone.TrySetResult();
        }
    }

    private void OnHello(object? sender, ChannelMessage hello)
    {
        if (hello.OverWifi && hello.Device.DeviceId == _deviceId)
        {
            _gone.TrySetResult();
        }
    }
}

/// <summary>
/// Someone cancelled a transfer the PC asked for, on the phone or in the list.
/// </summary>
internal sealed class TransferCancelledException() : IOException("The transfer was cancelled");

/// <summary>
/// Files the PC asked the phone for.
/// </summary>
/// <param name="Folder">Where they go.</param>
/// <param name="Listed">Whether the transfer shows in the Files list.</param>
internal sealed record Expected(string Folder, bool Listed)
{
    /// <summary>Gets the phone's offer.</summary>
    public TaskCompletionSource Offered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Gets the saved files.</summary>
    public TaskCompletionSource<IReadOnlyList<string>> Done { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
}
