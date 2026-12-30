using Fenpo.Core.Channel;
using Fenpo.Core.Media;
using Fenpo.Protocol.V1;

namespace Fenpo.Core.Tests.Media;

public class DatagramTests
{
    private readonly byte[] _key = [.. Enumerable.Range(1, 32).Select(i => (byte)i)];

    [Fact]
    public void OnlyTheOtherSideOpensIt()
    {
        using var pc = new DatagramSeal(_key, BleSender.Pc);
        using var phone = new DatagramSeal(_key, BleSender.Phone);
        var datagram = pc.Seal(new MediaDatagram { Probe = new DatagramProbe { SentMs = 7 } });

        Assert.Equal(7u, phone.Open(datagram, out var number)!.Probe.SentMs);
        Assert.Equal(1ul, number);
        Assert.Null(pc.Open(datagram, out _));

        datagram[^1] ^= 1;
        Assert.Null(phone.Open(datagram, out _));
        Assert.Null(phone.Open([1, 2, 3], out _));
    }

    // The same bytes are in the tests of both phones.
    [Fact]
    public void TheFormIsTheOneThePhonesKnow()
    {
        using var pc = new DatagramSeal(_key, BleSender.Pc);

        Assert.Equal("0000000000000001320E69C5BDD88E40341EE91BF57DF6449D69C906CE2F31", Convert.ToHexString(pc.Seal(new MediaDatagram { Probe = new DatagramProbe { SentMs = 1234, Picture = 5 } })));
    }

    [Fact]
    public void ALargestPieceFitsAVpn()
    {
        var sizes = new List<int>();
        using var sender = new DatagramSender(_key, d => sizes.Add(d.Length), new Clock());
        sender.SendPicture(new EncodedPicture(new byte[40], new byte[4_000_000], true), ulong.MaxValue);

        Assert.InRange(sizes.Max(), 1100, 1200);
    }

    [Fact]
    public void PicturesOnAGoodLinkComeWholeAndInOrder()
    {
        var link = new Link(_key, lost: 0);
        link.Run(pictures: 100);

        Assert.Equal(Enumerable.Range(1, 100).Select(i => (ulong)i), link.Shown);
        Assert.True(link.Sender.IsOpen);
        Assert.False(link.Sender.TakeKeyFrameWish());
    }

    [Theory]
    [InlineData(0.02)]
    [InlineData(0.10)]
    [InlineData(0.30)]
    public void LostPiecesAreSentAgain(double lost)
    {
        var link = new Link(_key, lost);
        link.Run(pictures: 300);

        // In order, none twice, and nearly all of them: key frames make up for what could not be saved.
        Assert.Equal(link.Shown.Order().Distinct(), link.Shown);
        Assert.InRange(link.Shown.Count, lost < 0.2 ? 297 : 150, 300);
        // On the worst one the end may still wait for a key frame, which comes only with the next picture here.
        Assert.InRange(link.Shown[^1], lost < 0.2 ? 300ul : 280ul, 300ul);
    }

    [Fact]
    public void ALongBreakEndsItAndAKeyFrameGoesOn()
    {
        var link = new Link(_key, lost: 0);
        link.Run(pictures: 30);
        link.Cut = true;
        link.Run(pictures: 120);
        Assert.False(link.Sender.IsOpen);

        link.Cut = false;
        link.Run(pictures: 200);
        Assert.True(link.Sender.IsOpen);
        Assert.Equal(350ul, link.Shown[^1]);
        Assert.Equal(link.Shown.Order().Distinct(), link.Shown);
    }

    [Fact]
    public void ALastPictureThatIsLostIsNoticedWhileTheScreenRests()
    {
        var link = new Link(_key, lost: 0);
        link.Run(pictures: 10);
        link.Cut = true;
        link.Picture();
        link.Cut = false;
        link.Pass(TimeSpan.FromMilliseconds(120));

        Assert.Equal(11ul, link.Shown[^1]);
    }

