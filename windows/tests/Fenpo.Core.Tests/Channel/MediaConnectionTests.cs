using System.IO.Pipelines;
using Fenpo.Core.Channel;
using Fenpo.Protocol.V1;

namespace Fenpo.Core.Tests.Channel;

/// <summary>
/// A picture or sound that goes on when its connection is replaced.
/// </summary>
public sealed class MediaConnectionTests
{
    private static readonly TimeSpan _long = TimeSpan.FromSeconds(30);

    [Fact]
    public async Task ReadingGoesOnWithTheNextConnection()
    {
        var first = new Side();
        var connection = new MediaConnection(first.Pc, _long, TimeProvider.System);
        await first.WriteAsync(1);
        Assert.Equal(1u, await PtsAsync(connection));

        var waiting = PtsAsync(connection);
        first.Break();
        var second = new Side();
        await second.WriteAsync(2);
        Assert.True(connection.Renew(second.Pc));

        Assert.Equal(2u, await waiting.WaitAsync(_long, TestContext.Current.CancellationToken));
        Assert.Equal(1, connection.Renewals);
    }

    [Fact]
    public async Task WithoutASessionThatGoesOnTheStreamEndsWithItsConnection()
    {
        var side = new Side();
        var connection = new MediaConnection(side.Pc, TimeSpan.Zero, TimeProvider.System);
        side.Close();

        Assert.Null(await connection.ReadAsync(TestContext.Current.CancellationToken));
        Assert.True(connection.Ended.IsCompleted);
        Assert.False(connection.Renew(new Side().Pc));
    }

    [Fact]
    public async Task AStreamNobodyOpensAgainEnds()
    {
        var side = new Side();
        var connection = new MediaConnection(side.Pc, TimeSpan.FromMilliseconds(50), TimeProvider.System);
        side.Break();

        Assert.Null(await connection.ReadAsync(TestContext.Current.CancellationToken).WaitAsync(_long, TestContext.Current.CancellationToken));
        Assert.False(connection.Renew(new Side().Pc));
    }

    [Fact]
    public async Task WritingGoesOnWithTheNextConnection()
    {
        var first = new Side();
        var connection = new MediaConnection(first.Pc, _long, TimeProvider.System);
        first.Break();
        var writing = connection.WriteAsync(new StreamPacket { PtsUs = 5 }, TestContext.Current.CancellationToken);
        var second = new Side();
        connection.Renew(second.Pc);

        Assert.True(await writing.WaitAsync(_long, TestContext.Current.CancellationToken));
        Assert.True(await connection.WriteAsync(new StreamPacket { PtsUs = 6 }, TestContext.Current.CancellationToken));
        Assert.Equal(6u, StreamPacket.Parser.ParseFrom((await EnvelopeFraming.ReadFrameAsync(second.Phone, TestContext.Current.CancellationToken))!).PtsUs);
    }

    private static async Task<ulong> PtsAsync(MediaConnection connection) => StreamPacket.Parser.ParseFrom((await connection.ReadAsync(TestContext.Current.CancellationToken))!).PtsUs;

    // One connection in memory: what the PC holds and what the phone holds.
    private sealed class Side
    {
        private readonly Pipe _toPc = new();
        private readonly Pipe _toPhone = new();
        private readonly Both _pc;

        public Side()
        {
            _pc = new Both(_toPc.Reader.AsStream(), _toPhone.Writer.AsStream());
            Phone = _toPhone.Reader.AsStream();
        }

        public Stream Pc => _pc;

        public Stream Phone { get; }

        public Task WriteAsync(ulong pts) => EnvelopeFraming.WriteFrameAsync(_toPc.Writer.AsStream(leaveOpen: true), new StreamPacket { PtsUs = pts });

        public void Close() => _toPc.Writer.Complete();

        public void Break()
        {
            _pc.Broken = true;
            _toPc.Writer.Complete(new IOException("broken"));
        }
    }

    private sealed class Both(Stream reads, Stream writes) : Stream
    {
        public bool Broken { get; set; }

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => true;

        public override long Length => throw new NotSupportedException();

        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override void Flush() => writes.Flush();

        public override Task FlushAsync(CancellationToken cancellationToken) => writes.FlushAsync(cancellationToken);

        public override int Read(byte[] buffer, int offset, int count) => reads.Read(buffer, offset, count);

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) => reads.ReadAsync(buffer, cancellationToken);

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => writes.Write(buffer, offset, count);

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) => Broken ? throw new IOException("broken") : writes.WriteAsync(buffer, cancellationToken);
    }
}
