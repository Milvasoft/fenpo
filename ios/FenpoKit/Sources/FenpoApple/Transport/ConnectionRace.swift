import FenpoCore
import Foundation
import Synchronization

/// Opens connections to several addresses of the PC at once and keeps the first one that completes
/// the pinned TLS handshake. Nothing is sent on any of them.
enum ConnectionRace {
    /// Runs the race.
    /// - Parameters:
    ///   - connections: Connections that were not started yet.
    ///   - patience: How long one of them may take.
    ///   - onLocalNetworkQuestion: Called with whether iOS holds connections back for the local network permission.
    /// - Returns: The open connection, or why each one failed. All others are closed.
    static func run(
        _ connections: [TLSControlConnection],
        patience: ConnectPatience,
        onLocalNetworkQuestion: @escaping @Sendable (Bool) -> Void = { _ in }
    ) async -> AddressRace.Outcome<TLSControlConnection> {
        let question = LocalNetworkQuestion(onChange: onLocalNetworkQuestion)
        return await AddressRace.run(connections, connect: { connection in
            await open(connection, patience: patience, question: question)
        }, discard: { connection in
            await connection.cancel()
        })
    }

    private static func open(
        _ connection: TLSControlConnection,
        patience: ConnectPatience,
        question: LocalNetworkQuestion
    ) async -> Result<TLSControlConnection, AddressFailure> {
        let id = ObjectIdentifier(connection)
        do {
            try await withThrowingTaskGroup(of: Void.self) { group in
                defer {
                    group.cancelAll()
                }
                group.addTask {
                    try await connection.start { isAsking in
                        question.set(isAsking, for: id)
                    }
                }
                group.addTask {
                    var patience = patience
                    let tick = Duration.milliseconds(250)
                    var ticks = 0
                    while true {
                        try await Task.sleep(for: tick)
                        let isAsking = question.isAsking(id)
                        if patience.isOver(after: tick, isAsking: isAsking) {
                            throw TimeoutError(duration: tick * (ticks + 1))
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
            question.set(false, for: id)
            return .success(connection)
        } catch {
            let wasAsking = question.isAsking(id)
            question.set(false, for: id)
            await connection.cancel()
            if !(error is CancellationError) {
                let log = FenpoLog("TLS")
                log.info("No TLS to \(connection.name): \(String(describing: error))")
            }
            if error as? TLSConnectionError == .certificateMismatch {
                return .failure(.wrongCertificate)
            }
            return .failure(wasAsking ? .localNetworkDenied : .unreachable)
        }
    }
}

/// Collects which connections iOS holds back for the local network permission and reports when the
/// first one starts and the last one stops waiting.
private final class LocalNetworkQuestion: Sendable {
    private let asking = Mutex<Set<ObjectIdentifier>>([])
    private let onChange: @Sendable (Bool) -> Void

    init(onChange: @escaping @Sendable (Bool) -> Void) {
        self.onChange = onChange
    }

    func isAsking(_ connection: ObjectIdentifier) -> Bool {
        asking.withLock { $0.contains(connection) }
    }

    func set(_ isAsking: Bool, for connection: ObjectIdentifier) {
        // Reported inside the lock, so the last report is the current state.
        asking.withLock { connections in
            let wasEmpty = connections.isEmpty
            if isAsking {
                connections.insert(connection)
            } else {
                connections.remove(connection)
            }
            if connections.isEmpty != wasEmpty {
                onChange(!connections.isEmpty)
            }
        }
    }
}
