using System.Diagnostics;
using System.Net.Security;
using Fenpo.Core.Channel;
using Fenpo.Core.Peers;
using Fenpo.Protocol.V1;
using Ping = Fenpo.Protocol.V1.Ping;

namespace Fenpo.Transport.Peers;

/// <summary>
/// One connection to another PC. It notices within seconds when the other side is gone; while the mouse is over there,
/// much sooner: the user stands before a PC without a pointer then.
/// </summary>
internal sealed class PeerSession(PairedPc pc, string openedBy, Hello hello, SslStream stream, IDisposable? client) : IAsyncDisposable
{
    private static readonly (TimeSpan Every, TimeSpan Dead) _calm = (TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(13));
    private static readonly (TimeSpan Every, TimeSpan Dead) _quick = (TimeSpan.FromMilliseconds(500), TimeSpan.FromMilliseconds(2500));

    private readonly SslStream _stream = stream;
    private readonly IDisposable? _client = client;
    private readonly SemaphoreSlim _writeGate = new(1, 1);
    private readonly SemaphoreSlim _paceChanged = new(0, 1);
    private readonly CancellationTokenSource _stop = new();
    private long _heard = Stopwatch.GetTimestamp();
    private ulong _nextId = 2;
    private volatile bool _hurry;

    /// <summary>Gets the PC as it was paired.</summary>
    public PairedPc Pc { get; } = pc;

    /// <summary>Gets the id of the PC that opened it.</summary>
    public string OpenedBy { get; } = openedBy;

    /// <summary>Gets what the other PC can do.</summary>
    public IReadOnlyCollection<Capability> Offered { get; } = [.. hello.Capabilities];

    /// <summary>Gets or sets what the other PC lets this one do.</summary>
    public PeerPermissions Granted { get; set; } = new();

    /// <summary>
    /// Sets how soon a silent connection counts as gone.
    /// </summary>
    /// <param name="on">True while somebody waits for it.</param>
    public void Hurry(bool on)
    {
        if (_hurry == on)
        {
            return;
        }

        _hurry = on;
        Interlocked.Exchange(ref _heard, Stopwatch.GetTimestamp());

        if (_paceChanged.CurrentCount == 0)
        {
            try
            {
                _paceChanged.Release();
            }
            catch (SemaphoreFullException)
            {
                // Said twice at the same moment.
            }
        }
    }

    /// <summary>
    /// Sends a message.
    /// </summary>
    /// <param name="envelope">Message; version and id are filled in.</param>
    /// <returns>False when the connection is gone.</returns>
    public async Task<bool> SendAsync(Envelope envelope)
    {
        try
        {
            await _writeGate.WaitAsync(_stop.Token);
        }
        catch (Exception exception) when (exception is OperationCanceledException or ObjectDisposedException)
        {
            return false;
        }

        try
        {
            envelope.Version = 1;
            envelope.Id = _nextId++;

            // Never cancelled half way: the TLS stream would be of no use to the next message.
            await EnvelopeFraming.WriteAsync(_stream, envelope, CancellationToken.None);
            return true;
        }
        catch (Exception exception) when (exception is IOException or ObjectDisposedException or InvalidOperationException)
        {
            await DisposeAsync();
            return false;
        }
        finally
        {
            _writeGate.Release();
        }
    }

    /// <summary>
    /// Reads until the connection ends.
    /// </summary>
    /// <param name="take">Gets every message that is not about the connection itself.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that ends with the connection.</returns>
    public async Task RunAsync(Action<Envelope> take, CancellationToken cancellationToken)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _stop.Token);
        var watch = WatchAsync(stop.Token);

        try
        {
            while (await EnvelopeFraming.ReadAsync(_stream, stop.Token) is { } envelope)
            {
                Interlocked.Exchange(ref _heard, Stopwatch.GetTimestamp());

                if (envelope.BodyCase == Envelope.BodyOneofCase.Ping)
                {
                    await SendAsync(new Envelope { ReplyTo = envelope.Id, Pong = new Pong { Nonce = envelope.Ping.Nonce } });
                }
                else if (envelope.BodyCase is not (Envelope.BodyOneofCase.Pong or Envelope.BodyOneofCase.None))
                {
                    take(envelope);
                }
            }
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or OperationCanceledException or ObjectDisposedException)
        {
        }
        finally
        {
            await DisposeAsync();
            await watch;
        }
    }

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        if (_stop.IsCancellationRequested)
        {
            return;
        }

        await _stop.CancelAsync();
        await _stream.DisposeAsync();
        _client?.Dispose();
    }

    private async Task WatchAsync(CancellationToken cancellationToken)
    {
        try
        {
            while (true)
            {
                var (every, dead) = _hurry ? _quick : _calm;

                if (Stopwatch.GetElapsedTime(Interlocked.Read(ref _heard)) > dead)
                {
                    await DisposeAsync();
                    return;
                }

                _ = SendAsync(new Envelope { Ping = new Ping { Nonce = 1 } });
                await _paceChanged.WaitAsync(every, cancellationToken);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }
}
