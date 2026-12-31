using System.Collections.Concurrent;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Fenpo.Core.Channel;
using Fenpo.Core.Peers;
using Fenpo.Protocol.V1;
using Google.Protobuf;
using Microsoft.Extensions.Logging;

namespace Fenpo.Transport.Peers;

/// <summary>
/// The connections to the user's other PCs (protocol/README.md, Two PCs): pairs two PCs by six digits, keeps one
/// connection to each paired PC, whoever could open it, and opens further ones for a picture or sound. A PC is who its
/// TLS certificate says, never what a message claims.
/// </summary>
/// <param name="server">Listens for them.</param>
/// <param name="certificate">This PC's certificate.</param>
/// <param name="identity">What this PC says about itself.</param>
/// <param name="pcs">The paired PCs.</param>
/// <param name="logger">Logger.</param>
public sealed class PeerLink(ControlServer server, PcCertificate certificate, PcIdentity identity, PairedPcs pcs, ILogger<PeerLink> logger) : IPeerConnections, IAsyncDisposable
{
    private static readonly TimeSpan _connectWithin = TimeSpan.FromSeconds(4);
    private static readonly TimeSpan _answerWithin = TimeSpan.FromSeconds(8);
    private static readonly TimeSpan _pairWithin = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan _refusalReadWithin = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan _firstRetry = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan _lastRetry = TimeSpan.FromSeconds(60);

    private readonly ControlServer _server = server;
    private readonly PcCertificate _certificate = certificate;
    private readonly PcIdentity _identity = identity;
    private readonly PairedPcs _pcs = pcs;
    private readonly ILogger<PeerLink> _logger = logger;
    private readonly CancellationTokenSource _stop = new();
    private readonly SemaphoreSlim _look = new(0, 1);
    private readonly Lock _lock = new();
    private readonly Dictionary<string, PeerSession> _sessions = [];
    private readonly ConcurrentDictionary<string, Attempt> _attempts = new();
    private readonly ConcurrentDictionary<string, IReadOnlyList<string>> _seen = new();
    private int _pairing;
    private bool _off;

    /// <summary>
    /// Raised when a PC came or left, or lets this one do something else. On any thread.
    /// </summary>
    public event EventHandler? Changed;

    /// <summary>
    /// Raised for messages of a connected PC, in order. On any thread.
    /// </summary>
    public event EventHandler<(PairedPc Pc, Envelope Envelope)>? MessageReceived;

    /// <summary>
    /// Raised when another PC wants to be paired and the digits can be compared.
    /// </summary>
    public event EventHandler<PcPairing>? PairingAsked;

