using Fenpo.Core.Channel;
using Fenpo.Protocol.V1;

namespace Fenpo.Core.Media;

/// <summary>
/// The watching side of pictures as datagrams: opens what comes, puts pictures together and reports. The caller has the
/// socket and calls from one thread at a time.
/// </summary>
/// <param name="key">Key this side made for the connection.</param>
/// <param name="show">Gets pictures in the form of the media connection.</param>
/// <param name="answer">Sends a datagram to where the newest one came from.</param>
/// <param name="time">Clock.</param>
public sealed class DatagramReceiver(byte[] key, Action<StreamPacket> show, Action<byte[]> answer, TimeProvider time) : IDisposable
{
    private static readonly TimeSpan _reportEvery = TimeSpan.FromMilliseconds(50);

    private readonly DatagramSeal _seal = new(key, BleSender.Phone);
    private readonly DatagramPictures _pictures = new();
    private readonly Action<StreamPacket> _show = show;
    private readonly Action<byte[]> _answer = answer;
    private readonly TimeProvider _time = time;
    private readonly long _start = time.GetTimestamp();
    private ulong _highest;
    private ulong _received;
    private uint _sentMs;
    private uint _arrivedMs;
    private bool _news;
    private TimeSpan _reported;

    /// <summary>
    /// Takes a datagram.
    /// </summary>
    /// <param name="datagram">What came.</param>
    /// <returns>True when it is the PC's and the newest so far: answers go to where it came from.</returns>
    public bool Take(ReadOnlySpan<byte> datagram)
    {
        if (_seal.Open(datagram, out var number) is not { } message)
        {
            return false;
        }

        var now = Now();
        var newest = number > _highest;
        _received++;
        _news = true;

        if (newest)
        {
            _highest = number;
            _sentMs = message.BodyCase == MediaDatagram.BodyOneofCase.Probe ? message.Probe.SentMs : message.Piece?.SentMs ?? 0;
            _arrivedMs = (uint)now.TotalMilliseconds;
        }

        switch (message.BodyCase)
        {
            case MediaDatagram.BodyOneofCase.Piece when message.Piece is { } piece:
                foreach (var packet in _pictures.Take(piece, now))
                {
                    _show(packet);
                }

                break;
            case MediaDatagram.BodyOneofCase.Probe when newest:
                _pictures.Heard(message.Probe.Picture, now);
                _reported = TimeSpan.MinValue;
                break;
        }

        return newest;
    }

    /// <summary>
    /// Reports when there is a reason to; to be called every few milliseconds and after every datagram.
    /// </summary>
    public void Tick()
    {
        if (_highest == 0)
        {
            return;
        }

        var now = Now();
        var missing = _pictures.Missing(now);
        var due = _reported == TimeSpan.MinValue || now - _reported >= _reportEvery;

        if (missing.Count == 0 && !(due && (_news || _pictures.KeyFrameWanted)))
        {
            return;
        }

        var report = new DatagramReport { SentMs = _sentMs, ArrivedMs = _arrivedMs, Highest = _highest, Received = _received, KeyFrameWanted = _pictures.KeyFrameWanted };
        report.Missing.AddRange(missing);
        _reported = now;
        _news = false;
        _answer(_seal.Seal(new MediaDatagram { Report = report }));
    }

    /// <inheritdoc/>
    public void Dispose() => _seal.Dispose();

    private TimeSpan Now() => _time.GetElapsedTime(_start);
}
