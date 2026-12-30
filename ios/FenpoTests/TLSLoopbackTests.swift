import FenpoApple
import FenpoCore
import FenpoProtocol
import Foundation
import Network
import Security
import Synchronization
import Testing

/// TLS 1.3 between `TLSControlConnection` and an in-process server that plays the PC:
/// pinned server certificate, the phone's certificate as client identity, framed Ping/Pong.
///
/// Hosted in the app so the keychain has the app's entitlements; package tests have none (-34018).
@Suite(.serialized)
struct TLSLoopbackTests {
    let keychain = Keychain(accessGroup: nil)

    @Test
    func pinnedHandshakeCarriesTheClientCertificate() async throws {
        let serverStore = DeviceIdentityStore(keychain: keychain, label: "test.tls.server")
        let clientStore = DeviceIdentityStore(keychain: keychain, label: "test.tls.client")
        defer {
            try? serverStore.delete()
            try? clientStore.delete()
        }
        let pc = try serverStore.loadOrCreate(commonName: "Test PC")
        let phone = try clientStore.loadOrCreate(commonName: "Test iPhone")

        let server = try await EchoServer.start(identity: pc)
        defer {
            server.stop()
        }

        let connection = TLSControlConnection(
            endpoint: Endpoint(host: "127.0.0.1", port: server.port),
            pinnedServerSHA256: pc.fingerprint,
            identity: phone
        )
        try await withTimeout(.seconds(10)) {
            try await connection.start()
        }

        var sequencer = EnvelopeSequencer()
        var ping = Fenpo_V1_Ping()
        ping.nonce = 7
        try await connection.send(sequencer.envelope(.ping(ping)))
        let reply = try await withTimeout(.seconds(10)) {
            try await connection.receive()
        }
        await connection.cancel()

        #expect(reply.pong.nonce == 7)
        #expect(reply.replyTo == 1)
        #expect(server.clientFingerprint == phone.fingerprint)
    }

    @Test
    func wrongPinStopsTheHandshake() async throws {
        let serverStore = DeviceIdentityStore(keychain: keychain, label: "test.tls.server2")
        let clientStore = DeviceIdentityStore(keychain: keychain, label: "test.tls.client2")
        defer {
            try? serverStore.delete()
            try? clientStore.delete()
        }
        let pc = try serverStore.loadOrCreate(commonName: "Test PC")
        let phone = try clientStore.loadOrCreate(commonName: "Test iPhone")

        let server = try await EchoServer.start(identity: pc)
        defer {
            server.stop()
        }

        var wrongPin = pc.fingerprint
        wrongPin[0] ^= 0xFF
        let connection = TLSControlConnection(
            endpoint: Endpoint(host: "127.0.0.1", port: server.port),
            pinnedServerSHA256: wrongPin,
            identity: phone
        )
        await #expect(throws: TLSConnectionError.certificateMismatch) {
            try await withTimeout(.seconds(10)) {
                try await connection.start()
            }
        }
        await connection.cancel()
    }

    /// The code lists several addresses: a dead one, another device and the PC itself twice. The
    /// one-time token must leave the phone once, and only to the PC.
    @Test
    func pairingReachesThePCOnceWhateverTheOtherAddressesDo() async throws {
        let serverStore = DeviceIdentityStore(keychain: keychain, label: "test.tls.server3")
        let otherStore = DeviceIdentityStore(keychain: keychain, label: "test.tls.other3")
        let clientStore = DeviceIdentityStore(keychain: keychain, label: "test.tls.client3")
        defer {
            try? serverStore.delete()
            try? otherStore.delete()
            try? clientStore.delete()
        }
        let pc = try serverStore.loadOrCreate(commonName: "Test PC")
        let other = try otherStore.loadOrCreate(commonName: "Other device")
        let phone = try clientStore.loadOrCreate(commonName: "Test iPhone")

        let dead = try await EchoServer.start(identity: pc)
        dead.stop()
        let stranger = try await EchoServer.start(identity: other)
        let first = try await EchoServer.start(identity: pc)
        let second = try await EchoServer.start(identity: pc)
        defer {
            stranger.stop()
            first.stop()
            second.stop()
        }

        let connection = try await PairingConnector.connect(
            to: [dead, stranger, first, second].map { Endpoint(host: "127.0.0.1", port: $0.port) },
            pinnedServerSHA256: pc.fingerprint,
            identity: phone
        )
        var sequencer = EnvelopeSequencer()
        var request = Fenpo_V1_PairingRequest()
        request.token = Data(repeating: 1, count: 16)
        try await connection.send(sequencer.envelope(.pairingRequest(request)))
        for _ in 0..<50 where first.messageCount + second.messageCount == 0 {
            try await Task.sleep(for: .milliseconds(100))
        }
        await connection.cancel()

        #expect(first.messageCount + second.messageCount == 1)
        #expect(stranger.messageCount == 0)
        #expect(dead.messageCount == 0)
    }

    @Test
    func pairingTellsAnotherDeviceFromASilentAddress() async throws {
        let otherStore = DeviceIdentityStore(keychain: keychain, label: "test.tls.other4")
        let clientStore = DeviceIdentityStore(keychain: keychain, label: "test.tls.client4")
        defer {
            try? otherStore.delete()
            try? clientStore.delete()
        }
        let other = try otherStore.loadOrCreate(commonName: "Other device")
        let phone = try clientStore.loadOrCreate(commonName: "Test iPhone")
        let dead = try await EchoServer.start(identity: other)
        dead.stop()
        let stranger = try await EchoServer.start(identity: other)
        defer {
            stranger.stop()
        }
        let deadAddress = Endpoint(host: "127.0.0.1", port: dead.port)
        let strangerAddress = Endpoint(host: "127.0.0.1", port: stranger.port)
        let pin = [UInt8](repeating: 7, count: 32)

        await #expect(throws: PairingFailureReason.wrongCertificate) {
            _ = try await PairingConnector.connect(to: [deadAddress, strangerAddress], pinnedServerSHA256: pin, identity: phone)
        }
        do {
            _ = try await PairingConnector.connect(to: [deadAddress], pinnedServerSHA256: pin, identity: phone)
            Issue.record("Connected to a closed port")
        } catch let reason as PairingFailureReason {
            // Which of the two depends on the network of the machine; both keep the code usable.
            #expect(reason == .pcUnreachable || reason == .noWiFi)
        }
    }
}

