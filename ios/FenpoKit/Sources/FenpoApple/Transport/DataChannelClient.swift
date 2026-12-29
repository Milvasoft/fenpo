#if os(iOS)
import FenpoCore
import FenpoProtocol
import Foundation
import UIKit

extension LocalDevice {
    /// This phone's `Hello`.
    /// - Parameter role: Which part of the app opens the session.
    @MainActor
    public static func makeHello(role: Fenpo_V1_SessionRole = .app) -> Fenpo_V1_Hello {
        Handshake.makeHello(
            deviceID: deviceID,
            deviceName: UIDevice.current.name,
            appVersion: appVersion,
            osVersion: osVersion,
            model: model,
            role: role
        )
    }
}

/// What the paired PC said when it did not open a session.
public enum DataChannelError: Error, Equatable, Sendable {
    /// The PC, proved by its certificate, does not know this iPhone any more.
    case forgottenByPC

    /// No address of the PC led to a session.
    case unreachable([AddressFailure])
}

/// An open control connection after `Hello`.
public struct DataChannel: Sendable {
    /// The TLS connection; cancel it when done.
    public let connection: TLSControlConnection

    /// What the PC agreed to.
    public let session: NegotiatedSession

    /// Id source of this connection, already past the `Hello`.
    public var sequencer: EnvelopeSequencer

    /// Address of the PC's control server; data and media connections go there too.
    public let endpoint: Endpoint
}

/// Opens the Wi-Fi control connection (path ④) to the paired PC from any process, including the
/// share extension: pairing record from the App Group, identity from the shared keychain.
public struct DataChannelClient: Sendable {
    private let store: PairedPCStore
    private let identityStore: DeviceIdentityStore
    private let role: Fenpo_V1_SessionRole

    /// Creates the client.
    /// - Parameters:
    ///   - store: Where the pairing is.
    ///   - identityStore: Where this phone's certificate is.
    ///   - role: Which part of the app opens the sessions; every extension names itself.
    public init(store: PairedPCStore = PairedPCStore(), identityStore: DeviceIdentityStore = DeviceIdentityStore(), role: Fenpo_V1_SessionRole = .app) {
        self.store = store
        self.identityStore = identityStore
        self.role = role
    }

    /// What this phone says in its `Hello`.
    @MainActor
    var hello: Fenpo_V1_Hello {
        LocalDevice.makeHello(role: role)
    }

    /// Connects to the paired PC at whichever address answers first and exchanges `Hello`.
    /// - Parameter found: PCs Bonjour sees now; the paired one's services are tried like its
    ///   addresses. Empty in the extensions, which do not browse.
    /// - Throws: A `DataChannelError`, or `FenpoActionError.notPaired` or `.paused`.
    @MainActor
    public func connect(found: [FoundPC] = []) async throws -> DataChannel {
        guard let record = store.load() else {
            throw FenpoActionError.notPaired
        }
        guard !ConnectionPause().isOn else {
            throw FenpoActionError.paused
        }
        let endpoints = record.endpoints.compactMap(Endpoint.init(parsing:))
        let services = PCAddresses.services(in: found, of: record.pcID)
        guard !endpoints.isEmpty || !services.isEmpty, !record.certificateSHA256.isEmpty else {
            throw DataChannelError.unreachable([])
        }
        let identity = try identityStore.loadOrCreate()
        let connections = endpoints.map { TLSControlConnection(endpoint: $0, pinnedServerSHA256: record.certificateSHA256, identity: identity) }
            + services.map { TLSControlConnection(service: $0, pinnedServerSHA256: record.certificateSHA256, identity: identity) }

        let patience = ConnectPatience(limit: .seconds(5), permissionLimit: .seconds(5))
        let connection: TLSControlConnection
        switch await ConnectionRace.run(connections, patience: patience) {
        case .connected(let winner):
            connection = winner
        case .failed(let failures):
            throw DataChannelError.unreachable(failures)
        }
        do {
            return try await greet(on: connection, record: record)
        } catch {
            FenpoLog("DataChannel").info("No data channel at \(connection.name): \(String(describing: error))")
            await connection.cancel()
            if case Handshake.Error.peerError(.notPaired, _) = error {
                throw DataChannelError.forgottenByPC
            }
            throw DataChannelError.unreachable([.unreachable])
        }
    }

