using Fenpo.Protocol.V1;
using Google.Protobuf;

namespace Fenpo.Core.Channel;

/// <summary>
/// What a session has to remember to go on over another connection without losing or repeating a message
/// (protocol/README.md, "A session that goes on"): its ids count on, sent messages stay here until the phone confirmed
/// them, and a message that came already is not taken again.
/// </summary>
/// <param name="id">Hello.session_id, made by the phone.</param>
/// <param name="time">Clock.</param>
public sealed class SessionMemory(string id, TimeProvider time)
{
    /// <summary>How long a session without a connection is waited for.</summary>
    public static readonly TimeSpan Grace = TimeSpan.FromSeconds(12);

    /// <summary>Most messages kept.</summary>
    public const int MaxMessages = 512;

    /// <summary>Most bytes kept.</summary>
    public const long MaxBytes = 8 * 1024 * 1024;

    // What is older says something that is no longer true.
    private static readonly TimeSpan _worthSending = TimeSpan.FromSeconds(15);

    private readonly TimeProvider _time = time;
    private readonly Lock _lock = new();
    private readonly LinkedList<Kept> _kept = [];
    private long _bytes;
    private ulong _lastSent = 1;
    private ulong _received;
    private ulong _forgotten;

    /// <summary>
    /// Gets the session's id.
    /// </summary>
    public string Id { get; } = id;

    /// <summary>
    /// Gets the highest id that came from the phone.
    /// </summary>
    public ulong Received
    {
        get
        {
            lock (_lock)
            {
                return _received;
            }
        }
    }

    /// <summary>
    /// Gives a message its id and keeps it, if it is worth repeating.
    /// </summary>
    /// <param name="envelope">Message about to be sent.</param>
    /// <returns>The message as bytes.</returns>
    public byte[] Take(Envelope envelope)
    {
        lock (_lock)
        {
            envelope.Id = ++_lastSent;

            if (envelope.BodyCase == Envelope.BodyOneofCase.Ping)
            {
                envelope.Ping.Received = _received;
            }
            else if (envelope.BodyCase == Envelope.BodyOneofCase.Pong)
            {
                envelope.Pong.Received = _received;
            }

            var bytes = envelope.ToByteArray();

            if (IsKept(envelope))
            {
                _kept.AddLast(new Kept(envelope.Id, bytes, _time.GetTimestamp()));
                _bytes += bytes.Length;

                while (_kept.Count > MaxMessages || (_bytes > MaxBytes && _kept.Count > 1))
                {
                    _forgotten = _kept.First!.Value.Id;
                    DropFirst();
                }
            }

            return bytes;
        }
    }

    /// <summary>
    /// Notes a message from the phone, and what it says about the ones it has.
    /// </summary>
    /// <param name="envelope">Message.</param>
    /// <returns>False when it came before.</returns>
    public bool Accept(Envelope envelope)
    {
        lock (_lock)
        {
            if (envelope.BodyCase == Envelope.BodyOneofCase.Hello)
            {
                return true;
            }

            if (envelope.Id <= _received)
            {
                return false;
            }

            _received = envelope.Id;
            Confirm(envelope.BodyCase switch
            {
                Envelope.BodyOneofCase.Ping => envelope.Ping.Received,
                Envelope.BodyOneofCase.Pong => envelope.Pong.Received,
                _ => 0,
            });
            return true;
        }
    }

    /// <summary>
    /// Gets what the phone lacks, in order.
    /// </summary>
    /// <param name="received">Highest id it received.</param>
    /// <returns>Messages as bytes, or null when one it lacks was forgotten and the session cannot go on.</returns>
    public IReadOnlyList<byte[]>? Missing(ulong received)
    {
        lock (_lock)
        {
            if (received < _forgotten || received > _lastSent)
            {
                return null;
            }

            Confirm(received);
            return [.. _kept.Where(k => _time.GetElapsedTime(k.Sent) < _worthSending).Select(k => k.Bytes)];
        }
    }

    // A click or a key must not happen seconds later. Letting go of one still has to arrive, or it stays held.
    private static bool IsKept(Envelope envelope) => envelope.BodyCase switch
    {
        Envelope.BodyOneofCase.Hello or Envelope.BodyOneofCase.Ping or Envelope.BodyOneofCase.Pong or Envelope.BodyOneofCase.SessionEnd => false,
        Envelope.BodyOneofCase.PadRumble or Envelope.BodyOneofCase.PcLoad or Envelope.BodyOneofCase.RequestKeyFrame => false,
        Envelope.BodyOneofCase.ScreenInput => false,
        Envelope.BodyOneofCase.PhoneInput => envelope.PhoneInput.Button is { Down: false },
        Envelope.BodyOneofCase.PeerInput => envelope.PeerInput.Button is { Down: false } || envelope.PeerInput.Key is { Down: false },
        _ => true,
    };

    private void Confirm(ulong received)
    {
        while (_kept.First is { } first && first.Value.Id <= received)
        {
            DropFirst();
        }
    }

    private void DropFirst()
    {
        _bytes -= _kept.First!.Value.Bytes.Length;
        _kept.RemoveFirst();
    }

    private sealed record Kept(ulong Id, byte[] Bytes, long Sent);
}
