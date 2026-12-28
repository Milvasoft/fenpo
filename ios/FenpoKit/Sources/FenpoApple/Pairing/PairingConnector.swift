import FenpoCore
import Foundation
import Network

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
    ///   - onLocalNetworkQuestion: Called with whether iOS holds connections back for the local network permission.
    /// - Returns: The open connection; the caller closes it.
    /// - Throws: `PairingFailureReason`, or `CancellationError` when the task was cancelled.
    public static func connect(
        to endpoints: [Endpoint],
        pinnedServerSHA256: [UInt8],
        identity: DeviceIdentity,
        onLocalNetworkQuestion: @escaping @Sendable (Bool) -> Void = { _ in }
    ) async throws -> TLSControlConnection {
        let connections = endpoints.map { endpoint in
            TLSControlConnection(endpoint: endpoint, pinnedServerSHA256: pinnedServerSHA256, identity: identity)
        }
        switch await ConnectionRace.run(connections, patience: patience, onLocalNetworkQuestion: onLocalNetworkQuestion) {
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