    /// Exchanges `Hello` on a connection whose certificate matched.
    @MainActor
    private func greet(on connection: TLSControlConnection, record: PairedPCRecord) async throws -> DataChannel {
        let hello = hello
        var sequencer = EnvelopeSequencer()
        try await connection.send(sequencer.envelope(.hello(hello)))
        let answer = try await withTimeout(.seconds(5)) {
            try await connection.receive()
        }
        let session = try Handshake.negotiate(local: hello, remote: answer)
        if let endpoint = connection.endpoint {
            return DataChannel(connection: connection, session: session, sequencer: sequencer, endpoint: endpoint)
        }
        guard let endpoint = await connection.remoteEndpoint else {
            throw FenpoActionError.notConnected
        }
        remember(endpoint, for: record)
        return DataChannel(connection: connection, session: session, sequencer: sequencer, endpoint: endpoint)
    }

    /// Keeps an address Bonjour led to, now that the PC there has proved who it is.
    private func remember(_ endpoint: Endpoint, for record: PairedPCRecord) {
        // The pairing may have changed while connecting.
        guard var current = store.load(), current.pcID == record.pcID, current.certificateSHA256 == record.certificateSHA256 else {
            return
        }
        current.endpoints = PCAddresses.adding(endpoint, to: current.endpoints)
        do {
            try store.update(current)
        } catch {
            FenpoLog("DataChannel").error("Saving the PC's new address failed: \(String(describing: error))")
        }
    }

    /// Opens a data or media connection to the same PC: same pinned TLS, no Hello. The caller writes
    /// the first frame (`TransferStreamHeader` or `MediaStreamOpen`).
    /// - Parameter endpoint: Address of the PC's control server.
    @MainActor
    public func openStream(to endpoint: Endpoint) async throws -> TLSControlConnection {
        guard let record = store.load() else {
            throw FenpoActionError.notPaired
        }
        let identity = try identityStore.loadOrCreate()
        let connection = TLSControlConnection(endpoint: endpoint, pinnedServerSHA256: record.certificateSHA256, identity: identity)
        do {
            try await withTimeout(.seconds(10)) {
                try await connection.start()
            }
        } catch {
            await connection.cancel()
            throw FenpoActionError.notConnected
        }
        return connection
    }

    /// Sends `OpenUrl` over Wi-Fi ("Open on PC" from the share extension).
    /// - Parameter url: Link to open on the PC.
    @MainActor
    public func openOnPC(_ url: URL) async throws {
        var message = Fenpo_V1_OpenUrl()
        message.url = url.absoluteString
        try await sendOnce(.openURL(message), needing: .openURL)
    }

    /// Puts something on the PC's clipboard over a short-lived Wi-Fi connection (share extension).
    /// - Parameter payload: Text, link or image.
    @MainActor
    public func sendClipboard(_ payload: ClipboardPayload) async throws {
        try await sendOnce(.clipboard(payload.item()), needing: .clipboard)
    }

    /// Opens a channel for one message. A large image can take a while: the channel answers the PC's
    /// pings meanwhile, else the PC would close it.
    @MainActor
    private func sendOnce(_ body: Fenpo_V1_Envelope.OneOf_Body, needing capability: Fenpo_V1_Capability) async throws {
        let wifi = WiFiChannel(client: self)
        try await wifi.connectIfNeeded()
        defer {
            wifi.disconnect()
        }
        guard wifi.session?.supports(capability) == true else {
            throw FenpoActionError.unsupportedByPC
        }
        try await wifi.send(body)
    }
}
#endif
