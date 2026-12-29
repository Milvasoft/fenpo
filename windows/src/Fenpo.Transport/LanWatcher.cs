using System.Net;
using System.Net.NetworkInformation;

namespace Fenpo.Transport;

/// <summary>
/// Tells when the PC's addresses in the LAN and in the user's VPN changed. Windows reports one change of network as several events, so it waits until
/// they are over and compares what is there then.
/// </summary>
public sealed class LanWatcher : IDisposable
{
    /// <summary>
    /// How long it has to be quiet before the addresses are read again.
    /// </summary>
    public static readonly TimeSpan Settle = TimeSpan.FromSeconds(2);

    private readonly Func<IReadOnlyList<IPAddress>> _read;
    private readonly ITimer _timer;
    private readonly Lock _lock = new();
    private IReadOnlyList<IPAddress> _addresses;
    private bool _again;

    /// <summary>
    /// Initializes a new instance of the <see cref="LanWatcher"/> class, watching the PC's own network adapters.
    /// </summary>
    public LanWatcher()
        : this(() => [.. ControlServer.LanAddresses(), .. ControlServer.VpnAddresses().Select(v => v.Address)], TimeProvider.System) => NetworkChange.NetworkAddressChanged += OnSystemChange;

    /// <summary>
    /// Initializes a new instance of the <see cref="LanWatcher"/> class with its own source of addresses.
    /// </summary>
    /// <param name="read">Reads the addresses.</param>
    /// <param name="time">Clock.</param>
    public LanWatcher(Func<IReadOnlyList<IPAddress>> read, TimeProvider time)
    {
        _read = read;
        _addresses = read();
        _timer = time.CreateTimer(_ => Check(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    }

    /// <summary>
    /// Raised on a background thread with the addresses after they changed, or after <see cref="Renew"/>.
    /// </summary>
    public event EventHandler<IReadOnlyList<IPAddress>>? Changed;

    /// <summary>
    /// Gets the addresses as last seen.
    /// </summary>
    public IReadOnlyList<IPAddress> Addresses
    {
        get
        {
            lock (_lock)
            {
                return _addresses;
            }
        }
    }

    /// <summary>
    /// Something about the network changed; the addresses are compared once it is quiet.
    /// </summary>
    public void Touch() => _timer.Change(Settle, Timeout.InfiniteTimeSpan);

    /// <summary>
    /// Like <see cref="Touch"/>, but <see cref="Changed"/> is raised even with the same addresses (after sleep, when
    /// routers and phones may have forgotten the PC).
    /// </summary>
    public void Renew()
    {
        lock (_lock)
        {
            _again = true;
        }

        Touch();
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        NetworkChange.NetworkAddressChanged -= OnSystemChange;
        _timer.Dispose();
    }

    private void OnSystemChange(object? sender, EventArgs e) => Touch();

    private void Check()
    {
        IReadOnlyList<IPAddress> now;

        try
        {
            now = _read();
        }
        catch (NetworkInformationException)
        {
            // An adapter went away while it was read; its going raises another event.
            return;
        }

        lock (_lock)
        {
            if (!_again && now.SequenceEqual(_addresses))
            {
                return;
            }

            _again = false;
            _addresses = now;
        }

        Changed?.Invoke(this, now);
    }
}
