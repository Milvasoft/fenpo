using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;
using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;
using Windows.Devices.Radios;

namespace Fenpo.Bluetooth.Link;

/// <summary>
/// Tells when Bluetooth on this PC comes or goes: turned on or off in Windows, or a USB adapter plugged in or pulled
/// out.
/// </summary>
internal sealed class RadioWatcher(ILogger logger) : IDisposable
{
    private readonly ILogger _logger = logger;
    private readonly Lock _lock = new();
    private readonly Dictionary<string, Radio> _radios = [];
    private DeviceWatcher? _watcher;
    private bool? _on;

    /// <summary>
    /// Raised when Bluetooth came on, or once at the start when it is on.
    /// </summary>
    public event EventHandler? TurnedOn;

    /// <summary>
    /// Raised when Bluetooth went off or its last adapter is gone.
    /// </summary>
    public event EventHandler? TurnedOff;

    /// <summary>
    /// Starts watching.
    /// </summary>
    public void Start()
    {
        try
        {
            _watcher = DeviceInformation.CreateWatcher(BluetoothAdapter.GetDeviceSelector());
            _watcher.Added += OnAdded;
            _watcher.Removed += OnRemoved;

            // Without a handler Windows raises neither Added nor Removed after the first round.
            _watcher.Updated += (sender, e) => { };
            _watcher.Start();
        }
        catch (Exception exception) when (exception is COMException or InvalidOperationException or UnauthorizedAccessException)
        {
            // The channel is then only tried again at its own pace.
            _logger.LogWarning(exception, "Watching the Bluetooth adapter failed");
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (_watcher is { } watcher)
        {
            watcher.Added -= OnAdded;
            watcher.Removed -= OnRemoved;

            if (watcher.Status is DeviceWatcherStatus.Started or DeviceWatcherStatus.EnumerationCompleted)
            {
                watcher.Stop();
            }

            _watcher = null;
        }

        lock (_lock)
        {
            foreach (var radio in _radios.Values)
            {
                radio.StateChanged -= OnStateChanged;
            }

            _radios.Clear();
        }
    }

    private async void OnAdded(DeviceWatcher sender, DeviceInformation device)
    {
        try
        {
            var adapter = await BluetoothAdapter.FromIdAsync(device.Id);

            if (adapter is null || await adapter.GetRadioAsync() is not { } radio)
            {
                return;
            }

            lock (_lock)
            {
                if (_radios.Remove(device.Id, out var before))
                {
                    before.StateChanged -= OnStateChanged;
                }

                _radios[device.Id] = radio;
                radio.StateChanged += OnStateChanged;
            }

            Report();
        }
        catch (Exception exception)
        {
            // Nobody awaits this; an adapter pulled out at once must not end Fenpo.
            _logger.LogWarning(exception, "Reading the Bluetooth adapter failed");
        }
    }

    private void OnRemoved(DeviceWatcher sender, DeviceInformationUpdate device)
    {
        lock (_lock)
        {
            if (!_radios.Remove(device.Id, out var radio))
            {
                return;
            }

            radio.StateChanged -= OnStateChanged;
        }

        Report();
    }

    private void OnStateChanged(Radio sender, object args) => Report();

    // Several events tell of one change; only the change itself goes on. Raised under the lock so that "off" and "on"
    // cannot overtake each other; the listeners only leave a note.
    private void Report()
    {
        lock (_lock)
        {
            var on = _radios.Values.Any(radio => radio.State == RadioState.On);

            if (_on == on)
            {
                return;
            }

            _on = on;
            _logger.LogInformation("Bluetooth is {State}", on ? "on" : "off");
            (on ? TurnedOn : TurnedOff)?.Invoke(this, EventArgs.Empty);
        }
    }
}
