using Fenpo.Core.Devices;
using Microsoft.Extensions.Logging;

namespace Fenpo.Bluetooth.AppChannel;

/// <summary>
/// Owns the Fenpo channel's GATT service: starts it, starts it again while that fails and rebuilds it when Windows lost
/// it (Bluetooth turned off, the PC slept). One loop does all of it, so there is never a second service next to the
/// first.
/// </summary>
/// <param name="start">Starts the channel and says how that went; does nothing when it runs.</param>
/// <param name="stop">Stops the channel and lets go of everything the start made.</param>
/// <param name="logger">Logger.</param>
/// <param name="time">Clock, for tests.</param>
public sealed class ChannelSupervisor(Func<Task<BluetoothState>> start, Func<Task> stop, ILogger logger, TimeProvider? time = null)
{
    private readonly Func<Task<BluetoothState>> _start = start;
    private readonly Func<Task> _stop = stop;
    private readonly ILogger _logger = logger;
    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly ChannelRetrySchedule _schedule = new();
    private readonly Lock _lock = new();
    private TaskCompletionSource _signal = NewSignal();
    private bool _rebuild;
    private volatile BluetoothState _state = BluetoothState.Starting;

    /// <summary>
    /// Raised with the new state, on a background thread.
    /// </summary>
    public event EventHandler<BluetoothState>? StateChanged;

    /// <summary>
    /// Gets what Bluetooth on this PC can do for the channel.
    /// </summary>
    public BluetoothState State => _state;

    /// <summary>
    /// Tries now instead of at the next turn: Bluetooth came on or an adapter was plugged in. Leaves a running channel
    /// alone.
    /// </summary>
    public void TryNow() => Signal(rebuild: false);

    /// <summary>
    /// Takes the channel down, running or not, and starts it from scratch: Windows lost the service, or may have.
    /// </summary>
    public void Rebuild() => Signal(rebuild: true);

    /// <summary>
    /// Keeps the channel running until cancelled. A failing start never ends it.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that ends when cancelled.</returns>
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            var rebuild = TakeSignal(out var signal);

            if (rebuild || _state != BluetoothState.Running)
            {
                SetState(await AttemptAsync(rebuild));
            }

            if (_state == BluetoothState.Running)
            {
                _schedule.Reset();
            }

            try
            {
                await signal.WaitAsync(_state == BluetoothState.Running ? Timeout.InfiniteTimeSpan : _schedule.Next(), _time, cancellationToken);
                _schedule.Reset();
            }
            catch (TimeoutException)
            {
                // Nothing happened; the next try is due.
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    private static TaskCompletionSource NewSignal() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private async Task<BluetoothState> AttemptAsync(bool rebuild)
    {
        try
        {
            if (rebuild)
            {
                await _stop();
            }

            return await _start();
        }
        catch (Exception exception)
        {
            // Whatever Windows' Bluetooth throws while the adapter comes or goes: the next try may work.
            _logger.LogWarning(exception, "Starting the Fenpo BLE channel failed");
            return BluetoothState.Retrying;
        }
    }

    private void SetState(BluetoothState state)
    {
        if (_state == state)
        {
            return;
        }

        _logger.LogInformation("Fenpo BLE channel: {Before} -> {State}", _state, state);
        _state = state;
        StateChanged?.Invoke(this, state);
    }

    private void Signal(bool rebuild)
    {
        lock (_lock)
        {
            _rebuild |= rebuild;
            _signal.TrySetResult();
        }
    }

    // What was asked for so far; anything asked for from here on ends the next wait.
    private bool TakeSignal(out Task next)
    {
        lock (_lock)
        {
            var rebuild = _rebuild;
            _rebuild = false;

            if (_signal.Task.IsCompleted)
            {
                _signal = NewSignal();
            }

            next = _signal.Task;
            return rebuild;
        }
    }
}
