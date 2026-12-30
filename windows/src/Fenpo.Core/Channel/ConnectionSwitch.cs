namespace Fenpo.Core.Channel;

/// <summary>
/// Whether Fenpo stays connected to the phone at all. The user turns it off with "Disconnect"; it is on again when Fenpo
/// starts, so a forgotten switch never looks like a broken connection for long.
/// </summary>
public sealed class ConnectionSwitch
{
    private readonly Lock _lock = new();
    private bool _isOff;

    /// <summary>
    /// Raised after the switch changed, on the caller's thread.
    /// </summary>
    public event EventHandler? Changed;

    /// <summary>
    /// Gets a value indicating whether the user ended the connection on purpose.
    /// </summary>
    public bool IsOff
    {
        get
        {
            lock (_lock)
            {
                return _isOff;
            }
        }
    }

    /// <summary>
    /// Lets phones connect, or ends every connection and lets none in.
    /// </summary>
    /// <param name="on">True to be connected.</param>
    public void Turn(bool on)
    {
        lock (_lock)
        {
            if (_isOff == !on)
            {
                return;
            }

            _isOff = !on;
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }
}
