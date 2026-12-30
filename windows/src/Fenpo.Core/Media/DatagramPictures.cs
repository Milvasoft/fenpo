using Fenpo.Protocol.V1;
using Google.Protobuf;

namespace Fenpo.Core.Media;

/// <summary>
/// Puts pictures that come as datagrams together again, in their order, and says what is missing. Not safe for several
/// threads at once.
/// </summary>
public sealed class DatagramPictures
{
    /// <summary>Most pieces of a picture.</summary>
    public const int MostPieces = 4096;

    private const int _mostWaiting = 64;
    private const int _mostMissing = 200;

    // Datagrams overtake each other a little; that is not a loss yet.
    private static readonly TimeSpan _overtakes = TimeSpan.FromMilliseconds(4);
    private static readonly TimeSpan _askAgain = TimeSpan.FromMilliseconds(20);
    private static readonly TimeSpan _asksAtLeastEvery = TimeSpan.FromMilliseconds(50);
    private static readonly TimeSpan _givesUp = TimeSpan.FromMilliseconds(250);

    private readonly SortedDictionary<uint, Partial> _waiting = [];
    private uint _next;
    private uint _newest;

    /// <summary>
    /// Gets a value indicating whether nothing can be shown before a key frame comes.
    /// </summary>
    public bool KeyFrameWanted { get; private set; }

    /// <summary>
    /// Takes a piece.
    /// </summary>
    /// <param name="piece">Piece.</param>
    /// <param name="now">Time, from any start.</param>
    /// <returns>What can be shown now, in the form of the media connection.</returns>
    public IReadOnlyList<StreamPacket> Take(DatagramPiece piece, TimeSpan now)
    {
        if (piece.Picture < Math.Max(_next, 1) || piece.Count is 0 or > MostPieces || piece.Index >= piece.Count || piece.Data.Length == 0)
        {
            return [];
        }

        // The first picture is a key frame. When another one comes first, that is on its way.
        if (_next == 0)
        {
            _next = 1;
        }

        Expect(piece.Picture, now);

        if (!_waiting.TryGetValue(piece.Picture, out var partial) || !partial.Add(piece))
        {
            return [];
        }

        return Ready();
    }

    /// <summary>
    /// The PC said which picture was its last.
    /// </summary>
    /// <param name="picture">Its number, 0 for none.</param>
    /// <param name="now">Time.</param>
    public void Heard(uint picture, TimeSpan now)
    {
        if (picture > 0)
        {
            _next = Math.Max(_next, 1);
            Expect(picture, now);
        }
    }

    /// <summary>
    /// Says what has to be sent again. What was asked for is asked for again only after a while.
    /// </summary>
    /// <param name="now">Time.</param>
    /// <returns>The missing pieces; empty when nothing is, or a key frame is wanted instead.</returns>
    public IReadOnlyList<DatagramMissing> Missing(TimeSpan now)
    {
        if (!KeyFrameWanted && _waiting.TryGetValue(_next, out var first) && _newest > _next && now - first.Since > _givesUp)
        {
            KeyFrameWanted = true;
        }
        else if (!KeyFrameWanted && _waiting.TryGetValue(_next, out first) && now - first.Since > _givesUp * 2)
        {
            KeyFrameWanted = true;
        }

        var missing = new List<DatagramMissing>();
        var pieces = 0;

        foreach (var (number, partial) in _waiting)
        {
            // While a key frame is wanted only such a one is worth completing.
            if (pieces >= _mostMissing || (KeyFrameWanted && !partial.KeyFrame) || !partial.Asks(now, number == _newest))
            {
                continue;
            }

            var gaps = new DatagramMissing { Picture = number };
            gaps.Index.AddRange(partial.Gaps().Take(_mostMissing - pieces));
            pieces += Math.Max(1, gaps.Index.Count);
            missing.Add(gaps);
        }

        return missing;
    }

    private void Expect(uint picture, TimeSpan now)
    {
        if (picture <= _newest)
        {
            return;
        }

        // So far behind that asking for all of it makes no sense.
        if (picture - _next >= _mostWaiting)
        {
            _waiting.Clear();
            _next = picture;
            KeyFrameWanted = true;
        }

        for (ulong number = Math.Max(_newest + 1, _next); number <= picture; number++)
        {
            _waiting[(uint)number] = new Partial(now);
        }

        _newest = picture;
    }

    private List<StreamPacket> Ready()
    {
        // A whole key frame makes everything before it needless.
        var key = _waiting.LastOrDefault(p => p.Value is { Whole: true, KeyFrame: true } && (KeyFrameWanted || p.Key > _next)).Key;

        if (key > 0)
        {
            foreach (var old in _waiting.Keys.Where(number => number < key).ToList())
            {
                _waiting.Remove(old);
            }

            _next = key;
            KeyFrameWanted = false;
        }

        var ready = new List<StreamPacket>();

        while (!KeyFrameWanted && _waiting.TryGetValue(_next, out var partial) && partial.Whole)
        {
            _waiting.Remove(_next++);
            partial.AddTo(ready);
        }

        return ready;
    }

    private sealed class Partial(TimeSpan since)
    {
        private DatagramPiece?[]? _pieces;
        private int _have;
        private TimeSpan _asked;
        private TimeSpan _wait = _askAgain;
        private bool _hasAsked;

        public TimeSpan Since { get; } = since;

        public bool Whole => _pieces is not null && _have == _pieces.Length;

        public bool KeyFrame { get; private set; }

        public bool Add(DatagramPiece piece)
        {
            _pieces ??= new DatagramPiece?[piece.Count];

            if (piece.Count != _pieces.Length || _pieces[piece.Index] is not null)
            {
                return false;
            }

            _pieces[piece.Index] = piece;
            KeyFrame |= piece.KeyFrame;
            _have++;
            return true;
        }

        public IEnumerable<uint> Gaps() => _pieces is null ? [] : Enumerable.Range(0, _pieces.Length).Where(i => _pieces[i] is null).Select(i => (uint)i);

        // The newest picture may still be on its way: a large one takes a moment.
        public bool Asks(TimeSpan now, bool newest)
        {
            if (Whole || (_hasAsked ? now - _asked < _wait : now - Since < (newest ? _askAgain : _overtakes)))
            {
                return false;
            }

            _wait = _hasAsked ? TimeSpan.FromTicks(Math.Min((_wait * 1.3).Ticks, _asksAtLeastEvery.Ticks)) : _askAgain;
            _hasAsked = true;
            _asked = now;
            return true;
        }

        public void AddTo(List<StreamPacket> packets)
        {
            var first = _pieces![0]!;
            var data = new byte[_pieces.Sum(p => p!.Data.Length)];
            var at = 0;

            foreach (var piece in _pieces)
            {
                piece!.Data.CopyTo(data, at);
                at += piece.Data.Length;
            }

            var config = first.KeyFrame ? (int)Math.Min(first.ConfigLength, (uint)data.Length) : 0;

            if (config > 0)
            {
                packets.Add(new StreamPacket { Track = StreamTrack.Video, PtsUs = first.PtsUs, CodecConfig = true, Data = ByteString.CopyFrom(data, 0, config) });
            }

            packets.Add(new StreamPacket { Track = StreamTrack.Video, PtsUs = first.PtsUs, KeyFrame = first.KeyFrame, Data = ByteString.CopyFrom(data, config, data.Length - config) });
        }
    }
}
