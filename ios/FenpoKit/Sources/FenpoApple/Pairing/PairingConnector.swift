import FenpoCore
import Foundation
import Network
import Synchronization

/// Finds the PC of a scanned code: all its addresses at once, the first one with the right
/// certificate wins. Nothing is sent, so the one-time token stays unused until there is a winner.
public enum PairingConnector {
    /// Three seconds for an address, and a minute for the user to answer the local network prompt.
    public static let patience = ConnectPatience(limit: .seconds(3), permissionLimit: .seconds(60))

    /// Connects to the first address that answers with the pinned certificate.
    /// - Parameters:
    ///   - endpoints: Addresses from the code.
    ///   - pinnedServerSHA256: SHA-256 of the PC certificate from the code.
    ///   - identity: The phone's identity.
    ///   - patience: How long one address may take.
    ///   - onLocalNetworkQuestion: Called with whether iOS holds connections back for the local network permission.
    /// - Returns: The open connection; the caller closes it.
    /// - Throws: `PairingFailureReason`, or `CancellationError` when the task was cancelled.
    public static func connect(
        to endpoints: [Endpoint],
        pinnedServerSHA256: [UInt8],
        identity: DeviceIdentity,
        patience: ConnectPatience = PairingConnector.patience,
        onLocalNetworkQuestion: @escaping @Sendable (Bool) -> Void = { _ in }
    ) async throws -> TLSControlConnection {
        let question = LocalNetworkQuestion(onChange: onLocalNetworkQuestion)
        let outcome: AddressRace.Outcome<TLSControlConnection> = await AddressRace.run(endpoints, connect: { endpoint in
            let connection = TLSControlConnection(endpoint: endpoint, pinnedServerSHA256: pinnedServerSHA256, identity: identity)
            return await open(connection, at: endpoint, patience: patience, question: question)
        }, discard: { connection in
            await connection.cancel()
        })
        switch outcome {
        case .connected(let connection):
            guard !Task.isCancelled else {
                await connection.cancel()
                throw CancellationError()
            }
            return connection
        case .failed(let failures):
            try Task.checkCancellation()
            throw PairingFailureReason(addresses: failures, hasWiFi: await hasWiFi())
        }
    }

    private static func open(
        _ connection: TLSControlConnection,
        at endpoint: Endpoint,
        patience: ConnectPatience,
        question: LocalNetworkQuestion
    ) async -> Result<TLSControlConnection, AddressFailure> {
        do {
            try await withThrowingTaskGroup(of: Void.self) { group in
                defer {
                    group.cancelAll()
                }
                group.addTask {
                    try await connection.start { isAsking in
                        question.set(isAsking, for: endpoint)
                    }
                }
                group.addTask {
                    var patience = patience
                    let tick = Duration.milliseconds(250)
                    var ticks = 0
                    while true {
                        try await Task.sleep(for: tick)
                        let isAsking = question.isAsking(endpoint)
                        if patience.isOver(after: tick, isAsking: isAsking) {
                            throw TimeoutError(duration: tick)
                        }
                        ticks += 1
                        // The permission may come at any moment; do not wait for iOS to notice.
                        if isAsking, ticks.isMultiple(of: 4) {
                            await connection.retryIfWaiting()
                        }
                    }
                }
                _ = try await group.next()
            }
            question.set(false, for: endpoint)
            return .success(connection)
        } catch {
            let log = FenpoLog("Pairing")
            log.info("No TLS to \(connection.name): \(String(describing: error))")
            let wasAsking = question.isAsking(endpoint)
            question.set(false, for: endpoint)
            await connection.cancel()
            if error as? TLSConnectionError == .certificateMismatch {
                return .failure(.wrongCertificate)
            }
            return .failure(wasAsking ? .localNetworkDenied : .unreachable)
        }
    }

    /// Whether the iPhone has a Wi-Fi network now.
    private static func hasWiFi() async -> Bool {
        let monitor = NWPathMonitor(requiredInterfaceType: .wifi)
        defer {
            monitor.cancel()
        }
        for await path in monitor {
            return path.status == .satisfied
        }
        return false
    }
}

/// Collects which addresses iOS holds back for the local network permission and reports when the
/// first one starts and the last one stops waiting.
private final class LocalNetworkQuestion: Sendable {
    private let asking = Mutex<Set<Endpoint>>([])
    private let onChange: @Sendable (Bool) -> Void

    init(onChange: @escaping @Sendable (Bool) -> Void) {
        self.onChange = onChange
    }

    func isAsking(_ endpoint: Endpoint) -> Bool {
        asking.withLock { $0.contains(endpoint) }
    }

    func set(_ isAsking: Bool, for endpoint: Endpoint) {
        // Reported inside the lock, so the last report is the current state.
        asking.withLock { endpoints in
            let before = endpoints.isEmpty
            if isAsking {
                endpoints.insert(endpoint)
            } else {
                endpoints.remove(endpoint)
            }
            if endpoints.isEmpty != before {
                onChange(!endpoints.isEmpty)
            }
        }
    }
}
