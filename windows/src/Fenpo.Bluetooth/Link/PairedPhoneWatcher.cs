using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;
using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;

namespace Fenpo.Bluetooth.Link;

/// <summary>
/// Tells when Windows pairs or removes a Bluetooth LE device. A phone paired again keeps its id, so the list of paired
/// devices alone does not show that it was.
/// </summary>
internal sealed class PairedPhoneWatcher(ILogger logger) : IDisposable
{
    private readonly ILogger _logger = logger;
    private DeviceWatcher? _watcher;
    private volatile bool _enumerated;

    /// <summary>
    /// Raised with the BluetoothLEDevice id of a device that was paired while Fenpo runs.
    /// </summary>
    public event EventHandler<string>? Paired;

    /// <summary>
    /// Raised when the paired devices are known for the first time and whenever one is added or removed.
    /// </summary>
    public event EventHandler? Changed;

    /// <summary>
    /// Starts watching.
    /// </summary>
    public void Start()
    {
        try
        {
            _watcher = DeviceInformation.CreateWatcher(BluetoothLEDevice.GetDeviceSelectorFromPairingState(true));
            _watcher.Added += OnAdded;
            _watcher.Removed += OnRemoved;
            _watcher.EnumerationCompleted += OnEnumerationCompleted;

            // Without a handler Windows raises neither Added nor Removed after the first round.
            _watcher.Updated += (sender, e) => { };
            _watcher.Start();
        }
        catch (Exception exception) when (exception is COMException or InvalidOperationException or UnauthorizedAccessException)
        {
            // The search still looks for paired phones every few seconds.
            _logger.LogWarning(exception, "Watching for new Bluetooth pairings failed");
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (_watcher is not { } watcher)
        {
            return;
        }

        watcher.Added -= OnAdded;
        watcher.Removed -= OnRemoved;
        watcher.EnumerationCompleted -= OnEnumerationCompleted;

        if (watcher.Status is DeviceWatcherStatus.Started or DeviceWatcherStatus.EnumerationCompleted)
        {
            watcher.Stop();
        }

        _watcher = null;
    }

    private void OnAdded(DeviceWatcher sender, DeviceInformation device)
    {
        if (!_enumerated)
        {
            return;
        }

        _logger.LogInformation("Windows paired {Name}", device.Name);
        Paired?.Invoke(this, device.Id);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void OnRemoved(DeviceWatcher sender, DeviceInformationUpdate device) => Changed?.Invoke(this, EventArgs.Empty);

    private void OnEnumerationCompleted(DeviceWatcher sender, object args)
    {
        _enumerated = true;
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
