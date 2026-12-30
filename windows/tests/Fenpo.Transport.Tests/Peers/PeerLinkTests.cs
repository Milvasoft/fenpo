using System.Collections.Concurrent;
using System.Globalization;
using Fenpo.Core.Channel;
using Fenpo.Core.Pairing;
using Fenpo.Core.Peers;
using Fenpo.Protocol.V1;
using Fenpo.Transport.Peers;
using Microsoft.Extensions.Logging.Abstractions;

namespace Fenpo.Transport.Tests.Peers;

/// <summary>
/// Two PCs on one machine, each with its own certificate and server.
/// </summary>
public sealed class PeerLinkTests : IAsyncLifetime
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"fenpo-peers-{Guid.NewGuid():N}");
    private Pc _a = null!;
    private Pc _b = null!;

    public ValueTask InitializeAsync()
    {
        _a = new Pc(Path.Combine(_folder, "a"), "pc-a", "Desk");
        _b = new Pc(Path.Combine(_folder, "b"), "pc-b", "Laptop");
        return ValueTask.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        await _a.DisposeAsync();
        await _b.DisposeAsync();
        Directory.Delete(_folder, recursive: true);
    }

    [Fact]
    public async Task TwoPcsShowTheSameDigitsPairAndConnect()
    {
        var (asked, answered) = await BeginAsync();

        Assert.Equal(asked.Code, answered.Code);
        Assert.Equal(("Laptop", "Desk"), (asked.Name, answered.Name));
        Assert.True(asked.Asked);
        Assert.False(answered.Asked);

        asked.Decide(true);
        answered.Decide(true);
        Assert.Equal(PcPairingEnd.Paired, await asked.End.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));
        Assert.Equal(PcPairingEnd.Paired, await answered.End.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));
        await UntilAsync(() => _a.Link.IsConnected("pc-b") && _b.Link.IsConnected("pc-a"));
    }

    [Fact]
    public async Task OneNoIsEnough()
    {
        var (asked, answered) = await BeginAsync();
        asked.Decide(true);
        answered.Decide(false);

        Assert.Equal(PcPairingEnd.Refused, await asked.End.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));
        Assert.Equal(PcPairingEnd.Refused, await answered.End.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));
        Assert.Empty(_a.Pcs.All);
        Assert.Empty(_b.Pcs.All);
    }

    [Fact]
    public async Task APcIsOnlyPairedWhileItsUserWantsIt()
    {
        _b.Link.TakesPairing = false;

        var (pairing, end) = await _a.Link.PairAsync(_b.Address, TestContext.Current.CancellationToken);

        Assert.Null(pairing);
        Assert.Equal(PcPairingEnd.NotReady, end);
        Assert.Empty(_b.Asked);
        Assert.Equal(PcPairingEnd.Unreachable, (await _a.Link.PairAsync("127.0.0.1:1", TestContext.Current.CancellationToken)).End);
        Assert.Equal(PcPairingEnd.Unreachable, (await _a.Link.PairAsync("nonsense", TestContext.Current.CancellationToken)).End);
    }

    [Fact]
    public async Task ItIsNotPairedWithItself() => Assert.Null((await _a.Link.PairAsync(_a.Address, TestContext.Current.CancellationToken)).Pairing);

    [Fact]
    public async Task MessagesArriveInOrderFromAPcThatIsKnownByItsCertificate()
    {
        await ConnectAsync();

        for (var i = 0; i < 50; i++)
        {
            Assert.True(await _a.Link.SendAsync("pc-b", new Envelope { PeerInput = new PeerInput { Move = new PcPointerMove { Dx = i } } }));
        }

        await UntilAsync(() => _b.Received.Count == 50);
        Assert.Equal(Enumerable.Range(0, 50).Select(i => (float)i), _b.Received.Select(m => m.Envelope.PeerInput.Move.Dx));
        Assert.All(_b.Received, m => Assert.Equal("pc-a", m.Pc.DeviceId));
    }

    [Fact]
    public async Task WhatAPcMayDoIsToldAtOnce()
    {
        await ConnectAsync();
        await UntilAsync(() => _b.Link.GrantedBy("pc-a") is { Input: true, Screen: false, Clipboard: true });

        _a.Pcs.Update("pc-b", p => p with { MayWatch = true, MayControl = false });

        await UntilAsync(() => _b.Link.GrantedBy("pc-a") is { Input: false, Screen: true });
    }

    [Fact]
    public async Task AForgottenPcIsSentAwayAndComesBackOnlyByPairing()
    {
        await ConnectAsync();

        await _a.Link.ForgetAsync("pc-b");

        await UntilAsync(() => !_b.Link.IsConnected("pc-a"));
        _b.Link.LookNow();
        await Task.Delay(500, TestContext.Current.CancellationToken);
        Assert.False(_b.Link.IsConnected("pc-a"));
        Assert.False(_a.Link.IsConnected("pc-b"));
    }

    [Fact]
    public async Task AConnectionThatBreaksComesBack()
    {
        await ConnectAsync();
        _b.Link.Turn(off: true);
        await UntilAsync(() => !_a.Link.IsConnected("pc-b"));
        await Task.Delay(300, TestContext.Current.CancellationToken);
        Assert.False(_a.Link.IsConnected("pc-b"));

        _b.Link.Turn(off: false);

        await UntilAsync(() => _a.Link.IsConnected("pc-b") && _b.Link.IsConnected("pc-a"));
    }

    [Fact]
    public async Task APictureGetsItsOwnConnection()
    {
        await ConnectAsync();
        var opened = new TaskCompletionSource<(PairedPc Pc, MediaStreamOpen Open)>();
        _b.Link.StreamOpened = async (pc, open, stream, address, cancellationToken) =>
        {
            opened.SetResult((pc, open));
            await stream.WriteAsync("picture"u8.ToArray(), cancellationToken);
        };

        await using var stream = await _a.Link.OpenStreamAsync("pc-b", new MediaStreamOpen { StreamId = "s1", Kind = StreamKind.Screen }, TestContext.Current.CancellationToken);

        Assert.NotNull(stream);
        var (from, what) = await opened.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.Equal(("pc-a", "s1"), (from.DeviceId, what.StreamId));
        var bytes = new byte[7];
        await stream.ReadExactlyAsync(bytes, TestContext.Current.CancellationToken);
        Assert.Equal("picture"u8.ToArray(), bytes);
    }

    [Fact]
    public async Task APairedPcIsNoPhone()
    {
        await ConnectAsync();

        Assert.Empty(_a.Phones.All);
        Assert.Empty(_b.Phones.All);
    }

    private static async Task UntilAsync(Func<bool> done)
    {
        for (var i = 0; i < 500 && !done(); i++)
        {
            await Task.Delay(20, TestContext.Current.CancellationToken);
        }

        Assert.True(done());
    }

    private async Task ConnectAsync()
    {
        var (asked, answered) = await BeginAsync();
        asked.Decide(true);
        answered.Decide(true);
        await UntilAsync(() => _a.Link.IsConnected("pc-b") && _b.Link.IsConnected("pc-a"));

        // Both may have opened one at the same moment; wait until one is left.
        await Task.Delay(300, TestContext.Current.CancellationToken);
        await UntilAsync(() => _a.Link.IsConnected("pc-b") && _b.Link.IsConnected("pc-a"));
    }

    private async Task<(PcPairing Asked, PcPairing Answered)> BeginAsync()
    {
        var (pairing, end) = await _a.Link.PairAsync(_b.Address, TestContext.Current.CancellationToken);
        Assert.Equal(PcPairingEnd.Paired, end);
        await UntilAsync(() => !_b.Asked.IsEmpty);
        return (pairing!, _b.Asked.First());
    }

    private sealed class Pc : IAsyncDisposable
    {
        private readonly PcCertificate _certificate;
        private readonly ControlServer _server;

        public Pc(string folder, string id, string name)
        {
            Directory.CreateDirectory(folder);
            var identity = new PcIdentity(id, name, "0.1.0", "Windows test", string.Empty);
            _certificate = PcCertificate.LoadOrCreate(Path.Combine(folder, "pc.pfx"), name);
            _server = new ControlServer(_certificate, new PairingTokens(), Phones, new NoCounters(), identity, NullLogger<ControlServer>.Instance);
            Pcs = new PairedPcs(Path.Combine(folder, "pcs.json"), NullLogger<PairedPcs>.Instance);
            Link = new PeerLink(_server, _certificate, identity, Pcs, NullLogger<PeerLink>.Instance) { TakesPairing = true };
            Link.PairingAsked += (_, pairing) => Asked.Enqueue(pairing);
            Link.MessageReceived += (_, message) => Received.Enqueue(message);
            _server.Start(0);
            Link.Start();
        }

        public NoPhones Phones { get; } = new();

        public PairedPcs Pcs { get; }

        public PeerLink Link { get; }

        public ConcurrentQueue<PcPairing> Asked { get; } = new();

        public ConcurrentQueue<(PairedPc Pc, Envelope Envelope)> Received { get; } = new();

        public string Address => string.Create(CultureInfo.InvariantCulture, $"127.0.0.1:{_server.Port}");

        public async ValueTask DisposeAsync()
        {
            await Link.DisposeAsync();
            await _server.DisposeAsync();
            _certificate.Dispose();
        }
    }

    private sealed class NoCounters : IBleCounters
    {
        public ulong NextSend(string deviceId) => 1;

        public bool TryAcceptReceived(string deviceId, ulong counter) => true;

        public void Reset(string deviceId)
        {
        }
    }

    private sealed class NoPhones : IPairedAppDevices
    {
        public IReadOnlyList<PairedAppDevice> All => [];

        public void Save(PairedAppDevice device) => throw new InvalidOperationException("A PC was paired as a phone");

        public void Remove(string deviceId)
        {
        }
    }
}