    /// <summary>
    /// Gets or sets who takes a connection a PC opened for a picture or sound.
    /// </summary>
    public Func<PairedPc, MediaStreamOpen, Stream, IPAddress?, CancellationToken, Task>? StreamOpened { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether another PC may ask to be paired: only while the user has the page for it open.
    /// </summary>
    public bool TakesPairing { get; set; }

    /// <summary>
    /// Starts to look for the paired PCs.
    /// </summary>
    public void Start()
    {
        _server.UsePeers(this);
        _pcs.Changed += OnPcsChanged;
        _ = Task.Run(LookAsync);
    }

    /// <summary>
    /// Ends every connection and opens none, or starts again.
    /// </summary>
    /// <param name="off">True to stay alone.</param>
    public void Turn(bool off)
    {
        _off = off;

        if (off)
        {
            foreach (var session in Sessions())
            {
                _ = session.DisposeAsync();
            }
        }
        else
        {
            LookNow();
        }
    }

    /// <summary>
    /// Tries again now, for example after the network changed.
    /// </summary>
    public void LookNow()
    {
        _attempts.Clear();
        Wake();
    }

    /// <summary>
    /// Tells where a PC was seen in the network.
    /// </summary>
    /// <param name="deviceId">Its id, as the network says it; the certificate decides.</param>
    /// <param name="addresses">Entries like "192.168.1.14:53113".</param>
    public void Seen(string deviceId, IReadOnlyList<string> addresses)
    {
        _seen[deviceId] = addresses;

        if (_pcs.Find(deviceId) is not null && !IsConnected(deviceId))
        {
            _attempts.TryRemove(deviceId, out _);
            Wake();
        }
    }

    /// <summary>
    /// Gets a value indicating whether a PC is connected.
    /// </summary>
    /// <param name="deviceId">Its id.</param>
    /// <returns>True while it is.</returns>
    public bool IsConnected(string deviceId) => SessionOf(deviceId) is not null;

    /// <summary>
    /// Gets what a PC lets this one do.
    /// </summary>
    /// <param name="deviceId">Its id.</param>
    /// <returns>Its permissions; none while it is not connected.</returns>
    public PeerPermissions GrantedBy(string deviceId) => SessionOf(deviceId)?.Granted ?? new PeerPermissions();

    /// <summary>
    /// Gets a value indicating whether a connected PC can do something.
    /// </summary>
    /// <param name="deviceId">Its id.</param>
    /// <param name="capability">What.</param>
    /// <returns>False also while it is not connected.</returns>
    public bool Supports(string deviceId, Capability capability) => SessionOf(deviceId)?.Offered.Contains(capability) == true;

    /// <summary>
    /// Sends a message to a PC.
    /// </summary>
    /// <param name="deviceId">Its id.</param>
    /// <param name="envelope">Message.</param>
    /// <returns>False when it is not connected.</returns>
    public Task<bool> SendAsync(string deviceId, Envelope envelope) => SessionOf(deviceId)?.SendAsync(envelope) ?? Task.FromResult(false);

    /// <summary>
    /// Sets how soon a PC that fell silent counts as gone.
    /// </summary>
    /// <param name="deviceId">Its id.</param>
    /// <param name="on">True while the user's mouse is there.</param>
    public void Hurry(string deviceId, bool on) => SessionOf(deviceId)?.Hurry(on);

    /// <summary>
    /// Forgets a PC and tells it so by leaving.
    /// </summary>
    /// <param name="deviceId">Its id.</param>
    /// <returns>A task.</returns>
    public async Task ForgetAsync(string deviceId)
    {
        _pcs.Remove(deviceId);

        if (SessionOf(deviceId) is { } session)
        {
            await session.DisposeAsync();
        }
    }

    /// <summary>
    /// Asks another PC to be paired.
    /// </summary>
    /// <param name="address">Where it is: a name or an address, with a port.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The pairing whose digits the users compare, or why there is none.</returns>
    public async Task<(PcPairing? Pairing, PcPairingEnd End)> PairAsync(string address, CancellationToken cancellationToken = default)
    {
        if (Interlocked.Exchange(ref _pairing, 1) != 0)
        {
            return (null, PcPairingEnd.NotReady);
        }

        SslStream? stream = null;
        TcpClient? client = null;
        var handedOn = false;

        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _stop.Token);
            limit.CancelAfter(_answerWithin);
            (client, stream) = await ConnectAsync(address, expected: null, limit.Token);
            var other = Sha256(stream.RemoteCertificate!);
            var nonce = RandomNumberGenerator.GetBytes(PcPairingCode.NonceLength);
            await WriteAsync(stream, new Envelope { PcPairStart = new PcPairStart { DeviceId = _identity.DeviceId, DeviceName = _identity.DeviceName, Commitment = ByteString.CopyFrom(PcPairingCode.Commit(nonce)) } }, limit.Token);

            if ((await EnvelopeFraming.ReadAsync(stream, limit.Token))?.PcPairNonce is not { Nonce.Length: PcPairingCode.NonceLength, DeviceId.Length: > 0 } answer || answer.DeviceId == _identity.DeviceId)
            {
                return (null, PcPairingEnd.NotReady);
            }

            await WriteAsync(stream, new Envelope { PcPairReveal = new PcPairReveal { Nonce = ByteString.CopyFrom(nonce) } }, limit.Token);
            var pairing = new PcPairing(NameOf(answer.DeviceName), PcPairingCode.Of(_certificate.Fingerprint, other, nonce, answer.Nonce.Span), asked: true);
            var pc = new PairedPc(answer.DeviceId, pairing.Name, Convert.ToHexStringLower(other)) { Addresses = [address] };
            handedOn = true;
            _ = CompareAsync(pairing, pc, stream, client);
            return (pairing, PcPairingEnd.Paired);
        }
        catch (Exception exception) when (IsBroken(exception))
        {
            _logger.LogInformation("Pairing with a PC did not begin: {Reason}", exception.Message);
            return (null, stream is null ? PcPairingEnd.Unreachable : PcPairingEnd.Lost);
        }
        finally
        {
            if (!handedOn)
            {
                await CloseAsync(stream, client);
                Interlocked.Exchange(ref _pairing, 0);
            }
        }
    }

    /// <summary>
    /// Opens a connection for a picture or sound of a PC.
    /// </summary>
    /// <param name="deviceId">Its id.</param>
    /// <param name="open">What is opened.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The connection, or null when it could not be opened.</returns>
    public async Task<Stream?> OpenStreamAsync(string deviceId, MediaStreamOpen open, CancellationToken cancellationToken)
    {
        if (_pcs.Find(deviceId) is not { } pc)
        {
            return null;
        }

        foreach (var address in AddressesOf(pc))
        {
            TcpClient? client = null;
            SslStream? stream = null;

            try
            {
                (client, stream) = await ConnectAsync(address, pc.CertificateSha256, cancellationToken);
                await WriteAsync(stream, new Envelope { MediaStreamOpen = open }, cancellationToken);
                return stream;
            }
            catch (Exception exception) when (IsBroken(exception) && !cancellationToken.IsCancellationRequested)
            {
                _logger.LogInformation("A stream of {Name} could not be opened at one address: {Reason}", pc.Name, exception.Message);
                await CloseAsync(stream, client);
            }
        }

        return null;
    }

    /// <inheritdoc/>
    public bool Knows(string fingerprint) => _pcs.All.Any(p => p.CertificateSha256 == fingerprint);

    /// <inheritdoc/>
    public async Task HandleAsync(SslStream stream, Envelope first, string fingerprint, IPAddress? address, CancellationToken cancellationToken)
    {
        if (first.BodyCase == Envelope.BodyOneofCase.PcPairStart)
        {
            await AnswerPairingAsync(stream, first.PcPairStart, fingerprint, cancellationToken);
            return;
        }

        if (_off || _pcs.All.FirstOrDefault(p => p.CertificateSha256 == fingerprint) is not { } pc)
        {
            return;
        }

        switch (first.BodyCase)
        {
            case Envelope.BodyOneofCase.MediaStreamOpen when StreamOpened is { } take:
                await take(pc, first.MediaStreamOpen, stream, address, cancellationToken);
                break;
            case Envelope.BodyOneofCase.Hello:
                var session = new PeerSession(pc, pc.DeviceId, first.Hello, stream, null);

                if (!Take(session))
                {
                    return;
                }

                if (await session.SendAsync(new Envelope { ReplyTo = first.Id, Hello = PcHello.CreateForPc(_identity) }))
                {
                    await ServeAsync(session, cancellationToken);
                }
                else
                {
                    Leave(session);
                }

                break;
        }
    }

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        _pcs.Changed -= OnPcsChanged;
        await _stop.CancelAsync();

        foreach (var session in Sessions())
        {
            await session.DisposeAsync();
        }
    }

    private static bool IsBroken(Exception exception) => exception is IOException or SocketException or AuthenticationException or InvalidDataException or OperationCanceledException or ObjectDisposedException or ArgumentException or InvalidProtocolBufferException;

    private static byte[] Sha256(X509Certificate certificate) => SHA256.HashData(certificate.GetRawCertData());

    // It comes from the other side and goes on the screen.
    private static string NameOf(string name)
    {
        var clean = new string([.. name.Where(c => !char.IsControl(c))]).Trim();
        return clean.Length == 0 ? "PC" : clean.Length > 40 ? clean[..40] : clean;
    }

    private static Task WriteAsync(Stream stream, Envelope envelope, CancellationToken cancellationToken)
    {
        envelope.Version = 1;
        envelope.Id = 1;
        return EnvelopeFraming.WriteAsync(stream, envelope, cancellationToken);
    }

    private static async Task CloseAsync(SslStream? stream, TcpClient? client)
    {
        if (stream is not null)
        {
            await stream.DisposeAsync();
        }

        client?.Dispose();
    }

    private async Task<(TcpClient Client, SslStream Stream)> ConnectAsync(string address, string? expected, CancellationToken cancellationToken)
    {
        if (!PeerAddress.TryRead(address, out var host, out var port))
        {
            throw new ArgumentException("Not an address", nameof(address));
        }

        var client = new TcpClient { NoDelay = true };
        SslStream? stream = null;

        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            limit.CancelAfter(_connectWithin);
            await client.ConnectAsync(host, port, limit.Token);
            stream = new SslStream(client.GetStream(), leaveInnerStreamOpen: false, (sender, certificate, chain, errors) => certificate is not null && (expected is null || Convert.ToHexStringLower(Sha256(certificate)) == expected));
            await stream.AuthenticateAsClientAsync(
                new SslClientAuthenticationOptions
                {
                    TargetHost = "fenpo",
                    ClientCertificates = [_certificate.Certificate],
                    LocalCertificateSelectionCallback = (sender, target, own, remote, issuers) => _certificate.Certificate,
                    EnabledSslProtocols = SslProtocols.Tls13,
                    CertificateRevocationCheckMode = X509RevocationMode.NoCheck,
                },
                limit.Token);
            return (client, stream);
        }
        catch
        {
            await CloseAsync(stream, client);
            throw;
        }
    }

    private async Task AnswerPairingAsync(SslStream stream, PcPairStart start, string fingerprint, CancellationToken cancellationToken)
    {
        if (_off || !TakesPairing || PairingAsked is null || start.DeviceId.Length == 0 || start.DeviceId == _identity.DeviceId || Interlocked.Exchange(ref _pairing, 1) != 0)
        {
            await WriteAsync(stream, new Envelope { Error = new Error { Code = ErrorCode.Busy, Message = "This PC takes no pairing now" } }, cancellationToken);
            return;
        }

        var handedOn = false;

        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            limit.CancelAfter(_answerWithin);
            var nonce = RandomNumberGenerator.GetBytes(PcPairingCode.NonceLength);
            await WriteAsync(stream, new Envelope { PcPairNonce = new PcPairNonce { DeviceId = _identity.DeviceId, DeviceName = _identity.DeviceName, Nonce = ByteString.CopyFrom(nonce) } }, limit.Token);

            if ((await EnvelopeFraming.ReadAsync(stream, limit.Token))?.PcPairReveal is not { } reveal || !PcPairingCode.Matches(reveal.Nonce.Span, start.Commitment.Span))
            {
                _logger.LogWarning("A PC that asked to be paired changed its random number");
                return;
            }

            var pairing = new PcPairing(NameOf(start.DeviceName), PcPairingCode.Of(Convert.FromHexString(fingerprint), _certificate.Fingerprint, reveal.Nonce.Span, nonce), asked: false);
            PairingAsked.Invoke(this, pairing);
            handedOn = true;
            await CompareAsync(pairing, new PairedPc(start.DeviceId, pairing.Name, fingerprint), stream, null);
        }
        finally
        {
            if (!handedOn)
            {
                Interlocked.Exchange(ref _pairing, 0);
            }
        }
    }

    // Both users look at their screens. Nothing is kept unless both said yes.
    private async Task CompareAsync(PcPairing pairing, PairedPc pc, SslStream stream, TcpClient? client)
    {
        var end = PcPairingEnd.Lost;

        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
            limit.CancelAfter(_pairWithin);
            var theirs = EnvelopeFraming.ReadAsync(stream, limit.Token);
            var first = await Task.WhenAny(theirs, pairing.Answer.WaitAsync(limit.Token));

            // The other one said no, or left, before this PC's user answered.
            if (first == theirs && (await theirs)?.PcPairAnswer is not { Accepted: true })
            {
                end = theirs.Result is null ? PcPairingEnd.Lost : PcPairingEnd.Refused;
                return;
            }

            var ours = await pairing.Answer.WaitAsync(limit.Token);
            await WriteAsync(stream, new Envelope { PcPairAnswer = new PcPairAnswer { Accepted = ours } }, limit.Token);
            end = !ours ? PcPairingEnd.Refused : await theirs is not { } answer ? PcPairingEnd.Lost : answer.PcPairAnswer is { Accepted: true } ? PcPairingEnd.Paired : PcPairingEnd.Refused;

            if (end == PcPairingEnd.Paired)
            {
                _certificate.Keep();
                _pcs.Save(pc);
                _logger.LogInformation("Paired with the PC {Name}", pc.Name);

                // Until the other side has read the answer.
                await Task.Delay(TimeSpan.FromMilliseconds(200), CancellationToken.None);
            }
            else if (!ours)
            {
                // Closing with their answer unread resets the connection, and this one's no is lost with it. They close once they have it.
                limit.CancelAfter(_refusalReadWithin);

                while (await theirs is not null)
                {
                    theirs = EnvelopeFraming.ReadAsync(stream, limit.Token);
                }
            }
        }
        catch (Exception exception) when (IsBroken(exception))
        {
            _logger.LogInformation("Pairing with the PC {Name} ended: {Reason}", pc.Name, exception.Message);
        }
        finally
        {
            await CloseAsync(stream, client);
            Interlocked.Exchange(ref _pairing, 0);
            pairing.Finish(end);
        }
    }

    private List<PeerSession> Sessions()
    {
        lock (_lock)
        {
            return [.. _sessions.Values];
        }
    }

    private PeerSession? SessionOf(string deviceId)
    {
        lock (_lock)
        {
            return _sessions.GetValueOrDefault(deviceId);
        }
    }

    // Both PCs may connect at the same moment. The connection of the one with the lower id stays, on both sides.
    private bool Take(PeerSession session)
    {
        PeerSession? before;

        lock (_lock)
        {
            before = _sessions.GetValueOrDefault(session.Pc.DeviceId);

            if (before is not null && before.OpenedBy != session.OpenedBy && string.CompareOrdinal(before.OpenedBy, session.OpenedBy) < 0)
            {
                // Unless it is dead and nobody noticed yet.
                before.Hurry(true);
                before.Hurry(false);
                return false;
            }

            _sessions[session.Pc.DeviceId] = session;
        }

        if (before is not null)
        {
            _ = before.DisposeAsync();
        }

        return true;
    }

    private void Leave(PeerSession session)
    {
        lock (_lock)
        {
            if (_sessions.GetValueOrDefault(session.Pc.DeviceId) != session)
            {
                return;
            }

            _sessions.Remove(session.Pc.DeviceId);
        }

        _logger.LogInformation("The PC {Name} left", session.Pc.Name);
        Changed?.Invoke(this, EventArgs.Empty);
        _attempts.TryRemove(session.Pc.DeviceId, out _);
        Wake();
    }

    private async Task ServeAsync(PeerSession session, CancellationToken cancellationToken)
    {
        _logger.LogInformation("Connected to the PC {Name}", session.Pc.Name);
        await session.SendAsync(new Envelope { PeerPermissions = PermissionsOf(session.Pc.DeviceId) });
        var state = new DeviceState();
        state.Addresses.AddRange(_server.Endpoints());
        await session.SendAsync(new Envelope { DeviceState = state });
        Changed?.Invoke(this, EventArgs.Empty);

        try
        {
            await session.RunAsync(envelope => OnMessage(session, envelope), cancellationToken);
        }
        finally
        {
            Leave(session);
        }
    }

    private void OnMessage(PeerSession session, Envelope envelope)
    {
        switch (envelope.BodyCase)
        {
            case Envelope.BodyOneofCase.PeerPermissions:
                session.Granted = envelope.PeerPermissions;
                Changed?.Invoke(this, EventArgs.Empty);
                break;
            case Envelope.BodyOneofCase.DeviceState when envelope.DeviceState.Addresses.Count > 0:
                IReadOnlyList<string> addresses = [.. envelope.DeviceState.Addresses.Where(a => PeerAddress.TryRead(a, out _, out _)).Take(8)];
                _pcs.Update(session.Pc.DeviceId, p => p.Addresses.SequenceEqual(addresses) ? p : p with { Addresses = addresses });
                break;
            case Envelope.BodyOneofCase.DeviceState or Envelope.BodyOneofCase.Hello or Envelope.BodyOneofCase.Error:
                break;
            default:
                // As it is now: the user may have changed what it may do.
                if (SessionOf(session.Pc.DeviceId) == session && _pcs.Find(session.Pc.DeviceId) is { } pc)
                {
                    try
                    {
                        MessageReceived?.Invoke(this, (pc, envelope));
                    }
                    catch (Exception exception)
                    {
                        _logger.LogError(exception, "Handling {Body} from the PC {Name} failed", envelope.BodyCase, pc.Name);
                    }
                }

                break;
        }
    }

    private PeerPermissions PermissionsOf(string deviceId) => _pcs.Find(deviceId) is { } pc
        ? new PeerPermissions { Input = pc.MayControl, Screen = pc.MayWatch, Clipboard = pc.SharesClipboard }
        : new PeerPermissions();

    // Every connected PC hears what it may do; the same thing twice does no harm.
    private void OnPcsChanged(object? sender, EventArgs e)
    {
        foreach (var session in Sessions())
        {
            _ = session.SendAsync(new Envelope { PeerPermissions = PermissionsOf(session.Pc.DeviceId) });
        }

        Changed?.Invoke(this, EventArgs.Empty);
        Wake();
    }

    private void Wake()
    {
        try
        {
            if (_look.CurrentCount == 0)
            {
                _look.Release();
            }
        }
        catch (SemaphoreFullException)
        {
            // Somebody else said it at the same moment.
        }
    }

    private IReadOnlyList<string> AddressesOf(PairedPc pc) => [.. (_seen.GetValueOrDefault(pc.DeviceId) ?? []).Concat(pc.Addresses).Distinct()];

    // Looks for the PCs that are not connected, less and less often. Without a paired PC it sleeps.
    private async Task LookAsync()
    {
        try
        {
            while (true)
            {
                var wait = Timeout.InfiniteTimeSpan;

                foreach (var pc in _off ? [] : _pcs.All.Where(p => !IsConnected(p.DeviceId)))
                {
                    var attempt = _attempts.GetOrAdd(pc.DeviceId, _ => new Attempt());

                    if (attempt.Running)
                    {
                        continue;
                    }

                    // The PC whose connection would stay goes first.
                    var due = attempt.Next ?? Environment.TickCount64 + (string.CompareOrdinal(_identity.DeviceId, pc.DeviceId) < 0 ? 0 : 1500);
                    attempt.Next = due;
                    var left = TimeSpan.FromMilliseconds(Math.Max(0, due - Environment.TickCount64));

                    if (left > TimeSpan.Zero)
                    {
                        wait = wait == Timeout.InfiniteTimeSpan || left < wait ? left : wait;
                        continue;
                    }

                    attempt.Running = true;
                    _ = Task.Run(() => TryAsync(pc, attempt));
                }

                await _look.WaitAsync(wait, _stop.Token);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async Task TryAsync(PairedPc pc, Attempt attempt)
    {
        var connected = false;

        try
        {
            foreach (var address in AddressesOf(pc))
            {
                if (connected || IsConnected(pc.DeviceId))
                {
                    break;
                }

                connected = await TryAddressAsync(pc, address);
            }
        }
        finally
        {
            attempt.Failures = connected ? 0 : attempt.Failures + 1;
            var retry = TimeSpan.FromSeconds(Math.Min(_lastRetry.TotalSeconds, _firstRetry.TotalSeconds * Math.Pow(2, Math.Min(attempt.Failures, 8) - 1)));
            attempt.Next = Environment.TickCount64 + (long)(connected ? _firstRetry : retry).TotalMilliseconds;
            attempt.Running = false;
            Wake();
        }
    }

    private async Task<bool> TryAddressAsync(PairedPc pc, string address)
    {
        TcpClient? client = null;
        SslStream? stream = null;

        try
        {
            (client, stream) = await ConnectAsync(address, pc.CertificateSha256, _stop.Token);
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
            limit.CancelAfter(_answerWithin);
            await WriteAsync(stream, new Envelope { Hello = PcHello.CreateForPc(_identity) }, limit.Token);

            if (await EnvelopeFraming.ReadAsync(stream, limit.Token) is not { BodyCase: Envelope.BodyOneofCase.Hello } answer)
            {
                await CloseAsync(stream, client);
                return false;
            }

            var session = new PeerSession(pc, _identity.DeviceId, answer.Hello, stream, client);

            if (!Take(session))
            {
                await session.DisposeAsync();
                return true;
            }

            _ = ServeAsync(session, _stop.Token);
            return true;
        }
        catch (Exception exception) when (IsBroken(exception))
        {
            _logger.LogDebug("The PC {Name} was not reached at one address: {Reason}", pc.Name, exception.Message);
            await CloseAsync(stream, client);
            return false;
        }
    }

    private sealed class Attempt
    {
        public long? Next { get; set; }

        public int Failures { get; set; }

        public bool Running { get; set; }
    }
}
