using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Fenpo.Core.Channel;
using Fenpo.Core.Pairing;
using Fenpo.Core.Storage;
using Fenpo.Core.Transfers;
using Fenpo.Protocol.V1;
using Google.Protobuf;
using Microsoft.Extensions.Logging.Abstractions;

namespace Fenpo.Transport.Tests;

/// <summary>
/// The S5 scenarios against the product server, with a TLS client playing the phone over loopback.
/// </summary>
public sealed class ControlServerTests : IAsyncLifetime
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"fenpo-transport-{Guid.NewGuid():N}");
    private readonly MemoryDevices _devices = new();
    private readonly TestClock _clock = new();
    private readonly PairingTokens _tokens;
    private readonly RecordingTransfers _transfers = new();
    private readonly ConcurrentQueue<bool> _sessionChanges = new();
    private readonly ConcurrentQueue<FailedPairing> _failures = new();
    private PcCertificate _pcCertificate = null!;
    private ControlServer _server = null!;

    public ControlServerTests() => _tokens = new PairingTokens(_clock);

    public ValueTask InitializeAsync()
    {
        _pcCertificate = PcCertificate.LoadOrCreate(Path.Combine(_folder, "pc.pfx"), "TEST-PC");
        _server = new ControlServer(_pcCertificate, _tokens, _devices, new NoCounters(), new PcIdentity("pc-1", "TEST-PC", "0.1.0", "Windows test", string.Empty), NullLogger<ControlServer>.Instance, _clock);
        _server.UseTransfers(_transfers);
        _server.SessionChanged += (_, change) => _sessionChanges.Enqueue(change.Connected);
        _server.PairingFailed += (_, failure) => _failures.Enqueue(failure);
        _server.PairingApprovalRequested += (_, approval) =>
        {
            _asked = approval;

            if (_approve is { } allow)
            {
                approval.Decide(allow);
            }
        };
        _server.Start(0);
        return ValueTask.CompletedTask;
    }

    // What the PC's user answers when a phone asks to pair; null when nobody is there.
    private bool? _approve = true;
    private PairingApproval? _asked;

    public async ValueTask DisposeAsync()
    {
        await _server.DisposeAsync();
        _pcCertificate.Dispose();
        Directory.Delete(_folder, recursive: true);
    }

    [Fact]
    public async Task PortHeldByAnotherProgramIsReplacedByOneClosely()
    {
        await using var second = new ControlServer(_pcCertificate, _tokens, _devices, new NoCounters(), new PcIdentity("pc-2", "TEST-PC", "0.1.0", "Windows test", string.Empty), NullLogger<ControlServer>.Instance, _clock);

        second.Start(_server.Port);

        Assert.NotEqual(_server.Port, second.Port);
        Assert.InRange(second.Port, 1, 65535);
    }

    [Fact]
    public async Task ADamagedCertificateStaysUntilAPhonePairsWithTheNewOne()
    {
        var path = Path.Combine(_folder, "damaged.pfx");
        File.WriteAllText(path, "not a certificate");
        using var identity = PcCertificate.LoadOrCreate(path, "TEST-PC");

        Assert.Equal(StoredFileState.Damaged, identity.State);
        Assert.Equal("not a certificate", File.ReadAllText(path));

        await using var server = new ControlServer(identity, _tokens, _devices, new NoCounters(), new PcIdentity("pc-2", "TEST-PC", "0.1.0", "Windows test", string.Empty), NullLogger<ControlServer>.Instance, _clock);
        server.PairingApprovalRequested += (_, approval) => approval.Decide(true);
        server.Start(0);
        using var phoneCertificate = PhoneCertificate();
        await using var phone = await ConnectAsync(phoneCertificate, identity.Fingerprint, server.Port);
        var result = await RequestAsync(phone, new Envelope { Id = 1, PairingRequest = Request(server.PairingUri().Token) });

        Assert.True(result.PairingResult.Accepted);
        using var again = PcCertificate.LoadOrCreate(path, "TEST-PC");
        Assert.Equal(StoredFileState.Good, again.State);
        Assert.Equal(identity.Fingerprint, again.Fingerprint);
    }

    [Fact]
    public async Task ValidQrPairsAndTheConnectionContinuesWithHelloAndPing()
    {
        var uri = _server.PairingUri();
        using var phoneCertificate = PhoneCertificate();
        await using var phone = await ConnectAsync(phoneCertificate, uri.Fingerprint);

        var result = await RequestAsync(phone, new Envelope { Id = 1, PairingRequest = Request(uri.Token) });
        var hello = await RequestAsync(phone, new Envelope { Id = 2, Hello = new Hello { DeviceId = "phone-1", Platform = DevicePlatform.Ios, OsVersion = "iOS 27.0.1" } });
        var pong = await RequestAsync(phone, new Envelope { Id = 3, Ping = new Ping { Nonce = 77 } });

        Assert.True(result.PairingResult.Accepted);
        Assert.Equal("pc-1", result.PairingResult.PcId);
        Assert.Equal(32, result.PairingResult.BleChannelKey.Length);
        Assert.Equal(DevicePlatform.Windows, hello.Hello.Platform);
        Assert.Equal(2ul, hello.ReplyTo);
        Assert.Equal(77ul, pong.Pong.Nonce);

        var device = Assert.Single(_devices.All);
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(phoneCertificate.RawData)), device.CertificateSha256);
        Assert.Equal(result.PairingResult.BleChannelKey.ToByteArray(), device.BleKey);
    }

    [Fact]
    public async Task WrongOrReusedTokenIsRefused()
    {
        var uri = _server.PairingUri();
        using var phoneCertificate = PhoneCertificate();

        await using (var phone = await ConnectAsync(phoneCertificate, uri.Fingerprint))
        {
            var wrong = await RequestAsync(phone, new Envelope { Id = 1, PairingRequest = Request(new byte[16]) });
            Assert.Equal(PairingFailure.TokenInvalid, wrong.PairingResult.Failure);
        }

        await using (var phone = await ConnectAsync(phoneCertificate, uri.Fingerprint))
        {
            Assert.True((await RequestAsync(phone, new Envelope { Id = 1, PairingRequest = Request(uri.Token) })).PairingResult.Accepted);
        }

        await using (var phone = await ConnectAsync(phoneCertificate, uri.Fingerprint))
        {
            var reused = await RequestAsync(phone, new Envelope { Id = 1, PairingRequest = Request(uri.Token) });
            Assert.False(reused.PairingResult.Accepted);
        }
    }

    [Fact]
    public async Task PairingWaitsForTheUsersApproval()
    {
        _approve = false;
        var uri = _server.PairingUri();
        using var phoneCertificate = PhoneCertificate();
        await using var phone = await ConnectAsync(phoneCertificate, uri.Fingerprint);

        var result = await RequestAsync(phone, new Envelope { Id = 1, PairingRequest = Request(uri.Token) });

        Assert.False(result.PairingResult.Accepted);
        Assert.Equal(PairingFailure.RejectedByUser, result.PairingResult.Failure);
        Assert.Equal(PairingFailureReason.Refused, Assert.Single(_failures).Reason);
        Assert.Empty(_devices.All);
    }

    [Fact]
    public async Task InvalidatedTokenDoesNotPair()
    {
        var uri = _server.PairingUri();
        _tokens.Invalidate();
        using var phoneCertificate = PhoneCertificate();
        await using var phone = await ConnectAsync(phoneCertificate, uri.Fingerprint);

        var result = await RequestAsync(phone, new Envelope { Id = 1, PairingRequest = Request(uri.Token) });

        Assert.False(result.PairingResult.Accepted);
        Assert.Equal(PairingFailure.TokenExpired, result.PairingResult.Failure);
        Assert.Equal(PairingFailureReason.CodeExpired, Assert.Single(_failures).Reason);
    }

    [Fact]
    public async Task EachWrongCodeHasItsReason()
    {
        using var certificate = PhoneCertificate();
        var used = _server.PairingUri().Token;
        await PairAsync(certificate);
        var expired = _server.PairingUri().Token;
        _clock.Advance(PairingTokens.Lifetime);

        Assert.Equal(PairingFailure.TokenInvalid, await FailureOfAsync(certificate, Request(used)));
        Assert.Equal(PairingFailure.TokenExpired, await FailureOfAsync(certificate, Request(expired)));
        Assert.Equal(PairingFailure.TokenInvalid, await FailureOfAsync(certificate, Request(new byte[16])));

        Assert.Equal(new[] { PairingFailureReason.CodeUsed, PairingFailureReason.CodeExpired, PairingFailureReason.CodeForeign }, _failures.Select(f => f.Reason).ToArray());
        Assert.All(_failures, f => Assert.Equal(("bugiphone", DevicePlatform.Ios), (f.DeviceName, f.Platform)));
    }

    // A phone that does not say which reasons it knows gets the value it always got.
    [Theory]
    [InlineData(0u, PairingFailure.RejectedByUser)]
    [InlineData((uint)PairingFailure.NoAnswer, PairingFailure.NoAnswer)]
    public async Task WithoutAnAnswerThePairingEndsAfterAMinute(uint highestKnown, PairingFailure expected)
    {
        _approve = null;
        using var certificate = PhoneCertificate();
        var request = Request(_server.PairingUri().Token);
        request.HighestFailure = highestKnown;

        var failure = FailureOfAsync(certificate, request);
        await UntilAsync(() => _clock.Waiting == 1);
        _clock.Advance(ControlServer.ApprovalTimeout);

        Assert.Equal(expected, await failure);
        Assert.Equal(PairingFailureReason.NoAnswer, Assert.Single(_failures).Reason);
        Assert.False(await _asked!.Decision);
        Assert.Empty(_devices.All);
    }

    [Theory]
    [InlineData(0u, PairingFailure.RejectedByUser)]
    [InlineData((uint)PairingFailure.OtherKey, PairingFailure.OtherKey)]
    public async Task AnotherKeyForAKnownPhoneNamesTheOldOne(uint highestKnown, PairingFailure expected)
    {
        using var paired = PhoneCertificate();
        using var other = PhoneCertificate();
        await PairAsync(paired);
        var request = Request(_server.PairingUri().Token);
        request.DeviceName = "new phone";
        request.HighestFailure = highestKnown;

        Assert.Equal(expected, await FailureOfAsync(other, request));
        Assert.Equal(new FailedPairing("new phone", DevicePlatform.Ios, PairingFailureReason.OtherKey, "bugiphone", request.DeviceId), Assert.Single(_failures));
    }

    [Fact]
    public async Task APhoneOverTheVpnIsKnownAsSuchAndLeavesWhenTheVpnIsTurnedOff()
    {
        _server.IsVpnAddress = _ => true;
        var uri = _server.PairingUri();
        using var certificate = PhoneCertificate();
        await using var phone = await ConnectAsync(certificate, uri.Fingerprint);
        await RequestAsync(phone, new Envelope { Id = 1, PairingRequest = Request(uri.Token) });
        await RequestAsync(phone, new Envelope { Id = 2, Hello = new Hello { DeviceId = "phone-1", Platform = DevicePlatform.Android } });

        Assert.True(_server.IsOverVpn(Assert.Single(_devices.All).DeviceId));

        await UntilAsync(() => _sessionChanges.Count == 1);
        _server.VpnAllowed = false;
        await _server.DisconnectVpnAsync();
        await UntilAsync(() => _sessionChanges.Count == 2);

        await Assert.ThrowsAnyAsync<IOException>(async () => await ConnectAsync(certificate, uri.Fingerprint));
    }

    [Fact]
    public async Task DeviceIdOfAPairedPhoneCannotBeTakenByAnotherCertificate()
    {
        var uri = _server.PairingUri();
        using var paired = PhoneCertificate();
        await using (var phone = await ConnectAsync(paired, uri.Fingerprint))
        {
            Assert.True((await RequestAsync(phone, new Envelope { Id = 1, PairingRequest = Request(uri.Token) })).PairingResult.Accepted);
        }

        var second = _server.PairingUri();
        using var other = PhoneCertificate();
        await using (var phone = await ConnectAsync(other, second.Fingerprint))
        {
            var result = await RequestAsync(phone, new Envelope { Id = 1, PairingRequest = Request(second.Token) });
            Assert.False(result.PairingResult.Accepted);
        }

        var device = Assert.Single(_devices.All);
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(paired.RawData)), device.CertificateSha256);
    }

    [Fact]
    public async Task PairedCertificateReconnectsUnknownOneIsRefused()
    {
        var uri = _server.PairingUri();
        using var paired = PhoneCertificate();
        using var stranger = PhoneCertificate();

        await using (var phone = await ConnectAsync(paired, uri.Fingerprint))
        {
            await RequestAsync(phone, new Envelope { Id = 1, PairingRequest = Request(uri.Token) });
        }

        await using (var phone = await ConnectAsync(paired, uri.Fingerprint))
        {
            Assert.Equal("TEST-PC", (await RequestAsync(phone, new Envelope { Id = 1, Hello = new Hello { DeviceId = "phone-1" } })).Hello.DeviceName);
        }

        await using (var phone = await ConnectAsync(stranger, uri.Fingerprint))
        {
            Assert.Equal(ErrorCode.NotPaired, (await RequestAsync(phone, new Envelope { Id = 1, Hello = new Hello { DeviceId = "x" } })).Error.Code);
        }
    }

    [Fact]
    public async Task AndroidKeystoreStyleCertificatePairs()
    {
        // Android Keystore's default certificate (ANDROID.md A3): CN=fake, serial 1, 1970–2048, no SAN, no EKU.
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest("CN=fake", key, HashAlgorithmName.SHA256);
        using var created = request.Create(request.SubjectName, X509SignatureGenerator.CreateForECDsa(key), new DateTimeOffset(1970, 1, 1, 0, 0, 0, TimeSpan.Zero), new DateTimeOffset(2048, 1, 1, 0, 0, 0, TimeSpan.Zero), [1]);
        using var keystoreCertificate = X509CertificateLoader.LoadPkcs12(created.CopyWithPrivateKey(key).Export(X509ContentType.Pfx), null, X509KeyStorageFlags.UserKeySet);
        var uri = _server.PairingUri();

        await using var phone = await ConnectAsync(keystoreCertificate, uri.Fingerprint);
        var result = await RequestAsync(phone, new Envelope { Id = 1, PairingRequest = Request(uri.Token) });
        var hello = await RequestAsync(phone, new Envelope { Id = 2, Hello = new Hello { DeviceId = "phone-1", Platform = DevicePlatform.Android, OsVersion = "Android 17" } });

        Assert.True(result.PairingResult.Accepted);
        Assert.Equal(DevicePlatform.Windows, hello.Hello.Platform);
    }

    [Fact]
    public async Task DataConnectionFromAPairedPhoneReachesTheTransfers()
    {
        var uri = _server.PairingUri();
        using var phoneCertificate = PhoneCertificate();

        await using (var phone = await ConnectAsync(phoneCertificate, uri.Fingerprint))
        {
            await RequestAsync(phone, new Envelope { Id = 1, PairingRequest = Request(uri.Token) });
        }

        await using (var data = await ConnectAsync(phoneCertificate, uri.Fingerprint))
        {
            await WriteBareFrameAsync(data, new TransferStreamHeader { TransferId = "t-1" }.ToByteArray());
            await data.WriteAsync("hello"u8.ToArray(), TestContext.Current.CancellationToken);
            await data.FlushAsync(TestContext.Current.CancellationToken);

            var (device, transferId, bytes) = await _transfers.Received.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
            Assert.Equal("phone-1", device.DeviceId);
            Assert.Equal("t-1", transferId);
            Assert.Equal("hello", bytes);
        }
    }

    [Fact]
    public async Task DataConnectionFromAnUnpairedCertificateIsClosed()
    {
        using var stranger = PhoneCertificate();
        await using var data = await ConnectAsync(stranger, _server.PairingUri().Fingerprint);

        await WriteBareFrameAsync(data, new TransferStreamHeader { TransferId = "t-1" }.ToByteArray());

        Assert.Equal(0, await data.ReadAsync(new byte[1], TestContext.Current.CancellationToken).AsTask().WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));
        Assert.False(_transfers.Received.Task.IsCompleted);
    }

    [Fact]
    public async Task WhileTheUserIsDisconnectedNoPhoneGetsIn()
    {
        using var certificate = PhoneCertificate();
        await PairAsync(certificate);
        await using var phone = await OpenSessionAsync(certificate);

        await _server.CloseAsync(closed: true);

        Assert.Null(await ReadAsync(phone));
        Assert.False(_server.IsConnected("phone-1"));
        await Assert.ThrowsAnyAsync<Exception>(() => OpenSessionAsync(certificate));

        await _server.CloseAsync(closed: false);
        await using var again = await OpenSessionAsync(certificate);
        Assert.True(_server.IsConnected("phone-1"));
    }

    [Fact]
    public async Task AReturningPhoneReplacesItsSilentSession()
    {
        using var certificate = PhoneCertificate();
        await PairAsync(certificate);
        await using var old = await OpenSessionAsync(certificate);
        await using var current = await OpenSessionAsync(certificate);
        Assert.Equal(Envelope.BodyOneofCase.Ping, (await ReadAsync(old))?.BodyCase);

        // Already before the old session is given up, messages go to the new one.
        Assert.True(await _server.SendAsync("phone-1", Message("first"), TestContext.Current.CancellationToken));
        Assert.Equal("first", (await ReadAsync(current))?.WifiWanted.Reason);

        Check(after: 4);

        Assert.Null(await ReadAsync(old));
        Assert.True(_server.IsConnected("phone-1"));
        Assert.True(await _server.SendAsync("phone-1", Message("second"), TestContext.Current.CancellationToken));
        Assert.Equal("second", (await ReadAsync(current))?.WifiWanted.Reason);
    }

    [Fact]
    public async Task TwoAnsweringSessionsOfOnePhoneBothStay()
    {
        using var certificate = PhoneCertificate();
        await PairAsync(certificate);
        await using var app = await OpenSessionAsync(certificate, SessionRole.App);
        await using var share = await OpenSessionAsync(certificate, SessionRole.Share);
        await AnswerPingAsync(app);

        // The server answers in order, so after this it has seen the pong too.
        Assert.Equal(1ul, (await RequestAsync(app, new Envelope { Id = 5, Ping = new Ping { Nonce = 1 } })).Pong.Nonce);
        Check(after: 4);

        Assert.Equal(2ul, (await RequestAsync(app, new Envelope { Id = 6, Ping = new Ping { Nonce = 2 } })).Pong.Nonce);
        Assert.Equal(3ul, (await RequestAsync(share, new Envelope { Id = 6, Ping = new Ping { Nonce = 3 } })).Pong.Nonce);

        // The extension came later, but the PC's messages are for the app.
        Assert.True(await _server.SendAsync("phone-1", Message("for the app"), TestContext.Current.CancellationToken));
        Assert.Equal("for the app", (await ReadAsync(app))?.WifiWanted.Reason);
    }

    [Fact]
    public async Task APhoneThatVanishedIsReportedOnce()
    {
        using var certificate = PhoneCertificate();
        await PairAsync(certificate);
        await using var phone = await OpenSessionAsync(certificate);
        await UntilAsync(() => _sessionChanges.Count == 1);

        Check(after: 15);
        Assert.Equal(Envelope.BodyOneofCase.Ping, (await ReadAsync(phone))?.BodyCase);
        Check(after: 10);
        Assert.True(_server.IsConnected("phone-1"));
        Assert.False(_server.IsAnswering("phone-1"));
        Check(after: 5);
        Assert.Equal(Envelope.BodyOneofCase.Ping, (await ReadAsync(phone))?.BodyCase);
        Check(after: 10);

        await UntilAsync(() => _sessionChanges.Count == 2);
        Assert.False(_server.IsConnected("phone-1"));
        Assert.Null(await ReadAsync(phone));
        Assert.False(await _server.SendAsync("phone-1", Message("too late"), TestContext.Current.CancellationToken));
        Assert.Equal(new[] { true, false }, _sessionChanges.ToArray());
    }

    [Fact]
    public async Task ASessionGoesOnOverANewConnectionWithoutLosingAMessage()
    {
        using var certificate = PhoneCertificate();
        await PairAsync(certificate);
        var hellos = 0;
        var resumed = 0;
        _server.HelloReceived += (_, _) => Interlocked.Increment(ref hellos);
        _server.SessionResumed += (_, _) => Interlocked.Increment(ref resumed);
        var (old, hello) = await OpenResumableAsync(certificate);
        Assert.False(hello.Resumed);
        Assert.True(await _server.SendAsync("phone-1", Message("arrived"), TestContext.Current.CancellationToken));
        var arrived = await ReadAsync(old);
        await EnvelopeFraming.WriteAsync(old, new Envelope { Version = 1, Id = 9, WifiWanted = new WifiWanted { Reason = "from the phone" } }, TestContext.Current.CancellationToken);
        Assert.Equal(1ul, (await RequestAsync(old, new Envelope { Id = 10, Ping = new Ping { Nonce = 1 } })).Pong.Nonce);
        await old.DisposeAsync();
        await UntilAsync(() => !_server.IsAnswering("phone-1"));

        // Nobody noticed: the phone counts as connected and what is said to it waits.
        Assert.True(_server.IsConnected("phone-1"));
        Assert.True(await _server.SendAsync("phone-1", Message("while away"), TestContext.Current.CancellationToken));

        var (current, again) = await OpenResumableAsync(certificate, received: arrived!.Id);
        await using var phone = current;

        Assert.True(again.Resumed);
        Assert.Equal(10ul, again.Received);
        Assert.Equal("while away", (await ReadAsync(phone))?.WifiWanted.Reason);
        Assert.True(await _server.SendAsync("phone-1", Message("after"), TestContext.Current.CancellationToken));
        Assert.Equal("after", (await ReadAsync(phone))?.WifiWanted.Reason);
        Assert.True(_server.IsAnswering("phone-1"));
        await UntilAsync(() => resumed == 1);
        Assert.Equal(1, hellos);
        Assert.DoesNotContain(false, _sessionChanges);
    }

    [Fact]
    public async Task ANewConnectionTakesTheSessionOverWhileTheOldOneIsOpen()
    {
        using var certificate = PhoneCertificate();
        await PairAsync(certificate);
        var (old, _) = await OpenResumableAsync(certificate);
        await using var before = old;

        var (current, hello) = await OpenResumableAsync(certificate, received: 2);
        await using var phone = current;

        Assert.True(hello.Resumed);
        Assert.Null(await ReadAsync(before));
        Assert.Equal(1ul, (await RequestAsync(phone, new Envelope { Id = 20, Ping = new Ping { Nonce = 1 } })).Pong.Nonce);
        Assert.True(_server.IsAnswering("phone-1"));
    }

    [Fact]
    public async Task APhoneThatDoesNotComeBackIsGoneAfterTheGrace()
    {
        using var certificate = PhoneCertificate();
        await PairAsync(certificate);
        var (phone, _) = await OpenResumableAsync(certificate);
        await phone.DisposeAsync();
        await UntilAsync(() => !_server.IsAnswering("phone-1"));

        Check(after: 11);
        Assert.True(_server.IsConnected("phone-1"));
        Check(after: 1);

        await UntilAsync(() => !_server.IsConnected("phone-1"));
        await UntilAsync(() => _sessionChanges.Contains(false));
        var (late, hello) = await OpenResumableAsync(certificate, received: 2);
        await using var again = late;
        Assert.False(hello.Resumed);
        Assert.Equal(0ul, hello.Received);
    }

    [Fact]
    public async Task APhoneThatSaysGoodbyeIsNotWaitedFor()
    {
        using var certificate = PhoneCertificate();
        await PairAsync(certificate);
        var (phone, _) = await OpenResumableAsync(certificate);
        await using var app = phone;

        await EnvelopeFraming.WriteAsync(phone, new Envelope { Version = 1, Id = 2, SessionEnd = new SessionEnd() }, TestContext.Current.CancellationToken);

        await UntilAsync(() => !_server.IsConnected("phone-1"));
    }

    [Fact]
    public async Task ASilentResumablePhoneIsWaitedForAndMayComeBack()
    {
        using var certificate = PhoneCertificate();
        await PairAsync(certificate);
        var (phone, _) = await OpenResumableAsync(certificate);
        await using var silent = phone;

        Check(after: 15);
        Check(after: 10);
        Check(after: 5);
        Check(after: 10);
        await UntilAsync(() => !_server.IsAnswering("phone-1"));
        Assert.True(_server.IsConnected("phone-1"));

        var (current, hello) = await OpenResumableAsync(certificate, received: 2);
        await using var again = current;
        Assert.True(hello.Resumed);
        Assert.DoesNotContain(false, _sessionChanges);
    }

    [Fact]
    public async Task OneLateAnswerKeepsTheSession()
    {
        using var certificate = PhoneCertificate();
        await PairAsync(certificate);
        await using var phone = await OpenSessionAsync(certificate);

        Check(after: 15);
        Check(after: 12);
        await AnswerPingAsync(phone);
        await UntilAsync(() => _server.IsAnswering("phone-1"));

        // The miss is forgotten: one more does not close the session either.
        Check(after: 15);
        Check(after: 10);
        Assert.True(_server.IsConnected("phone-1"));
    }

    [Fact]
    public async Task APhoneThatOnlyAnswersPingsStaysConnected()
    {
        using var certificate = PhoneCertificate();
        await PairAsync(certificate);
        await using var phone = await OpenSessionAsync(certificate);

        for (var i = 0; i < 8; i++)
        {
            Check(after: 15);
            _clock.Advance(TimeSpan.FromSeconds(3));
            Assert.False(_server.IsAnswering("phone-1"));
            await AnswerPingAsync(phone);
            await UntilAsync(() => _server.IsAnswering("phone-1"));
        }

        Assert.True(_server.IsConnected("phone-1"));
        Assert.Equal(new[] { true }, _sessionChanges.ToArray());
    }

    [Fact]
    public async Task AFileOnItsWayKeepsTheControlSession()
    {
        using var certificate = PhoneCertificate();
        await PairAsync(certificate);
        await using var phone = await OpenSessionAsync(certificate);
        Check(after: 15);
        _clock.Advance(TimeSpan.FromSeconds(1));

        await using var data = await ConnectAsync(certificate, _pcCertificate.Fingerprint);
        await WriteBareFrameAsync(data, new TransferStreamHeader { TransferId = "t-1" }.ToByteArray());
        await data.WriteAsync("hello"u8.ToArray(), TestContext.Current.CancellationToken);
        await data.FlushAsync(TestContext.Current.CancellationToken);
        await _transfers.Received.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        // The first unanswered ping does not count while bytes move, so the second one is only the first miss.
        Check(after: 9);
        Check(after: 5);
        Check(after: 10);
        Assert.True(_server.IsConnected("phone-1"));
    }

    [Fact]
    public async Task Tls12IsRefused()
    {
        using var phoneCertificate = PhoneCertificate();

        await Assert.ThrowsAnyAsync<Exception>(async () =>
        {
            await using var phone = await ConnectAsync(phoneCertificate, _server.PairingUri().Fingerprint, protocols: SslProtocols.Tls12);
            await RequestAsync(phone, new Envelope { Id = 1, Hello = new Hello() });
        });
    }

    [Fact]
    public async Task PhoneRejectsAServerWithAnotherFingerprint()
    {
        using var phoneCertificate = PhoneCertificate();

        await Assert.ThrowsAsync<AuthenticationException>(() => ConnectAsync(phoneCertificate, new byte[32]));
    }

    [Fact]
    public void QrUriRoundTrips()
    {
        var uri = _server.PairingUri();

        Assert.True(PairingUri.TryParse(uri.ToString(), out var parsed));
        Assert.Equal(uri.PcId, parsed!.PcId);
        Assert.Equal(uri.Fingerprint, parsed.Fingerprint);
        Assert.Equal(uri.Token, parsed.Token);
        Assert.All(parsed.Addresses, a => Assert.EndsWith($":{_server.Port}", a, StringComparison.Ordinal));
        Assert.True(uri.ToString().Length < 250);
    }

    private static PairingRequest Request(byte[] token) => new()
    {
        Token = ByteString.CopyFrom(token),
        DeviceId = "phone-1",
        DeviceName = "bugiphone",
        Platform = DevicePlatform.Ios,
    };

    private static Envelope Message(string text) => new() { WifiWanted = new WifiWanted { Reason = text } };

    private void Check(int after)
    {
        _clock.Advance(TimeSpan.FromSeconds(after));
        _server.CheckSessions();
    }

    private async Task PairAsync(X509Certificate2 certificate)
    {
        var uri = _server.PairingUri();
        await using var phone = await ConnectAsync(certificate, uri.Fingerprint);
        Assert.True((await RequestAsync(phone, new Envelope { Id = 1, PairingRequest = Request(uri.Token) })).PairingResult.Accepted);
    }

    private async Task<PairingFailure> FailureOfAsync(X509Certificate2 certificate, PairingRequest request)
    {
        await using var phone = await ConnectAsync(certificate, _pcCertificate.Fingerprint);
        var result = (await RequestAsync(phone, new Envelope { Id = 1, PairingRequest = request })).PairingResult;
        Assert.False(result.Accepted);
        return result.Failure;
    }

    private async Task<SslStream> OpenSessionAsync(X509Certificate2 certificate, SessionRole role = SessionRole.Unspecified)
    {
        var phone = await ConnectAsync(certificate, _pcCertificate.Fingerprint);
        var hello = await RequestAsync(phone, new Envelope { Id = 1, Hello = new Hello { DeviceId = "phone-1", Platform = DevicePlatform.Ios, SessionRole = role } });
        Assert.Equal(Envelope.BodyOneofCase.Hello, hello.BodyCase);
        return phone;
    }

    private async Task<(SslStream Phone, Hello Hello)> OpenResumableAsync(X509Certificate2 certificate, ulong received = 0)
    {
        var phone = await ConnectAsync(certificate, _pcCertificate.Fingerprint);
        var hello = await RequestAsync(phone, new Envelope
        {
            Id = 1,
            Hello = new Hello { DeviceId = "phone-1", Platform = DevicePlatform.Ios, SessionRole = SessionRole.App, SessionId = "s-1", Received = received, Capabilities = { Capability.SessionResume } },
        });
        return (phone, hello.Hello);
    }

    // What a released phone does with a ping.
    private static async Task AnswerPingAsync(Stream phone)
    {
        var ping = await ReadAsync(phone);
        Assert.Equal(Envelope.BodyOneofCase.Ping, ping?.BodyCase);
        await EnvelopeFraming.WriteAsync(phone, new Envelope { Version = 1, Id = 100, ReplyTo = ping!.Id, Pong = new Pong { Nonce = ping.Ping.Nonce } });
    }

    // The next message from the PC, or null when it closed the connection.
    private static async Task<Envelope?> ReadAsync(Stream phone)
    {
        try
        {
            return await EnvelopeFraming.ReadAsync(phone).WaitAsync(TimeSpan.FromSeconds(10));
        }
        catch (IOException)
        {
            return null;
        }
    }

    private static async Task UntilAsync(Func<bool> condition)
    {
        for (var i = 0; !condition(); i++)
        {
            Assert.True(i < 500, "Waited too long");
            await Task.Delay(20);
        }
    }

    private static X509Certificate2 PhoneCertificate()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var created = new CertificateRequest("CN=phone", key, HashAlgorithmName.SHA256).CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(1));
        return X509CertificateLoader.LoadPkcs12(created.Export(X509ContentType.Pfx), null, X509KeyStorageFlags.UserKeySet);
    }

    private async Task<SslStream> ConnectAsync(X509Certificate2 phoneCertificate, byte[] expectedFingerprint, int? port = null, SslProtocols protocols = SslProtocols.Tls13)
    {
        var tcp = new TcpClient();
        await tcp.ConnectAsync("127.0.0.1", port ?? _server.Port);
        var ssl = new SslStream(tcp.GetStream(), false, (sender, certificate, chain, errors) => certificate is not null && SHA256.HashData(certificate.GetRawCertData()).AsSpan().SequenceEqual(expectedFingerprint));
        await ssl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
        {
            TargetHost = "fenpo",
            ClientCertificates = [phoneCertificate],
            EnabledSslProtocols = protocols,
        });
        return ssl;
    }

    private static async Task<Envelope> RequestAsync(Stream phone, Envelope request)
    {
        request.Version = 1;
        await EnvelopeFraming.WriteAsync(phone, request);
        return await EnvelopeFraming.ReadAsync(phone) ?? throw new EndOfStreamException("The PC closed the connection");
    }

    private static async Task WriteBareFrameAsync(Stream stream, byte[] body)
    {
        var prefix = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(prefix, (uint)body.Length);
        await stream.WriteAsync(prefix);
        await stream.WriteAsync(body);
        await stream.FlushAsync();
    }

    private sealed class RecordingTransfers : ITransferDataConnections
    {
        public TaskCompletionSource<(PairedAppDevice Device, string TransferId, string Bytes)> Received { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task HandleAsync(PairedAppDevice device, string transferId, ulong offset, Stream stream, CancellationToken cancellationToken)
        {
            var buffer = new byte[5];
            await stream.ReadExactlyAsync(buffer, cancellationToken);
            Received.TrySetResult((device, transferId, System.Text.Encoding.ASCII.GetString(buffer)));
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

    private sealed class MemoryDevices : IPairedAppDevices
    {
        public void Remove(string deviceId)
        {
        }

        private readonly List<PairedAppDevice> _devices = [];

        public IReadOnlyList<PairedAppDevice> All
        {
            get
            {
                lock (_devices)
                {
                    return [.. _devices];
                }
            }
        }

        public void Save(PairedAppDevice device)
        {
            lock (_devices)
            {
                _devices.RemoveAll(d => d.DeviceId == device.DeviceId);
                _devices.Add(device);
            }
        }
    }
}