/// A TLS 1.3 server on 127.0.0.1 that requires a client certificate and answers one Ping.
final class EchoServer: @unchecked Sendable {
    private let listener: NWListener
    private let queue: DispatchQueue
    private let seenClient: FingerprintBox
    private(set) var port: UInt16 = 0

    /// Fingerprint of the certificate the client presented.
    var clientFingerprint: [UInt8]? {
        seenClient.value.withLock { $0 }
    }

    /// Messages clients sent, on all connections.
    var messageCount: Int {
        seenClient.messages.withLock { $0 }
    }

    static func start(identity: DeviceIdentity) async throws -> EchoServer {
        let server = try EchoServer(identity: identity)
        server.port = try await server.listen()
        return server
    }

    private init(identity: DeviceIdentity) throws {
        let queue = DispatchQueue(label: "test.echo")
        let seen = FingerprintBox()
        let tls = NWProtocolTLS.Options()
        let options = tls.securityProtocolOptions
        sec_protocol_options_set_min_tls_protocol_version(options, .TLSv13)
        guard let localIdentity = sec_identity_create(identity.identity) else {
            throw DeviceIdentityError.certificateRejected
        }
        sec_protocol_options_set_local_identity(options, localIdentity)
        sec_protocol_options_set_peer_authentication_required(options, true)
        sec_protocol_options_set_verify_block(options, { _, trust, complete in
            let secTrust = sec_trust_copy_ref(trust).takeRetainedValue()
            if let leaf = (SecTrustCopyCertificateChain(secTrust) as? [SecCertificate])?.first {
                let fingerprint = CertificateFingerprint.sha256(leaf)
                seen.value.withLock { $0 = fingerprint }
            }
            complete(true)
        }, queue)

        let parameters = NWParameters(tls: tls, tcp: NWProtocolTCP.Options())
        parameters.requiredLocalEndpoint = NWEndpoint.hostPort(host: "127.0.0.1", port: .any)
        self.queue = queue
        self.seenClient = seen
        listener = try NWListener(using: parameters)
    }

    func stop() {
        listener.cancel()
    }

    private func listen() async throws -> UInt16 {
        let listener = listener
        let queue = queue
        let seen = seenClient
        return try await withCheckedThrowingContinuation { continuation in
            let pending = PendingContinuation(continuation)
            listener.stateUpdateHandler = { state in
                switch state {
                case .ready:
                    pending.take()?.resume(returning: listener.port?.rawValue ?? 0)
                case .failed(let error):
                    pending.take()?.resume(throwing: error)
                default:
                    break
                }
            }
            listener.newConnectionHandler = { connection in
                connection.start(queue: queue)
                connection.receive(minimumIncompleteLength: 1, maximumLength: 65_536) { data, _, _, _ in
                    var decoder = EnvelopeFrameDecoder()
                    var sequencer = EnvelopeSequencer()
                    guard
                        let data,
                        let frame = try? decoder.append(data).first,
                        let request = try? Fenpo_V1_Envelope(serializedBytes: frame)
                    else {
                        return
                    }
                    seen.messages.withLock { $0 += 1 }
                    guard
                        let reply = Handshake.automaticReply(to: request, sequencer: &sequencer),
                        let bytes = try? EnvelopeFraming.frame(reply.serializedBytes())
                    else {
                        return
                    }
                    connection.send(content: Data(bytes), completion: .contentProcessed { _ in })
                }
            }
            listener.start(queue: queue)
        }
    }
}

/// What the server's callbacks saw: the client's fingerprint and how many messages came.
final class FingerprintBox: Sendable {
    let value = Mutex<[UInt8]?>(nil)
    let messages = Mutex(0)
}

/// Hands a continuation to the first caller only.
final class PendingContinuation<Value: Sendable>: Sendable {
    private let slot: Mutex<CheckedContinuation<Value, any Error>?>

    init(_ continuation: CheckedContinuation<Value, any Error>) {
        slot = Mutex(continuation)
    }

    func take() -> CheckedContinuation<Value, any Error>? {
        slot.withLock { stored in
            defer { stored = nil }
            return stored
        }
    }
}
