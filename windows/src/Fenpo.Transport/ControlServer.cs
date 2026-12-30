using System.Collections.Concurrent;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using Fenpo.Core.Channel;
using Fenpo.Core.Network;
using Fenpo.Core.Pairing;
using Fenpo.Core.Transfers;
using Fenpo.Transport.Peers;
using Fenpo.Protocol.V1;
using Google.Protobuf;
using Microsoft.Extensions.Logging;
using Ping = Fenpo.Protocol.V1.Ping;

namespace Fenpo.Transport;

/// <summary>
/// The ④ control connection: TLS 1.3 with a client certificate required. A connection either pairs (PairingRequest with
/// the QR's one-time token; the phone's certificate is pinned from TLS, not from what it claims) and then continues as a
/// session, or opens a session directly with Hello from a pinned certificate (protocol/fenpo/v1/pairing.proto). A
/// connection whose first frame is a bare TransferStreamHeader is a file transfer's data connection instead and goes to
/// the <see cref="ITransferDataConnections"/> given to <see cref="UseTransfers"/> (protocol/README.md, File transfer).
/// </summary>
public sealed class ControlServer(
    PcCertificate certificate,
    PairingTokens tokens,
    IPairedAppDevices devices,
    IBleCounters counters,
    PcIdentity identity,
    ILogger<ControlServer> logger,
    TimeProvider? time = null) : IAsyncDisposable
{
    private static readonly TimeSpan _firstMessageTimeout = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan _handshakeTimeout = TimeSpan.FromSeconds(15);

    // Below this the timer would only spin on rounding.
    private static readonly TimeSpan _shortestCheckWait = TimeSpan.FromMilliseconds(50);
    private static readonly int _maxConnections = 128;
    private const int _portAttempts = 5;
    private readonly SemaphoreSlim _connectionSlots = new(_maxConnections, _maxConnections);

    private readonly PcCertificate _certificate = certificate;
    private readonly PairingTokens _tokens = tokens;
    private readonly IPairedAppDevices _devices = devices;
    private readonly IBleCounters _counters = counters;
    private readonly PcIdentity _identity = identity;
    private readonly ILogger<ControlServer> _logger = logger;
    private readonly TimeProvider _time = time ?? TimeProvider.System;

    // A phone may hold several sessions at once: the app's own and short ones from its extensions (share sheet).
    private readonly ConcurrentDictionary<Session, byte> _sessions = new();

    // The session each phone's messages go to, as last reported by SessionChanged.
    private readonly Dictionary<string, Session> _sending = [];
    private readonly Lock _sendingLock = new();
    private readonly Lock _checkLock = new();
    private Timer? _checkTimer;
    private long _nextNonce;
    private ITransferDataConnections? _transfers;
    private IMediaStreamConnections? _mediaStreams;
    private IPeerConnections? _peers;
    private TcpListener? _listener;
    private CancellationTokenSource? _stop;

    /// <summary>
    /// How long the PC's user has to answer a phone that asks to pair.
    /// </summary>
    public static readonly TimeSpan ApprovalTimeout = TimeSpan.FromSeconds(60);

    /// <summary>
    /// Raised after a phone paired, with the platform it reported.
    /// </summary>
    public event EventHandler<(PairedAppDevice Device, DevicePlatform Platform)>? Paired;

    /// <summary>
    /// Raised when a phone's attempt to pair ended without a pairing, with the reason. Every attempt ends with this or
    /// with <see cref="Paired"/>, unless the phone left while the question was open.
    /// </summary>
    public event EventHandler<FailedPairing>? PairingFailed;

    /// <summary>
    /// Gets or sets who may open a media stream (camera, screen). Without one, no stream opens.
    /// </summary>
    public Func<PairedAppDevice, bool>? MediaStreamAllowed { get; set; }

    /// <summary>
    /// Raised when a phone presented a valid pairing token. The handler shows the request to the user and answers with
    /// <see cref="PairingApproval.Decide"/>. Without a handler, or without an answer in time, the phone is not paired.
    /// </summary>
    public event EventHandler<PairingApproval>? PairingApprovalRequested;

    /// <summary>
    /// Raised with true when a paired phone's first session opens and again whenever its messages start to go to another
    /// session, and with false when its last session closes. Two sessions may change at the same moment on different
    /// threads; <see cref="IsConnected"/> tells what is true now.
    /// </summary>
    public event EventHandler<(PairedAppDevice Device, bool Connected)>? SessionChanged;

    /// <summary>
    /// Raised with the phone's Hello when its session opens, just before <see cref="SessionChanged"/>.
    /// </summary>
    public event EventHandler<(PairedAppDevice Device, Hello Hello)>? HelloReceived;

    /// <summary>
    /// Raised when a phone's session went on over a new connection. Its other connections may have broken with the old one.
    /// </summary>
    public event EventHandler<PairedAppDevice>? SessionResumed;

    /// <summary>
    /// Raised for session messages the server does not answer itself, with the session to answer on
    /// (<see cref="ReplyAsync"/>).
    /// </summary>
    public event EventHandler<(PairedAppDevice Device, Envelope Envelope, object Session)>? MessageReceived;

    /// <summary>
    /// Gets the port the server listens on, or 0 before it started.
    /// </summary>
    public int Port { get; private set; }

    /// <summary>
    /// Gets the QR code's content for the current token.
    /// </summary>
    /// <returns>The pairing URI.</returns>
    public PairingUri PairingUri() => new(_identity.DeviceId, _identity.DeviceName, Endpoints(), _certificate.Fingerprint, _tokens.Current);

    /// <summary>
    /// Sets who takes file transfer data connections; without one they are closed. Set before <see cref="Start"/>.
    /// </summary>
    /// <param name="transfers">File transfers.</param>
    public void UseTransfers(ITransferDataConnections transfers) => _transfers = transfers;

    /// <summary>
    /// Sets who takes media connections (camera, screen); without one they are closed. Set before <see cref="Start"/>.
    /// </summary>
    /// <param name="mediaStreams">Media streams.</param>
    public void UseMediaStreams(IMediaStreamConnections mediaStreams) => _mediaStreams = mediaStreams;

    /// <summary>
    /// Sets who takes the connections of the user's other PCs; without one they are closed.
    /// </summary>
    /// <param name="peers">Other PCs.</param>
    public void UsePeers(IPeerConnections peers) => _peers = peers;

    /// <summary>
    /// Starts listening on every interface.
    /// </summary>
    /// <param name="preferredPort">Port to try first, so earlier QR codes and phones keep working; 0 for any.</param>
    public void Start(int preferredPort)
    {
        if (_listener is not null)
        {
            return;
        }

        _listener = Listen(preferredPort);

        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _stop = new CancellationTokenSource();

        // Runs only while a phone is connected (ScheduleCheck).
        _checkTimer = new Timer(_ => OnCheckTimer(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        _ = Task.Run(() => AcceptLoopAsync(_listener, _stop.Token));
        _logger.LogInformation("Fenpo control server listening on port {Port}", Port);
    }

    // When another program holds the port, the ones right after it come first: with the same program there every time
    // phones find Fenpo again without asking.
    private static TcpListener Listen(int preferredPort)
    {
        for (var port = preferredPort; preferredPort != 0 && port <= Math.Min(preferredPort + _portAttempts, IPEndPoint.MaxPort); port++)
        {
            var listener = new TcpListener(IPAddress.Any, port);

            try
            {
                listener.Start();
                return listener;
            }
            catch (SocketException)
            {
                listener.Dispose();
            }
        }

        var any = new TcpListener(IPAddress.Any, 0);
        any.Start();
        return any;
    }

    /// <summary>
    /// Sends a message to a connected phone, on its best session (<see cref="SessionLiveness.BestFirst"/>). A session
    /// that cannot be written to is closed and the next one is tried.
    /// </summary>
    /// <param name="deviceId">Phone id.</param>
    /// <param name="envelope">Message.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>False when the phone is not connected.</returns>
    public async Task<bool> SendAsync(string deviceId, Envelope envelope, CancellationToken cancellationToken = default)
    {
        foreach (var session in BestFirst(deviceId))
        {
            if (await SendOnAsync(session, envelope, cancellationToken))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Answers on the session a message came on (an extension's request goes back to the extension).
    /// </summary>
    /// <param name="session">Session from <see cref="MessageReceived"/>.</param>
    /// <param name="envelope">Answer.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>False when that session is gone.</returns>
    public Task<bool> ReplyAsync(object session, Envelope envelope, CancellationToken cancellationToken = default) => session is Session open && _sessions.ContainsKey(open) ? SendOnAsync(open, envelope, cancellationToken) : Task.FromResult(false);

    private async Task<bool> SendOnAsync(Session session, Envelope envelope, CancellationToken cancellationToken)
    {
        try
        {
            await session.SendAsync(envelope, cancellationToken);
            return true;
        }
        catch (Exception exception) when (exception is IOException or ObjectDisposedException)
        {
            _logger.LogDebug("Sending to {Phone} over Wi-Fi failed: {Reason}", session.Device.Name, exception.Message);

            // The message is kept, and goes out when the session goes on.
            if (session.Memory is not null && _sessions.ContainsKey(session))
            {
                session.DropConnection();
                return true;
            }

            await CloseAsync(session);
            return false;
        }
    }

    /// <summary>
    /// Pings every open session now, for example after the PC woke up, when a connection may be gone without the phone
    /// having been able to say so. Sessions that do not answer close as usual.
    /// </summary>
    public void PingAll()
    {
        foreach (var session in _sessions.Keys.Where(s => !s.IsAway))
        {
            session.Liveness.Ask(quick: false);
            _ = PingAsync(session);
        }

        ScheduleCheck();
    }

    /// <summary>
    /// Pings the sessions that were quiet and closes those that stopped answering. The server calls this itself when
    /// something is due; calling it more often does no harm.
    /// </summary>
    public void CheckSessions()
    {
        foreach (var session in _sessions.Keys)
        {
            if (session.IsAway)
            {
                if (session.Remaining <= TimeSpan.Zero)
                {
                    _logger.LogInformation("Fenpo app on {Phone} did not come back; its Wi-Fi session is over", session.Device.Name);
                    _ = CloseAsync(session);
                }

                continue;
            }

            switch (session.Liveness.Check())
            {
                case SessionCheck.Ping:
                    _ = PingAsync(session);
                    break;
                case SessionCheck.Dead when session.Memory is not null:
                    _logger.LogInformation("Fenpo app on {Phone} stopped answering; waiting for it to come back", session.Device.Name);
                    session.DropConnection();
                    break;
                case SessionCheck.Dead:
                    _logger.LogInformation("Fenpo app on {Phone} stopped answering; closing its Wi-Fi session", session.Device.Name);
                    _ = CloseAsync(session);
                    break;
            }
        }

        // A session that became doubtful gives way to another one of the same phone.
        foreach (var device in _sessions.Keys.Select(s => s.Device).DistinctBy(d => d.DeviceId).ToList())
        {
            UpdateSending(device);
        }

        ScheduleCheck();
    }

    private void OnCheckTimer()
    {
        try
        {
            CheckSessions();
        }
        catch (Exception exception)
        {
            // Nothing above a timer callback catches: a failing listener of SessionChanged would end the program.
            _logger.LogError(exception, "Checking the Wi-Fi sessions failed");
            ScheduleCheck();
        }
    }

    // One timer for all sessions, set to the next moment at which one of them can need something.
    private void ScheduleCheck()
    {
        lock (_checkLock)
        {
            var next = _sessions.Keys.Select(s => (TimeSpan?)(s.IsAway ? s.Remaining : s.Liveness.NextCheck())).Min();
            _checkTimer?.Change(next is { } due ? (due > _shortestCheckWait ? due : _shortestCheckWait) : Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        }
    }

    private Task<bool> PingAsync(Session session) => SendOnAsync(session, new Envelope { Ping = new Ping { Nonce = (ulong)Interlocked.Increment(ref _nextNonce) } }, CancellationToken.None);

    private async Task CloseAsync(Session session)
    {
        if (_sessions.TryRemove(session, out _))
        {
            UpdateSending(session.Device);
        }

        await session.DisposeAsync();
    }

    // Reports when a phone's messages start to go to another session, or to none.
    private void UpdateSending(PairedAppDevice device)
    {
        bool connected;

        lock (_sendingLock)
        {
            var best = BestFirst(device.DeviceId).FirstOrDefault();

            if (ReferenceEquals(best, _sending.GetValueOrDefault(device.DeviceId)))
            {
                return;
            }

            if (best is null)
            {
                _sending.Remove(device.DeviceId);
            }
            else
            {
                _sending[device.DeviceId] = best;
            }

            connected = best is not null;
        }

        SessionChanged?.Invoke(this, (device, connected));
    }

    /// <summary>
    /// Closes a phone's session (after it was forgotten).
    /// </summary>
    /// <param name="deviceId">Phone id.</param>
    /// <returns>A task that completes when closed.</returns>
    public async Task DisconnectAsync(string deviceId)
    {
        var sessions = SessionsOf(deviceId).ToList();

        // All out before any is reported, so the phone does not seem to move from one session to the next.
        foreach (var session in sessions)
        {
            _sessions.TryRemove(session, out _);
        }

        foreach (var session in sessions)
        {
            await session.SayGoodbyeAsync();
            await CloseAsync(session);
        }

        if (sessions.Count > 0)
        {
            UpdateSending(sessions[0].Device);
        }
    }

    /// <summary>
    /// Gets a value indicating whether no phone is let in: the user ended the connection on purpose.
    /// </summary>
    public bool Closed { get; private set; }

    /// <summary>
    /// Ends every phone's session and lets no new one in, or lets phones in again.
    /// </summary>
    /// <param name="closed">Whether to keep phones out.</param>
    /// <returns>A task that completes when the sessions are closed.</returns>
    public async Task CloseAsync(bool closed)
    {
        Closed = closed;

        if (closed)
        {
            foreach (var id in _sessions.Keys.Select(s => s.Device.DeviceId).Distinct().ToList())
            {
                await DisconnectAsync(id);
            }
        }
    }

    /// <summary>
    /// Gets a value indicating whether a phone's session is open.
    /// </summary>
    /// <param name="deviceId">Phone id.</param>
    /// <returns>True when connected over Wi-Fi.</returns>
    public bool IsConnected(string deviceId) => SessionsOf(deviceId).Any();

    /// <summary>
    /// Gets how long a phone's media stream without a connection is waited for: a phone whose session goes on over a new
    /// connection opens its streams again.
    /// </summary>
    /// <param name="deviceId">Phone id.</param>
    /// <returns>The time; zero for a phone that does not.</returns>
    public TimeSpan StreamsGoOn(string deviceId) => SessionsOf(deviceId).Any(s => s.Memory is not null) ? SessionMemory.Grace : TimeSpan.Zero;

    /// <summary>
    /// Gets a value indicating whether a phone has a session that is not waiting unusually long for an answer. While
    /// none has, the phone may be gone already, and another channel is the better choice.
    /// </summary>
    /// <param name="deviceId">Phone id.</param>
    /// <returns>True when a message over Wi‑Fi can be expected to arrive.</returns>
    public bool IsAnswering(string deviceId) => SessionsOf(deviceId).Any(s => !s.IsDoubtful);

    /// <summary>
    /// Gets how long a phone took to answer the last time it was asked over Wi‑Fi (<see cref="PingAll"/> asks).
    /// </summary>
    /// <param name="deviceId">Phone id.</param>
    /// <returns>The time, or null when it is not known.</returns>
    public TimeSpan? RoundTrip(string deviceId) => BestFirst(deviceId).FirstOrDefault()?.Liveness.RoundTrip;

    /// <summary>
    /// Gets the LAN IPv4 addresses phones can reach: adapters that are up and lead to the home or work network, no
    /// link-local addresses; the adapter with a default gateway first, Wi‑Fi before Ethernet.
    /// </summary>
    /// <returns>Addresses.</returns>
    public static IReadOnlyList<IPAddress> LanAddresses() => [.. Adapters(AdapterKind.Lan)
        .OrderByDescending(HasIpv4Gateway)
        .ThenByDescending(n => n.NetworkInterfaceType == NetworkInterfaceType.Wireless80211)
        .SelectMany(Ipv4)
        .Select(a => a.Address)
        .Distinct()];

    /// <summary>
    /// Gets the PC's IPv4 addresses in the user's own VPN (Tailscale, WireGuard...), where phones reach it from anywhere.
    /// </summary>
    /// <returns>The adapter's name, its address and that network, which is null when Windows does not tell its size.</returns>
    public static IReadOnlyList<(string Name, IPAddress Address, string? Network)> VpnAddresses() => [.. Adapters(AdapterKind.Vpn)
        .SelectMany(n => Ipv4(n).Select(a => (n.Name, a.Address, NetworkAdapters.NetworkOf(a.Address, a.PrefixLength))))
        .DistinctBy(v => v.Address)];

    /// <summary>
    /// Gets or sets a value indicating whether phones may come in through the user's VPN, and are told its address.
    /// </summary>
    public bool VpnAllowed { get; set; } = true;

    /// <summary>
    /// Gets or sets how an address of the PC is known to be one in a VPN; tests have none.
    /// </summary>
    public Func<IPAddress, bool> IsVpnAddress { get; set; } = address => VpnAddresses().Any(v => v.Address.Equals(address));

    /// <summary>
    /// Gets where phones reach this PC, best first.
    /// </summary>
    /// <returns>Entries like "192.168.1.14:53113".</returns>
    public IReadOnlyList<string> Endpoints() => [.. LanAddresses().Concat(VpnAllowed ? VpnAddresses().Select(v => v.Address) : []).Select(a => $"{a}:{Port}")];

    /// <summary>
    /// Gets a value indicating whether a phone's messages go through a VPN.
    /// </summary>
    /// <param name="deviceId">Phone id.</param>
    /// <returns>True when its best session came in there.</returns>
    public bool IsOverVpn(string deviceId) => BestFirst(deviceId).FirstOrDefault()?.OverVpn == true;

    /// <summary>
    /// Closes the sessions that came in through a VPN.
    /// </summary>
    /// <returns>A task that completes when they are closed.</returns>
    public async Task DisconnectVpnAsync()
    {
        foreach (var session in _sessions.Keys.Where(s => s.OverVpn))
        {
            await session.SayGoodbyeAsync();
            await CloseAsync(session);
        }
    }

    private static IEnumerable<NetworkInterface> Adapters(AdapterKind kind) => NetworkInterface.GetAllNetworkInterfaces()
        .Where(n => n.OperationalStatus == OperationalStatus.Up && NetworkAdapters.KindOf(n.Name, n.Description, n.NetworkInterfaceType) == kind);

    private static IEnumerable<UnicastIPAddressInformation> Ipv4(NetworkInterface adapter) => adapter.GetIPProperties().UnicastAddresses
        .Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a.Address) && !IsLinkLocal(a.Address));

    private IEnumerable<Session> SessionsOf(string deviceId) => _sessions.Keys.Where(s => s.Device.DeviceId == deviceId);

    private IReadOnlyList<Session> BestFirst(string deviceId) => [.. SessionLiveness.BestFirst(SessionsOf(deviceId), s => s.Liveness).OrderBy(s => s.IsAway)];

    private Stream Watched(SslStream ssl, PairedAppDevice device) => new WatchedStream(ssl, _time, () =>
    {
        foreach (var session in SessionsOf(device.DeviceId))
        {
            session.Liveness.DataMoved();
        }
    });

    private static bool IsLinkLocal(IPAddress address) => address.GetAddressBytes() is [169, 254, ..];

    private static bool HasIpv4Gateway(NetworkInterface adapter) => adapter.GetIPProperties().GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any));

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        if (_stop is not null)
        {
            await _stop.CancelAsync();
        }

        _listener?.Stop();
        _listener = null;

        lock (_checkLock)
        {
            _checkTimer?.Dispose();
            _checkTimer = null;
        }

        foreach (var session in _sessions.Keys)
        {
            await session.SayGoodbyeAsync();
            await session.DisposeAsync();
        }

        _sessions.Clear();
    }

    // A second guard under the pings: Windows itself gives up a connection whose other end is gone, also one that
    // carries a file or has not said Hello yet.
    private void KeepAlive(TcpClient client)
    {
        try
        {
            client.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, true);
            client.Client.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveTime, 30);
            client.Client.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveInterval, 5);
            client.Client.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveRetryCount, 4);
        }
        catch (Exception exception) when (exception is SocketException or ObjectDisposedException)
        {
            _logger.LogDebug(exception, "TCP keep-alive could not be set");
        }
    }

    private async Task AcceptLoopAsync(TcpListener listener, CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                var client = await listener.AcceptTcpClientAsync(cancellationToken);

                // Over the limit a new connection is closed at once; the slot comes back when its session ends.
                if (!_connectionSlots.Wait(0))
                {
                    _logger.LogDebug("Control connection refused: {Count} already open", _maxConnections);
                    client.Dispose();
                    continue;
                }

                _ = Task.Run(() => ServeAsync(client, cancellationToken), CancellationToken.None);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (SocketException exception)
            {
                _logger.LogWarning(exception, "Accepting a connection failed");
            }
        }
    }

    private async Task ServeAsync(TcpClient client, CancellationToken cancellationToken)
    {
        var remote = client.Client.RemoteEndPoint?.ToString() ?? "?";
        var address = (client.Client.RemoteEndPoint as IPEndPoint)?.Address;
        KeepAlive(client);
        var ssl = new SslStream(client.GetStream(), leaveInnerStreamOpen: false, (sender, certificate, chain, errors) => certificate is not null);
        Session? session = null;

        try
        {
            var overVpn = client.Client.LocalEndPoint is IPEndPoint { Address: var own } && IsVpnAddress(own.IsIPv4MappedToIPv6 ? own.MapToIPv4() : own);

            if (Closed)
            {
                return;
            }

            if (overVpn && !VpnAllowed)
            {
                _logger.LogInformation("A connection through the VPN was refused: it is turned off in the settings");
                return;
            }

            // A connection that does not finish the handshake in time is dropped (FNP-WIN-07).
            using (var handshake = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                handshake.CancelAfter(_handshakeTimeout);

                await ssl.AuthenticateAsServerAsync(
                    new SslServerAuthenticationOptions
                    {
                        ServerCertificate = _certificate.Certificate,
                        ClientCertificateRequired = true,
                        EnabledSslProtocols = SslProtocols.Tls13,
                        CertificateRevocationCheckMode = System.Security.Cryptography.X509Certificates.X509RevocationMode.NoCheck,
                    },
                    handshake.Token);
            }

            // The phone is who its TLS certificate says, never what a message claims (S5).
            var fingerprint = Convert.ToHexStringLower(SHA256.HashData(ssl.RemoteCertificate!.GetRawCertData()));

            using var firstTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            firstTimeout.CancelAfter(_firstMessageTimeout);
            var firstFrame = await EnvelopeFraming.ReadFrameAsync(ssl, firstTimeout.Token);

            if (firstFrame is null)
            {
                return;
            }

            // A bare TransferStreamHeader parses as an Envelope without a body (its field 1 is a string, Envelope's a
            // number); Hello and PairingRequest always have one.
            var first = ParseEnvelope(firstFrame);

            if (first?.BodyCase is null or Envelope.BodyOneofCase.None)
            {
                await ServeDataAsync(ssl, firstFrame, fingerprint, remote, cancellationToken);
                return;
            }

            // Another PC of the user: nothing of the phones' is open to it, and the other way round.
            if (_peers is { } peers && (first.BodyCase == Envelope.BodyOneofCase.PcPairStart || peers.Knows(fingerprint)))
            {
                await peers.HandleAsync(ssl, first, fingerprint, address, cancellationToken);
                return;
            }

            PairedAppDevice? device;

            switch (first.BodyCase)
            {
                case Envelope.BodyOneofCase.PairingRequest:
                    device = await PairAsync(ssl, first, fingerprint, cancellationToken);

                    if (device is null)
                    {
                        return;
                    }

                    // The same connection continues as a session: the phone sends Hello next.
                    first = await ReadHelloAsync(ssl, cancellationToken);

                    if (first?.BodyCase != Envelope.BodyOneofCase.Hello)
                    {
                        return;
                    }

                    break;
                case Envelope.BodyOneofCase.MediaStreamOpen:
                    // A camera or screen stream: its own connection, so video never holds up the control messages.
                    if (_devices.All.FirstOrDefault(d => d.CertificateSha256 == fingerprint) is { } streaming && _mediaStreams is not null)
                    {
                        if (MediaStreamAllowed?.Invoke(streaming) != true)
                        {
                            _logger.LogWarning("Media stream from {Name} refused: not the phone in use", streaming.Name);
                            return;
                        }

                        await _mediaStreams.HandleAsync(streaming, first.MediaStreamOpen, Watched(ssl, streaming), address, cancellationToken);
                    }

                    return;
                case Envelope.BodyOneofCase.Hello:
                    device = _devices.All.FirstOrDefault(d => d.CertificateSha256 == fingerprint);

                    if (device is null)
                    {
                        _logger.LogInformation("Hello from an unpaired certificate at {Remote}", remote);
                        await EnvelopeFraming.WriteAsync(ssl, new Envelope { Version = 1, Id = 1, ReplyTo = first.Id, Error = new Error { Code = ErrorCode.NotPaired, Message = "Certificate is not paired with this PC" } }, cancellationToken);
                        return;
                    }

                    break;
                default:
                    return;
            }

            // Turned off while this phone was saying hello.
            if (Closed)
            {
                return;
            }

            session = await GoOnAsync(device, ssl, first, overVpn, cancellationToken);
            var goesOn = session is not null;

            if (session is null)
            {
                session = new Session(device, ssl, new SessionLiveness(_time, first.Hello.SessionRole), overVpn, MemoryFor(first.Hello), _time);
                _sessions[session] = 0;

                if (Closed)
                {
                    return;
                }

                await session.SendAsync(new Envelope { ReplyTo = first.Id, Hello = PcHello.Create(_identity) }, cancellationToken);
                _logger.LogInformation("Fenpo app on {Phone} connected over {Path} ({Platform} {Os}, {Count} sessions)", device.Name, overVpn ? "VPN" : "Wi-Fi", first.Hello.Platform, first.Hello.OsVersion, SessionsOf(device.DeviceId).Count());
                HelloReceived?.Invoke(this, (device, first.Hello));
            }

            UpdateSending(device);

            if (goesOn)
            {
                // Nothing starts over. The way it came may be another one, and the phone may offer something else by now.
                MessageReceived?.Invoke(this, (device, first, session));
                SessionChanged?.Invoke(this, (device, true));
                SessionResumed?.Invoke(this, device);
            }

            // A phone that comes back opens a new session while its old one looks open for a long time. The others are
            // not closed for being older: the iPhone's extensions open their own next to the app's.
            foreach (var other in SessionsOf(device.DeviceId).Where(s => s != session && !s.IsAway))
            {
                other.Liveness.Ask(quick: true);
                _ = PingAsync(other);
            }

            ScheduleCheck();

            while (await EnvelopeFraming.ReadAsync(ssl, cancellationToken) is { } envelope)
            {
                // Another connection took the session over: what still comes here comes again there.
                if (!session.Accept(ssl, envelope))
                {
                    continue;
                }

                if (envelope.BodyCase == Envelope.BodyOneofCase.SessionEnd)
                {
                    session.Leaves = true;
                    break;
                }

                session.Liveness.Heard(ownMessage: envelope.BodyCase is not (Envelope.BodyOneofCase.Ping or Envelope.BodyOneofCase.Pong));

                if (_sessions.Count > 1)
                {
                    UpdateSending(device);
                }

                if (envelope.BodyCase == Envelope.BodyOneofCase.Ping)
                {
                    await session.SendAsync(new Envelope { ReplyTo = envelope.Id, Pong = new Pong { Nonce = envelope.Ping.Nonce } }, cancellationToken);
                }
                else if (envelope.BodyCase != Envelope.BodyOneofCase.Pong)
                {
                    MessageReceived?.Invoke(this, (device, envelope, session));
                }
            }
        }
        catch (Exception exception) when (exception is AuthenticationException or IOException or InvalidDataException or OperationCanceledException or ObjectDisposedException)
        {
            _logger.LogDebug("Control connection from {Remote} ended: {Reason}", remote, exception.Message);
        }
        finally
        {
            if (session is not null)
            {
                if (session.LoseConnection(ssl) && !Closed && !cancellationToken.IsCancellationRequested)
                {
                    if (_sessions.ContainsKey(session))
                    {
                        _logger.LogInformation("The connection to {Phone} broke; its session waits {Seconds} s for another one", session.Device.Name, SessionMemory.Grace.TotalSeconds);
                        ScheduleCheck();
                    }
                }
                else if (session.Holds(ssl) && _sessions.TryRemove(session, out _))
                {
                    UpdateSending(session.Device);
                }
            }

            await ssl.DisposeAsync();
            client.Dispose();
            _connectionSlots.Release();
        }
    }

    private SessionMemory? MemoryFor(Hello hello) => hello.SessionId.Length > 0 && hello.SessionRole is SessionRole.App or SessionRole.Unspecified && hello.Capabilities.Contains(Capability.SessionResume)
        ? new SessionMemory(hello.SessionId, _time)
        : null;

    // A phone that comes back with a session the PC still has: the session takes the new connection and both sides send what
    // the other one lacks. Null when there is nothing to go on with.
    private async Task<Session?> GoOnAsync(PairedAppDevice device, SslStream ssl, Envelope first, bool overVpn, CancellationToken cancellationToken)
    {
        var hello = first.Hello;

        if (hello.SessionId.Length == 0 || SessionsOf(device.DeviceId).FirstOrDefault(s => s.Memory?.Id == hello.SessionId) is not { } session)
        {
            return null;
        }

        var answer = new Envelope { ReplyTo = first.Id, Hello = PcHello.Create(_identity) };

        try
        {
            if (!await session.GoOnAsync(ssl, overVpn, answer, hello.Received, cancellationToken))
            {
                _logger.LogInformation("{Phone} lacks a message that is gone: its session starts over", device.Name);
                await CloseAsync(session);
                return null;
            }
        }
        finally
        {
            ScheduleCheck();
        }

        _logger.LogInformation("The session of {Phone} goes on over {Path}", device.Name, overVpn ? "VPN" : "Wi-Fi");
        return session;
    }

    private static Envelope? ParseEnvelope(byte[] frame)
    {
        try
        {
            return Envelope.Parser.ParseFrom(frame);
        }
        catch (InvalidProtocolBufferException)
        {
            return null;
        }
    }

    private async Task ServeDataAsync(SslStream ssl, byte[] frame, string fingerprint, string remote, CancellationToken cancellationToken)
    {
        TransferStreamHeader header;

        try
        {
            header = TransferStreamHeader.Parser.ParseFrom(frame);
        }
        catch (InvalidProtocolBufferException)
        {
            _logger.LogInformation("First frame from {Remote} is neither an Envelope nor a TransferStreamHeader", remote);
            return;
        }

        var device = _devices.All.FirstOrDefault(d => d.CertificateSha256 == fingerprint);

        if (device is null || string.IsNullOrEmpty(header.TransferId) || _transfers is null)
        {
            _logger.LogInformation("Data connection from {Remote} refused: {Reason}", remote, device is null ? "certificate not paired" : _transfers is null ? "no transfers" : "no transfer id");
            return;
        }

        await _transfers.HandleAsync(device, header.TransferId, header.Offset, Watched(ssl, device), cancellationToken);
    }

    // The Hello after a pairing gets the same time as a connection's first message; without a limit a phone that
    // vanished right then would hold its connection for good.
    private static async Task<Envelope?> ReadHelloAsync(SslStream ssl, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(_firstMessageTimeout);
        return await EnvelopeFraming.ReadAsync(ssl, timeout.Token);
    }

    // The PC's user hears the reason first: a phone that is gone by now must not keep it from the screen.
    private async Task<PairedAppDevice?> RefuseAsync(SslStream ssl, Envelope request, PairingFailureReason reason, string? knownAs, CancellationToken cancellationToken)
    {
        var pairing = request.PairingRequest;
        _logger.LogInformation("Pairing from {Name} ({Platform}) failed: {Reason}", pairing.DeviceName, pairing.Platform, reason);
        PairingFailed?.Invoke(this, new FailedPairing(pairing.DeviceName, pairing.Platform, reason, knownAs, knownAs is null ? null : pairing.DeviceId));
        var result = new PairingResult { Accepted = false, Failure = PairingFailures.ToWire(reason, pairing.HighestFailure) };
        await EnvelopeFraming.WriteAsync(ssl, new Envelope { Version = 1, Id = 1, ReplyTo = request.Id, PairingResult = result }, cancellationToken);
        return null;
    }

    private async Task<PairedAppDevice?> PairAsync(SslStream ssl, Envelope request, string fingerprint, CancellationToken cancellationToken)
    {
        var pairing = request.PairingRequest;

        PairingFailureReason? wrongCode = _tokens.Consume(pairing.Token.Span) switch
        {
            PairingTokenCheck.Valid => null,
            PairingTokenCheck.Expired => PairingFailureReason.CodeExpired,
            PairingTokenCheck.Used => PairingFailureReason.CodeUsed,
            _ => PairingFailureReason.CodeForeign,
        };

        if (wrongCode is { } wrong)
        {
            return await RefuseAsync(ssl, request, wrong, null, cancellationToken);
        }

        // A device id that is already paired with another certificate is not taken over: the id comes from the phone,
        // so a second phone claiming it would replace the first one's key and certificate (FNP-WIN-02). The user has to
        // forget the old phone first.
        if (_devices.All.FirstOrDefault(d => d.DeviceId == pairing.DeviceId && d.CertificateSha256 != fingerprint) is { } known)
        {
            return await RefuseAsync(ssl, request, PairingFailureReason.OtherKey, known.Name, cancellationToken);
        }

        // The PC's user allows each new pairing; without someone listening for the request nothing is paired.
        if (PairingApprovalRequested is null)
        {
            return await RefuseAsync(ssl, request, PairingFailureReason.NoAnswer, null, cancellationToken);
        }

        var approval = new PairingApproval(pairing.DeviceName, pairing.Platform);
        PairingApprovalRequested.Invoke(this, approval);
        var answered = true;

        try
        {
            await approval.Decision.WaitAsync(ApprovalTimeout, _time, cancellationToken);
        }
        catch (TimeoutException)
        {
            // An answer given at this very moment still counts, so the PC and the phone never say different things.
            answered = !approval.Expire();
        }

        if (!await approval.Decision)
        {
            return await RefuseAsync(ssl, request, answered ? PairingFailureReason.Refused : PairingFailureReason.NoAnswer, null, cancellationToken);
        }

        var device = new PairedAppDevice(pairing.DeviceId, pairing.DeviceName, RandomNumberGenerator.GetBytes(BleSeal.KeyLength), fingerprint, pairing.Platform);
        _certificate.Keep();
        _devices.Save(device);

        // A new key: the phone starts its BLE counter over, and so does the PC.
        _counters.Reset(device.DeviceId);
        await EnvelopeFraming.WriteAsync(
            ssl,
            new Envelope
            {
                Version = 1,
                Id = 1,
                ReplyTo = request.Id,
                PairingResult = new PairingResult
                {
                    Accepted = true,
                    PcId = _identity.DeviceId,
                    PcName = _identity.DeviceName,
                    BleChannelKey = Google.Protobuf.ByteString.CopyFrom(device.BleKey),
                },
            },
            cancellationToken);
        _logger.LogInformation("Paired with {Name} ({Platform})", pairing.DeviceName, pairing.Platform);
        Paired?.Invoke(this, (device, pairing.Platform));
        return device;
    }

    private sealed class Session(PairedAppDevice device, SslStream stream, SessionLiveness liveness, bool overVpn, SessionMemory? memory, TimeProvider time) : IAsyncDisposable
    {
        private static readonly TimeSpan _goodbye = TimeSpan.FromMilliseconds(300);

        private readonly SemaphoreSlim _writeGate = new(1, 1);
        private readonly TimeProvider _time = time;
        private readonly Lock _lock = new();
        private SslStream _stream = stream;
        private long? _awaySince;
        private bool _closed;
        private ulong _nextId = 2;

        public PairedAppDevice Device { get; } = device;

        public SessionLiveness Liveness { get; } = liveness;

        public bool OverVpn { get; private set; } = overVpn;

        // Null for a phone whose session ends with its connection.
        public SessionMemory? Memory { get; } = memory;

        // The phone said goodbye: nobody waits for it.
        public bool Leaves { get; set; }

        // Its connection is gone and the phone may come back with another one.
        public bool IsAway
        {
            get
            {
                lock (_lock)
                {
                    return _awaySince is not null;
                }
            }
        }

        public bool IsDoubtful => IsAway || Liveness.IsDoubtful;

        public TimeSpan Remaining
        {
            get
            {
                lock (_lock)
                {
                    return _awaySince is { } since ? SessionMemory.Grace - _time.GetElapsedTime(since) : TimeSpan.Zero;
                }
            }
        }

        // Cancelling ends the wait, not the write: a write stopped half way would break the TLS stream for every later
        // message. One stuck on a phone that is gone ends when the session is closed.
        public async Task SendAsync(Envelope envelope, CancellationToken cancellationToken)
        {
            await _writeGate.WaitAsync(cancellationToken);
            await WriteAsync(envelope).WaitAsync(cancellationToken);
        }

        public bool Accept(SslStream from, Envelope envelope)
        {
            lock (_lock)
            {
                return ReferenceEquals(from, _stream) && (Memory?.Accept(envelope) ?? true);
            }
        }

        public bool Holds(SslStream stream)
        {
            lock (_lock)
            {
                return ReferenceEquals(stream, _stream);
            }
        }

        // True when the session waits for another connection now.
        public bool LoseConnection(SslStream lost)
        {
            lock (_lock)
            {
                if (!ReferenceEquals(lost, _stream) || Memory is null || Leaves || _closed)
                {
                    return false;
                }

                _awaySince ??= _time.GetTimestamp();
                return true;
            }
        }

        // The reading loop notices and reports it.
        public void DropConnection()
        {
            lock (_lock)
            {
                _awaySince ??= _time.GetTimestamp();
                _stream.Dispose();
            }
        }

        // False when the phone lacks a message that is not kept any more.
        public async Task<bool> GoOnAsync(SslStream stream, bool overVpn, Envelope hello, ulong received, CancellationToken cancellationToken)
        {
            if (Memory!.Missing(received) is null)
            {
                return false;
            }

            // From here nothing is taken from the old connection, and a write that hangs on it ends.
            lock (_lock)
            {
                if (_closed)
                {
                    return false;
                }

                var before = _stream;
                _stream = stream;
                OverVpn = overVpn;
                before.Dispose();
            }

            await _writeGate.WaitAsync(cancellationToken);

            try
            {
                var missing = Memory.Missing(received) ?? [];
                hello.Hello.Resumed = true;
                hello.Hello.Received = Memory.Received;
                hello.Version = 1;
                await WriteRawAsync(stream, Memory.Take(hello));

                foreach (var message in missing)
                {
                    await WriteRawAsync(stream, message);
                }

                lock (_lock)
                {
                    _awaySince = null;
                }

                Liveness.Heard(ownMessage: true);
                return true;
            }
            catch
            {
                // The new connection broke at once. The session waits for the next one.
                lock (_lock)
                {
                    _awaySince ??= _time.GetTimestamp();
                }

                throw;
            }
            finally
            {
                _writeGate.Release();
            }
        }

        public async Task SayGoodbyeAsync()
        {
            if (Memory is null || IsAway)
            {
                return;
            }

            try
            {
                await SendAsync(new Envelope { SessionEnd = new SessionEnd() }, CancellationToken.None).WaitAsync(_goodbye);
            }
            catch (Exception exception) when (exception is IOException or ObjectDisposedException or TimeoutException)
            {
                // It notices by itself.
            }
        }

        private async Task WriteAsync(Envelope envelope)
        {
            try
            {
                envelope.Version = 1;

                if (Memory is null)
                {
                    envelope.Id = _nextId++;
                    await EnvelopeFraming.WriteAsync(_stream, envelope);
                    return;
                }

                var bytes = Memory.Take(envelope);

                // Kept until the phone is back.
                if (!IsAway)
                {
                    await WriteRawAsync(_stream, bytes);
                }
            }
            finally
            {
                _writeGate.Release();
            }
        }

        private static Task WriteRawAsync(SslStream stream, byte[] message) => EnvelopeFraming.WriteFrameAsync(stream, message);

        public async ValueTask DisposeAsync()
        {
            SslStream stream;

            lock (_lock)
            {
                _closed = true;
                stream = _stream;
            }

            await stream.DisposeAsync();
        }
    }
}
