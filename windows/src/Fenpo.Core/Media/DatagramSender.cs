using Fenpo.Core.Channel;
using Fenpo.Protocol.V1;
using Google.Protobuf;

namespace Fenpo.Core.Media;

/// <summary>
/// The showing side of pictures as datagrams: finds out whether datagrams arrive, cuts pictures into pieces and sends lost
/// ones again. Safe for several threads.
/// </summary>
/// <param name="key">Key the watching side made for the connection.</param>
/// <param name="send">Sends a datagram.</param>
/// <param name="time">Clock.</param>
public sealed class DatagramSender(byte[] key, Action<byte[]> send, TimeProvider time) : IDisposable
{
    /// <summary>Most bytes of a picture in one datagram.</summary>
    public const int PieceLength = 1100;

    // About a second of pictures, and not more than a few key frames.
    private const int _mostKept = 60;
    private const int _mostKeptPieces = 8000;
    private const double _tooManyLost = 0.05;

    private static readonly TimeSpan _silence = TimeSpan.FromMilliseconds(1500);
    private static readonly TimeSpan _eager = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan _probeEagerly = TimeSpan.FromMilliseconds(100);
    private static readonly TimeSpan _probeSeldom = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan _probeOpen = TimeSpan.FromMilliseconds(400);
    private static readonly TimeSpan _afterPicture = TimeSpan.FromMilliseconds(30);
    private static readonly TimeSpan _countsLoss = TimeSpan.FromMilliseconds(300);
    // A key frame that was just sent is still on its way; what it lost is asked for piece by piece.
    private static readonly TimeSpan _keyFrameTravels = TimeSpan.FromMilliseconds(150);
    private static readonly TimeSpan _forgets = TimeSpan.FromSeconds(10);

    private readonly DatagramSeal _seal = new(key, BleSender.Pc);
    private readonly Action<byte[]> _send = send;
    private readonly TimeProvider _time = time;
    private readonly long _start = time.GetTimestamp();
    private readonly Lock _lock = new();
    private readonly Queue<(uint Picture, DatagramPiece[] Pieces)> _kept = new();
    private int _keptPieces;
    private uint _picture;
    private ulong _heardNumber;
    private TimeSpan _heard = TimeSpan.MinValue;
    private TimeSpan _probed = TimeSpan.MinValue;
    private TimeSpan _sent = TimeSpan.MinValue;
    private bool _probedSince = true;
    private bool _keyFrameWanted;
    private TimeSpan _keyFrameSent = TimeSpan.MinValue;
    private int? _quickest;
    private int? _quickestLately;
    private TimeSpan _latelySince;
    private (ulong Highest, ulong Received, TimeSpan At) _counted;

    /// <summary>
    /// Gets a value indicating whether pictures go this way now.
    /// </summary>
    public bool IsOpen
    {
        get
        {
            lock (_lock)
            {
                return _heard != TimeSpan.MinValue && Now() - _heard < _silence;
            }
        }
    }

    /// <summary>
    /// Gets how much longer the last datagram took than the quickest, or far more when many are lost; null when nothing new
    /// is known since the last look.
    /// </summary>
    public TimeSpan? Delay
    {
        get
        {
            lock (_lock)
            {
                (var delay, field) = (field, null);
                return delay;
            }
        }

        private set;
    }

    /// <summary>
    /// Says whether the other side needs a key frame, once.
    /// </summary>
    /// <returns>True when it does.</returns>
    public bool TakeKeyFrameWish()
    {
        lock (_lock)
        {
            (var wanted, _keyFrameWanted) = (_keyFrameWanted, false);
            return wanted && (_keyFrameSent == TimeSpan.MinValue || Now() - _keyFrameSent > _keyFrameTravels);
        }
    }