    [Fact]
    public void AnOldReportSaysNothing()
    {
        var clock = new Clock();
        using var phone = new DatagramSeal(_key, BleSender.Phone);
        using var sender = new DatagramSender(_key, _ => { }, clock);
        var report = phone.Seal(new MediaDatagram { Report = new DatagramReport { KeyFrameWanted = true } });
        sender.Take(report);
        Assert.True(sender.IsOpen);
        Assert.True(sender.TakeKeyFrameWish());

        clock.Advance(TimeSpan.FromSeconds(2));
        sender.Take(report);
        Assert.False(sender.IsOpen);
        Assert.False(sender.TakeKeyFrameWish());
    }

    [Fact]
    public void ANetworkThatFillsUpIsNoticed()
    {
        var link = new Link(_key, lost: 0);
        link.Run(pictures: 60);
        _ = link.Sender.Delay;
        link.Travel = TimeSpan.FromMilliseconds(150);
        link.Run(pictures: 30);

        Assert.InRange(link.Sender.Delay!.Value.TotalMilliseconds, 100, 200);
    }

    [Fact]
    public void NonsenseIsLeftOut()
    {
        var pictures = new DatagramPictures();

        Assert.Empty(pictures.Take(new DatagramPiece { Picture = 1, Index = 3, Count = 2, Data = Google.Protobuf.ByteString.CopyFrom(1) }, default));
        Assert.Empty(pictures.Take(new DatagramPiece { Picture = 1, Count = 1_000_000, Data = Google.Protobuf.ByteString.CopyFrom(1) }, default));
        Assert.Empty(pictures.Take(new DatagramPiece { Picture = 0, Count = 1, Data = Google.Protobuf.ByteString.CopyFrom(1) }, default));
        pictures.Heard(uint.MaxValue, default);
        Assert.True(pictures.KeyFrameWanted);
    }

    private sealed class Clock : TimeProvider
    {
        private long _now = 1;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => _now;

        public void Advance(TimeSpan time) => _now += time.Ticks;
    }

    // Both sides with a network between them that delays, loses and swaps.
    private sealed class Link
    {
        private readonly Clock _clock = new();
        private readonly Random _random = new(7);
        private readonly PriorityQueue<(bool ToPhone, byte[] Data), long> _air = new();
        private readonly double _lost;
        private readonly DatagramReceiver _receiver;
        private ulong _number;

        public Link(byte[] key, double lost)
        {
            _lost = lost;
            Sender = new DatagramSender(key, d => Throw(true, d), _clock);
            _receiver = new DatagramReceiver(key, Show, d => Throw(false, d), _clock);
            Pass(TimeSpan.FromMilliseconds(200));
        }

        public DatagramSender Sender { get; }

        public List<ulong> Shown { get; } = [];

        public bool Cut { get; set; }

        public TimeSpan Travel { get; set; } = TimeSpan.FromMilliseconds(3);

        public void Run(int pictures)
        {
            for (var i = 0; i < pictures; i++)
            {
                Picture();
                Pass(TimeSpan.FromMilliseconds(16));
            }

            Pass(TimeSpan.FromMilliseconds(400));
        }

        public void Picture()
        {
            var key = Sender.TakeKeyFrameWish() || _number == 0;
            _number++;
            Sender.SendPicture(new EncodedPicture(key ? new byte[30] : [], new byte[key ? 60_000 : _random.Next(100, 20_000)], key), _number);
        }

        public void Pass(TimeSpan time)
        {
            for (var i = 0; i < time.TotalMilliseconds; i++)
            {
                _clock.Advance(TimeSpan.FromMilliseconds(1));

                while (_air.TryPeek(out var next, out var at) && at <= _clock.GetTimestamp())
                {
                    _air.Dequeue();

                    if (next.ToPhone)
                    {
                        _receiver.Take(next.Data);
                    }
                    else
                    {
                        Sender.Take(next.Data);
                    }
                }

                _receiver.Tick();
                Sender.Tick();
            }
        }

        private void Show(StreamPacket packet)
        {
            if (!packet.CodecConfig)
            {
                Shown.Add(packet.PtsUs);
            }
        }

        private void Throw(bool toPhone, byte[] data)
        {
            if (!Cut && _random.NextDouble() >= _lost)
            {
                _air.Enqueue((toPhone, data), _clock.GetTimestamp() + (Travel + TimeSpan.FromMilliseconds(_random.Next(0, 3))).Ticks);
            }
        }
    }
}
