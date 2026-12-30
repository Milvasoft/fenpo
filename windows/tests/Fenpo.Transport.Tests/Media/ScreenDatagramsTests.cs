using System.Collections.Concurrent;
using System.Net;
using Fenpo.Core.Channel;
using Fenpo.Core.Media;
using Fenpo.Protocol.V1;
using Fenpo.Transport.Media;
using Microsoft.Extensions.Logging.Abstractions;

namespace Fenpo.Transport.Tests.Media;

public class ScreenDatagramsTests
{
    [Fact]
    public async Task PicturesGoOverRealSockets()
    {
        var shown = new ConcurrentQueue<StreamPacket>();
        using var watched = new WatchedDatagrams(shown.Enqueue);
        var connection = new MediaConnection(new MemoryStream(), TimeSpan.FromSeconds(5), TimeProvider.System, PlaceOf(watched));
        using var way = new ScreenDatagrams(connection, NullLogger.Instance);
        var sender = await OpenAsync(way);
        var picture = new byte[80_000];
        Random.Shared.NextBytes(picture);

        sender.SendPicture(new EncodedPicture([1, 2, 3], picture, true), 5);
        sender.SendPicture(new EncodedPicture([], picture[..500], false), 6);
        await UntilAsync(() => shown.Count == 3);

        var packets = shown.ToArray();
        Assert.True(packets[0].CodecConfig);
        Assert.Equal([1, 2, 3], packets[0].Data.ToByteArray());
        Assert.True(packets[1].KeyFrame);
        Assert.Equal(picture, packets[1].Data.ToByteArray());
        Assert.Equal(6ul, packets[2].PtsUs);
    }

    [Fact]
    public async Task AnotherConnectionBringsAnotherWayButNeverAnOldKey()
    {
        using var first = new WatchedDatagrams(_ => { });
        using var second = new WatchedDatagrams(_ => { });
        var connection = new MediaConnection(new MemoryStream(), TimeSpan.FromSeconds(5), TimeProvider.System, PlaceOf(first));
        using var way = new ScreenDatagrams(connection, NullLogger.Instance);
        var before = await OpenAsync(way);

        connection.Renew(new MemoryStream(), PlaceOf(second));
        Assert.NotSame(before, await OpenAsync(way));

        connection.Renew(new MemoryStream(), PlaceOf(first));
        await Task.Delay(300, TestContext.Current.CancellationToken);
        Assert.Null(way.Current());
    }

    [Fact]
    public async Task WithoutAnAnswerPicturesStayOnTheConnection()
    {
        // Nobody listens there.
        var place = new DatagramPlace(IPAddress.Loopback, 9, new byte[32]);
        using var way = new ScreenDatagrams(new MediaConnection(new MemoryStream(), TimeSpan.Zero, TimeProvider.System, place), NullLogger.Instance);
        Assert.Null(way.Current());
        await Task.Delay(300, TestContext.Current.CancellationToken);

        Assert.Null(way.Current());
    }

    [Fact]
    public void AnOfferHasToBeUsable()
    {
        var key = Google.Protobuf.ByteString.CopyFrom(new byte[32]);
        MediaStreamOpen Open(uint port, Google.Protobuf.ByteString secret, StreamKind kind = StreamKind.PcScreen) => new() { Kind = kind, Datagrams = new MediaDatagrams { Port = port, Key = secret } };

        Assert.NotNull(DatagramPlace.Of(IPAddress.Loopback, Open(50_000, key)));
        Assert.Null(DatagramPlace.Of(null, Open(50_000, key)));
        Assert.Null(DatagramPlace.Of(IPAddress.Loopback, Open(53, key)));
        Assert.Null(DatagramPlace.Of(IPAddress.Loopback, Open(70_000, key)));
        Assert.Null(DatagramPlace.Of(IPAddress.Loopback, Open(50_000, Google.Protobuf.ByteString.Empty)));
        Assert.Null(DatagramPlace.Of(IPAddress.Loopback, Open(50_000, key, StreamKind.Camera)));
        Assert.Null(DatagramPlace.Of(IPAddress.Loopback, new MediaStreamOpen { Kind = StreamKind.PcScreen }));
    }

    [Fact]
    public void PicturesOfTheOldWayComeTooLate()
    {
        var shown = new List<ulong>();
        var joined = new NewestFirst(p => shown.Add(p.PtsUs));

        foreach (var (time, config, key) in new[] { (1ul, true, false), (1ul, false, true), (2ul, false, false), (5ul, true, false), (5ul, false, true), (3ul, false, false), (6ul, false, false) })
        {
            joined.Take(new StreamPacket { Track = StreamTrack.Video, PtsUs = time, CodecConfig = config, KeyFrame = key });
        }

        joined.Take(new StreamPacket { Track = StreamTrack.Audio, PtsUs = 1 });
        Assert.Equal([1ul, 1, 2, 5, 5, 6, 1], shown);
    }

    private static DatagramPlace PlaceOf(WatchedDatagrams watched) => new(IPAddress.Loopback, (int)watched.Offer.Port, watched.Offer.Key.ToByteArray());

    private static async Task<DatagramSender> OpenAsync(ScreenDatagrams way)
    {
        DatagramSender? sender = null;
        await UntilAsync(() => (sender = way.Current()) is not null);
        return sender!;
    }

    private static async Task UntilAsync(Func<bool> done)
    {
        for (var i = 0; i < 250 && !done(); i++)
        {
            await Task.Delay(20, TestContext.Current.CancellationToken);
        }

        Assert.True(done());
    }
}