    /// <summary>
    /// Sends a picture.
    /// </summary>
    /// <param name="picture">Picture; with its parameter sets when it is a key frame.</param>
    /// <param name="ptsUs">Its time.</param>
    /// <param name="pause">Called now and then in a large one, so that it does not fill every buffer on the way.</param>
    public void SendPicture(EncodedPicture picture, ulong ptsUs, Action? pause = null)
    {
        byte[] data = picture.KeyFrame ? [.. picture.Config, .. picture.Picture] : picture.Picture;
        var pieces = new DatagramPiece[(data.Length + PieceLength - 1) / PieceLength];

        if (pieces.Length is 0 or > DatagramPictures.MostPieces)
        {
            return;
        }

        lock (_lock)
        {
            _picture++;

            for (var i = 0; i < pieces.Length; i++)
            {
                var from = i * PieceLength;
                pieces[i] = new DatagramPiece
                {
                    Picture = _picture,
                    Index = (uint)i,
                    Count = (uint)pieces.Length,
                    PtsUs = ptsUs,
                    KeyFrame = picture.KeyFrame,
                    ConfigLength = picture.KeyFrame ? (uint)picture.Config.Length : 0,
                    Data = UnsafeByteOperations.UnsafeWrap(data.AsMemory(from, Math.Min(PieceLength, data.Length - from))),
                };
            }

            _kept.Enqueue((_picture, pieces));
            _keptPieces += pieces.Length;

            while (_kept.Count > _mostKept || (_keptPieces > _mostKeptPieces && _kept.Count > 1))
            {
                _keptPieces -= _kept.Dequeue().Pieces.Length;
            }
        }

        for (var i = 0; i < pieces.Length; i++)
        {
            if (i > 0 && i % 32 == 0)
            {
                pause?.Invoke();
            }

            lock (_lock)
            {
                Send(pieces[i]);
            }
        }

        lock (_lock)
        {
            _sent = Now();
            _probedSince = false;
            _keyFrameSent = picture.KeyFrame ? _sent : _keyFrameSent;
        }
    }

    /// <summary>
    /// Takes a datagram.
    /// </summary>
    /// <param name="datagram">What came.</param>
    public void Take(ReadOnlySpan<byte> datagram)
    {
        lock (_lock)
        {
            // An older report says nothing new, a repeated one may be somebody else's.
            if (_seal.Open(datagram, out var number) is not { Report: { } report } || number <= _heardNumber)
            {
                return;
            }

            _heardNumber = number;
            _heard = Now();
            _keyFrameWanted |= report.KeyFrameWanted;
            Measure(report);

            foreach (var missing in report.Missing)
            {
                var kept = _kept.FirstOrDefault(k => k.Picture == missing.Picture).Pieces;

                if (kept is null)
                {
                    _keyFrameWanted = true;
                    continue;
                }

                foreach (var piece in missing.Index.Count == 0 ? kept : missing.Index.Where(i => i < kept.Length).Select(i => kept[i]))
                {
                    Send(piece);
                }
            }
        }
    }

    /// <summary>
    /// Sends a probe when it is time to; to be called every few milliseconds.
    /// </summary>
    public void Tick()
    {
        lock (_lock)
        {
            var now = Now();
            var open = _heard != TimeSpan.MinValue && now - _heard < _silence;
            var every = open ? _probeOpen : now < _eager ? _probeEagerly : _probeSeldom;

            // A lost last picture would go unnoticed while the screen rests.
            var ended = !_probedSince && now - _sent >= _afterPicture;

            if (!ended && _probed != TimeSpan.MinValue && now - _probed < every)
            {
                return;
            }

            _probed = now;
            _probedSince = true;
            _send(_seal.Seal(new MediaDatagram { Probe = new DatagramProbe { SentMs = (uint)now.TotalMilliseconds, Picture = _picture } }));
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        lock (_lock)
        {
            _seal.Dispose();
        }
    }

    private TimeSpan Now() => _time.GetElapsedTime(_start);

    private void Send(DatagramPiece piece)
    {
        piece.SentMs = (uint)Now().TotalMilliseconds;
        _send(_seal.Seal(new MediaDatagram { Piece = piece }));
    }

    // The clocks differ by an unknown amount, so only the difference to the quickest datagram means something. Clocks drift
    // too: the quickest of long ago is forgotten.
    private void Measure(DatagramReport report)
    {
        var now = Now();
        var took = unchecked((int)(report.ArrivedMs - report.SentMs));

        if (now - _latelySince > _forgets)
        {
            _quickest = _quickestLately;
            _quickestLately = null;
            _latelySince = now;
        }

        _quickestLately = Math.Min(_quickestLately ?? took, took);
        _quickest = Math.Min(_quickest ?? took, _quickestLately.Value);
        var delay = TimeSpan.FromMilliseconds(took - _quickest.Value);

        if (now - _counted.At >= _countsLoss && report.Highest > _counted.Highest)
        {
            var sent = report.Highest - _counted.Highest;
            var came = report.Received - Math.Min(report.Received, _counted.Received);

            if (sent >= 20 && came < sent * (1 - _tooManyLost))
            {
                delay = TimeSpan.FromSeconds(1);
            }

            _counted = (report.Highest, report.Received, now);
        }

        Delay = delay;
    }
}
