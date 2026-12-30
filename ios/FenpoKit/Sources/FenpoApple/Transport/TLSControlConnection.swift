import CryptoKit
import FenpoCore
import FenpoProtocol
import Foundation
import Network
import Security
import Synchronization

/// Why the control connection failed.
public enum TLSConnectionError: Error, Equatable, Sendable {
    /// The PC closed the connection.
    case closed

    /// The connection was cancelled.
    case cancelled

    /// Network.framework reported an error.
    case network(String)

    /// The device that answered has another certificate than the pinned one.
    case certificateMismatch
}

/// One TLS 1.3 control connection to the PC (path ④): pinned server certificate, the phone's
/// certificate as client identity, `[uint32 BE length][Envelope]` framing.
///
/// Receive from one task at a time.
public actor TLSControlConnection {
    private let connection: NWConnection
    private let queue = DispatchQueue(label: "com.fenpo.tls")
    private var decoder = EnvelopeFrameDecoder()
    private var pending: [[UInt8]] = []
    private let log = FenpoLog("TLS")
    /// Waits for the handshake in `start()`; the certificate check can end it early.
    private let opening: Once<Void>

    /// Where this connection goes, for the log.
    public nonisolated let name: String

    /// Address this connection was made for; `nil` for a Bonjour service, see `remoteEndpoint`.
    public nonisolated let endpoint: Endpoint?

    /// Prepares a connection; nothing happens until `start()`.
    /// - Parameters:
    ///   - endpoint: PC address.
    ///   - pinnedServerSHA256: SHA-256 of the PC certificate (from the QR code or the pairing record).
    ///   - identity: The phone's identity, presented as client certificate.
    public init(endpoint: Endpoint, pinnedServerSHA256: [UInt8], identity: DeviceIdentity) {
        let opening = Once<Void>()
        self.opening = opening
        self.endpoint = endpoint
        name = endpoint.description
        connection = NWConnection(
            host: NWEndpoint.Host(endpoint.host),
            port: NWEndpoint.Port(rawValue: endpoint.port) ?? .any,
            using: Self.makeParameters(pinnedServerSHA256: pinnedServerSHA256, identity: identity, opening: opening)
        )
    }

    /// Prepares a connection to a PC that Bonjour found, over IPv4 like the PC's addresses. The
    /// certificate has to match all the same.
    /// - Parameters:
    ///   - service: The found service.
    ///   - pinnedServerSHA256: SHA-256 of the PC certificate from the pairing record.
    ///   - identity: The phone's identity, presented as client certificate.
    public init(service: FoundPC, pinnedServerSHA256: [UInt8], identity: DeviceIdentity) {
        let opening = Once<Void>()
        self.opening = opening
        endpoint = nil
        name = "Bonjour service \(LogRedactor.mark(service.serviceName))"
        let parameters = Self.makeParameters(pinnedServerSHA256: pinnedServerSHA256, identity: identity, opening: opening)
        if let options = parameters.defaultProtocolStack.internetProtocol as? NWProtocolIP.Options {
            options.version = .v4
        }
        connection = NWConnection(
            to: .service(name: service.serviceName, type: FenpoIdentifiers.bonjourServiceType, domain: service.domain, interface: nil),
            using: parameters
        )
    }

    private static func makeParameters(pinnedServerSHA256: [UInt8], identity: DeviceIdentity, opening: Once<Void>) -> NWParameters {
        let tls = NWProtocolTLS.Options()
        let options = tls.securityProtocolOptions
        sec_protocol_options_set_min_tls_protocol_version(options, .TLSv13)
        sec_protocol_options_set_max_tls_protocol_version(options, .TLSv13)
        if let localIdentity = sec_identity_create(identity.identity) {
            sec_protocol_options_set_local_identity(options, localIdentity)
        }
        let verifyQueue = DispatchQueue(label: "com.fenpo.tls.verify")
        sec_protocol_options_set_verify_block(options, { _, trust, complete in
            let isPinned = Self.matches(trust: trust, pinned: pinnedServerSHA256)
            if !isPinned {
                opening.resume(throwing: TLSConnectionError.certificateMismatch)
            }
            complete(isPinned)
        }, verifyQueue)
        return NWParameters(tls: tls, tcp: NWProtocolTCP.Options())
    }

    /// Connects and completes the TLS handshake. Call once.
    /// - Parameter onLocalNetworkQuestion: Called with whether iOS holds the connection back for the
    ///   local network permission: while its prompt is open, and after it was refused.
    public func start(onLocalNetworkQuestion: @escaping @Sendable (Bool) -> Void = { _ in }) async throws {
        let once = opening
        let connection = connection
        try await withTaskCancellationHandler {
            try await withCheckedThrowingContinuation { (continuation: CheckedContinuation<Void, Swift.Error>) in
                once.set(continuation)
                guard !Task.isCancelled else {
                    once.resume(throwing: CancellationError())
                    return
                }
                connection.pathUpdateHandler = { path in
                    onLocalNetworkQuestion(path.unsatisfiedReason == .localNetworkDenied)
                }
                connection.stateUpdateHandler = { [weak connection] state in
                    switch state {
                    case .ready:
                        once.resume(returning: ())
                    case .failed(let error):
                        once.resume(throwing: TLSConnectionError.network(String(describing: error)))
                    case .waiting:
                        // Also the state while iOS shows the local network prompt; the caller
                        // decides when to give up.
                        onLocalNetworkQuestion(connection?.currentPath?.unsatisfiedReason == .localNetworkDenied)
                    case .cancelled:
                        once.resume(throwing: TLSConnectionError.cancelled)
                    default:
                        break
                    }
                }
                connection.start(queue: queue)
            }
        } onCancel: {
            connection.cancel()
            once.resume(throwing: CancellationError())
        }
        log.info("TLS ready to \(self.name)")
    }

    /// Tries again at once when the connection waits, e.g. for the local network permission.
    public func retryIfWaiting() {
        if case .waiting = connection.state {
            connection.restart()
        }
    }

    /// Address this connection reached, once it is ready. `nil` for anything but IPv4: the PC
    /// listens on IPv4 only.
    public var remoteEndpoint: Endpoint? {
        guard case .hostPort(let host, let port)? = connection.currentPath?.remoteEndpoint, case .ipv4(let address) = host else {
            return nil
        }
        return Endpoint(host: address.rawValue.map { String($0) }.joined(separator: "."), port: port.rawValue)
    }

    /// How this connection goes, once it is ready.
    public var way: NetworkWay {
        let path = connection.currentPath
        let local = Self.address(of: path?.localEndpoint)
        return NetworkWay.find(
            local: local?.text,
            remote: Self.address(of: path?.remoteEndpoint)?.text,
            interface: local?.interface,
            usesWiFi: path?.usesInterfaceType(.wifi) == true,
            usesOther: path?.usesInterfaceType(.other) == true
        )
    }

    /// The iPhone's address and network interface on this connection, once it is ready: another one means another way.
    public var localAddress: String? {
        Self.address(of: connection.currentPath?.localEndpoint).map { "\($0.text) \($0.interface ?? "")" }
    }

    private static func address(of endpoint: NWEndpoint?) -> (text: String, interface: String?)? {
        guard case .hostPort(let host, _)? = endpoint, case .ipv4(let address) = host else {
            return nil
        }
        return (address.rawValue.map { String($0) }.joined(separator: "."), address.interface?.name)
    }

    /// Sends one Envelope.
    /// - Parameter envelope: Message to send.
    public func send(_ envelope: Fenpo_V1_Envelope) async throws {
        let frame = try EnvelopeFraming.frame(try envelope.serializedBytes())
        try await withCheckedThrowingContinuation { (continuation: CheckedContinuation<Void, Swift.Error>) in
            connection.send(content: Data(frame), completion: .contentProcessed { error in
                if let error {
                    continuation.resume(throwing: TLSConnectionError.network(String(describing: error)))
                } else {
                    continuation.resume()
                }
            })
        }
    }

    /// Hands an Envelope to the network at once: several leave in the order of the calls, which a session that
    /// goes on needs, since the PC ignores an id below one it has.
    /// - Parameters:
    ///   - envelope: Message to send.
    ///   - completion: Called from any thread once the network took it, or refused it.
    nonisolated func post(_ envelope: Fenpo_V1_Envelope, completion: @escaping @Sendable (TLSConnectionError?) -> Void) throws {
        let frame = try EnvelopeFraming.frame(try envelope.serializedBytes())
        connection.send(content: Data(frame), completion: .contentProcessed { error in
            completion(error.map { TLSConnectionError.network(String(describing: $0)) })
        })
    }

    /// Waits for the next Envelope.
    public func receive() async throws -> Fenpo_V1_Envelope {
        while pending.isEmpty {
            let bytes = try await receiveBytes()
            pending += try decoder.append(bytes)
        }
        return try Fenpo_V1_Envelope(serializedBytes: pending.removeFirst())
    }

    /// Writes bytes as they are, for data connections (file bodies, media frames).
    /// - Parameter data: Bytes to write.
    public func sendRaw(_ data: Data) async throws {
        try await withCheckedThrowingContinuation { (continuation: CheckedContinuation<Void, Swift.Error>) in
            connection.send(content: data, completion: .contentProcessed { error in
                if let error {
                    continuation.resume(throwing: TLSConnectionError.network(String(describing: error)))
                } else {
                    continuation.resume()
                }
            })
        }
    }

    /// Reads whatever bytes arrive next; `nil` when the other side closed the connection.
    public func receiveRaw() async throws -> Data? {
        do {
            return try await receiveBytes()
        } catch TLSConnectionError.closed {
            return nil
        }
    }

    /// Reads and discards until the other side closes, or the timeout passes. Closing a TLS socket
    /// with unread bytes resets it and can lose the last bytes in flight (protocol/README.md).
    /// - Parameter timeout: Longest wait.
    public func drain(timeout: Duration) async {
        let deadline = ContinuousClock.now + timeout
        while ContinuousClock.now < deadline {
            let remaining = deadline - ContinuousClock.now
            let result = try? await withTimeout(remaining) {
                try await self.receiveRaw()
            }
            guard result != nil else {
                return
            }
        }
    }

    /// Closes the connection.
    public func cancel() {
        connection.cancel()
    }

    /// A cancelled read (for example by `withTimeout`) cancels the connection: Network.framework
    /// cannot abandon a single receive, and a read that timed out leaves the stream unusable anyway.
    private func receiveBytes() async throws -> Data {
        try await withTaskCancellationHandler {
            try await receiveBytesUncancellable()
        } onCancel: {
            connection.cancel()
        }
    }

    private func receiveBytesUncancellable() async throws -> Data {
        try await withCheckedThrowingContinuation { (continuation: CheckedContinuation<Data, Swift.Error>) in
            connection.receive(minimumIncompleteLength: 1, maximumLength: 64 * 1024) { data, _, isComplete, error in
                if let error {
                    continuation.resume(throwing: TLSConnectionError.network(String(describing: error)))
                } else if let data, !data.isEmpty {
                    continuation.resume(returning: data)
                } else if isComplete {
                    continuation.resume(throwing: TLSConnectionError.closed)
                } else {
                    continuation.resume(returning: Data())
                }
            }
        }
    }

    /// The leaf certificate's SHA-256 equals the pinned value. No CA trust is involved.
    private static func matches(trust: sec_trust_t, pinned: [UInt8]) -> Bool {
        let secTrust = sec_trust_copy_ref(trust).takeRetainedValue()
        guard
            let chain = SecTrustCopyCertificateChain(secTrust) as? [SecCertificate],
            let leaf = chain.first
        else {
            return false
        }
        return CertificateFingerprint.sha256(leaf) == pinned
    }
}

/// Resumes a continuation at most once; later calls are ignored.
final class Once<Value: Sendable>: Sendable {
    private let continuation = Mutex<CheckedContinuation<Value, Swift.Error>?>(nil)

    func set(_ continuation: CheckedContinuation<Value, Swift.Error>) {
        self.continuation.withLock { $0 = continuation }
    }

    func resume(returning value: Value) {
        take()?.resume(returning: value)
    }

    func resume(throwing error: Swift.Error) {
        take()?.resume(throwing: error)
    }

    private func take() -> CheckedContinuation<Value, Swift.Error>? {
        continuation.withLock { stored in
            defer { stored = nil }
            return stored
        }
    }
}
