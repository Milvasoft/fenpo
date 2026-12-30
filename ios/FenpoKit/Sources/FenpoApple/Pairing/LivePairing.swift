#if os(iOS)
import FenpoCore
import FenpoProtocol
import Foundation
import UIKit

/// Pairing over the real channels: TLS data channel from the QR code, then the Bluetooth bond
/// through AccessorySetupKit, then the PC's `Hello` on the BLE channel. Every step throws a
/// `PairingFailureReason`, or `CancellationError` when the user left it.
@MainActor
public final class LivePairing: PairingProviding {
    private enum Failure: Swift.Error {
        /// The keychain can be read, but has no channel key for the paired PC.
        case keyMissing
    }

    /// How long the PC may take to answer the `Hello` over Bluetooth.
    private static let helloLimit = Duration.seconds(20)

    private let identityStore: DeviceIdentityStore
    private let store: PairedPCStore
    private nonisolated let central: BLECentral
    private let accessories: AccessorySetup
    private let log = FenpoLog("Pairing")

    /// Called when the PC said yes and another PC is the active one so far: ends what runs with that one.
    var beforeChange: (() async -> Void)?

    /// Called right after a new pairing was saved: connections of the one before must not go on. Says
    /// whether another PC was the active one until now.
    var onPaired: ((_ isOtherPC: Bool) -> Void)?

    /// Creates the pairing flow.
    public init(identityStore: DeviceIdentityStore, store: PairedPCStore, central: BLECentral, accessories: AccessorySetup) {
        self.identityStore = identityStore
        self.store = store
        self.central = central
        self.accessories = accessories
    }

    public nonisolated func startDataChannel(scannedCode: String, onWait: @escaping @Sendable (PairingProgress.Wait) -> Void) async throws -> PairedPC {
        try await runDataChannel(scannedCode, onWait: onWait)
    }

    public nonisolated func bondBluetooth(_ choice: BluetoothChoice) async throws {
        do {
            try await runBluetoothBond(choice)
        } catch {
            throw Self.bluetoothFailure(error)
        }
    }

    public nonisolated func waitForNotificationSharing() async throws {
        // The PC sends PcStatus after its Hello and again when the user allows notification sharing.
        let central = central
        do {
            try await withTimeout(.seconds(180)) {
                try await central.waitForNotificationsSubscribed()
            }
        } catch is TimeoutError {
            throw PairingFailureReason.notificationsOff
        }
    }

    /// The Bluetooth channel has its key.
    public var isChannelConfigured: Bool {
        central.isConfigured
    }

    /// Does what `resumeChannel()` does if it could not be done yet, e.g. because Fenpo was started
    /// before the first unlock. Safe to call any time.
    public func resumeChannelIfNeeded() {
        if !central.isConfigured {
            resumeChannel()
        }
    }

    /// Keys the BLE channel for the stored pairing and starts reconnecting. Call at launch.
    public func resumeChannel() {
        guard !ConnectionPause().isOn, let record = store.load(), let identifier = record.bluetoothIdentifier, record.bluetoothReachedAnotherPC != true else {
            return
        }
        do {
            try configureChannel(for: record)
            central.connect(to: identifier)
        } catch PairedPCStore.Error.countersMissing, Failure.keyMissing {
            log.error("The Bluetooth channel key is lost")
            central.reportLostKey()
        } catch {
            log.error("Resuming the BLE channel failed: \(String(describing: error))")
        }
    }

    // MARK: - Data channel

    private func runDataChannel(_ scannedCode: String, onWait: @escaping @Sendable (PairingProgress.Wait) -> Void) async throws -> PairedPC {
        let code = try PairingQRCode(parsing: scannedCode)
        let identity = try identityStore.loadOrCreate()
        onWait(.connecting)
        let connection = try await PairingConnector.connect(to: code.endpoints, pinnedServerSHA256: code.certificateSHA256, identity: identity) { isAsking in
            onWait(isAsking ? .localNetwork : .connecting)
        }
        defer {
            Task {
                await connection.cancel()
            }
        }
        log.info("Asking \(connection.name) to pair")
        onWait(.approval)
        return try await exchange(on: connection, code: code)
    }

    /// The one-time token leaves the phone here, once and only to the connection that won.
    private func exchange(on connection: TLSControlConnection, code: PairingQRCode) async throws -> PairedPC {
        var sequencer = EnvelopeSequencer()

        var request = Fenpo_V1_PairingRequest()
        request.token = Data(code.token)
        request.deviceID = LocalDevice.deviceID
        request.deviceName = UIDevice.current.name
        request.platform = .ios
        request.highestFailure = PairingFailureReason.highestFailure
        let result = try await answer(to: sequencer.envelope(.pairingRequest(request)), on: connection)
        guard result.accepted else {
            log.info("The PC declined: \(String(describing: result.failure))")
            throw PairingFailureReason(result.failure)
        }
        guard result.pcID == code.pcID, result.bleChannelKey.count == 32 else {
            log.error("The PC's answer does not fit the code")
            throw PairingFailureReason.general
        }

        let name = result.pcName.isEmpty ? code.pcName : result.pcName
        try await save(result, code: code, name: name)

        // S5: the pairing connection continues as a normal session with Hello.
        var systemName = ""
        let hello = LocalDevice.makeHello()
        do {
            try await connection.send(sequencer.envelope(.hello(hello)))
            let answer = try await withTimeout(.seconds(10)) {
                try await connection.receive()
            }
            let session = try Handshake.negotiate(local: hello, remote: answer)
            systemName = session.peerPlatform == .windows ? "Windows" : ""
        } catch {
            log.error("Hello after pairing failed: \(String(describing: error))")
        }
        // The accessory from before connects again by itself, with the new key.
        resumeChannel()
        return PairedPC(id: code.pcID, name: name, systemName: systemName)
    }

    private func answer(to request: Fenpo_V1_Envelope, on connection: TLSControlConnection) async throws -> Fenpo_V1_PairingResult {
        let reply: Fenpo_V1_Envelope
        do {
            try await connection.send(request)
            // The PC asks its user, so allow time.
            reply = try await withTimeout(.seconds(90)) {
                try await connection.receive()
            }
        } catch {
            try Task.checkCancellation()
            log.error("No answer from the PC: \(String(describing: error))")
            throw error is TimeoutError ? PairingFailureReason.noAnswer : PairingFailureReason.connectionLost
        }
        guard case .pairingResult(let result) = reply.body else {
            log.error("The PC answered with \(reply.bodyName)")
            throw PairingFailureReason.general
        }
        return result
    }

    private func save(_ result: Fenpo_V1_PairingResult, code: PairingQRCode, name: String) async throws {
        // Pairing the same PC again keeps its Bluetooth accessory: AccessorySetupKit does not list an accessory the
        // app already has, so the picker would come up empty and the channel would stay without its key (31 October).
        let isOtherPC = store.load().map { $0.pcID != code.pcID } ?? false
        if isOtherPC {
            await beforeChange?()
        }
        let previous = store.list()[code.pcID]
        var record = PairedPCRecord(pcID: code.pcID, name: name, certificateSHA256: code.certificateSHA256, endpoints: code.endpoints.map(\.description))
        if let previous, previous.bluetoothReachedAnotherPC != true {
            record.bluetoothIdentifier = previous.bluetoothIdentifier
            record.bluetoothConfirmed = previous.bluetoothConfirmed
        }
        // The old channel still holds the old key: a message sealed or opened on it now would save
        // its counters over the new key's. Without an await in between, nothing can.
        central.disconnect()
        do {
            try store.save(record, bleChannelKey: Array(result.bleChannelKey))
        } catch {
            // The PC from before is still the active one.
            resumeChannel()
            throw error
        }
        log.info("Paired with \(LogRedactor.mark(name)); \(store.list().pcs.count) PC(s) now")
        onPaired?(isOtherPC)
    }

    // MARK: - Bluetooth

    private func runBluetoothBond(_ choice: BluetoothChoice) async throws {
        guard let record = store.load() else {
            throw PairingFailureReason.general
        }
        if let identifier = record.bluetoothIdentifier, choice == .automatic, central.isUp(to: identifier) {
            return
        }
        try await accessories.waitUntilReady()
        // Without an accessory iOS says Bluetooth is off even when it is on. The picker, which adds the
        // first one, does not need Bluetooth to be on for the app.
        if !accessories.accessories.isEmpty {
            try await central.waitUntilAvailable(for: .seconds(2))
        }
        let (identifier, isKnown) = try await accessory(for: record, choice: choice)

        // The picker was open: the pairing may have changed meanwhile.
        guard var updated = store.load(), updated.pcID == record.pcID else {
            throw PairingFailureReason.general
        }
        updated.bluetoothIdentifier = identifier
        updated.bluetoothReachedAnotherPC = nil
        updated.bluetoothConfirmed = isKnown
        try store.update(updated)
        try configureChannel(for: updated)
        central.connect(to: identifier)

        let central = central
        try await withTimeout(.seconds(120)) {
            try await central.waitUntilReady(offLimit: .seconds(15))
        }
        // The channel also opens to a PC this iPhone is bonded with from before, whatever its name says
        // here. Only the PC with this pairing's key can answer the Hello.
        do {
            _ = try await withTimeout(Self.helloLimit) {
                try await central.waitForPeerHello()
            }
        } catch is TimeoutError {
            if central.leaveSilentPC() {
                throw BLECentral.Error.wrongPC
            }
        }
    }

    /// The PC's accessory, and whether its name still needs checking: the one this record already has,
    /// else the one the user picks. When the picker closes without a new accessory and the app has one
    /// with the PC's name, that one is the PC (it is never listed again).
    private func accessory(for record: PairedPCRecord, choice: BluetoothChoice) async throws -> (identifier: UUID, isKnown: Bool) {
        let list = store.list()
        let added = accessories.accessories.compactMap(\.bluetoothIdentifier)
        if let identifier = record.bluetoothIdentifier, added.contains(identifier), !list.isUsed(identifier, byOtherThan: record.pcID) {
            let isQuestioned = record.bluetoothReachedAnotherPC == true
            if choice == .confirmed || (choice == .automatic && !isQuestioned) {
                log.info("Using the Bluetooth accessory from before")
                return (identifier, choice == .confirmed || record.bluetoothConfirmed != false)
            }
            central.disconnect()
            try await accessories.remove(bluetoothIdentifier: identifier)
            log.info("Removed the Bluetooth accessory; the user picks another")
        }
        let image = UIImage(systemName: "laptopcomputer") ?? UIImage()
        do {
            let accessory = try await accessories.pickPC(named: record.name, image: image)
            guard let identifier = accessory.bluetoothIdentifier else {
                throw AccessorySetup.Error.missingBluetoothIdentifier
            }
            return (identifier, false)
        } catch AccessorySetup.Error.cancelled {
            let named = accessories.accessories
                .filter { $0.displayName == record.name && $0.bluetoothIdentifier != record.bluetoothIdentifier }
                .compactMap(\.bluetoothIdentifier)
                .filter { !list.isUsed($0, byOtherThan: record.pcID) }
            guard named.count == 1 else {
                throw AccessorySetup.Error.cancelled
            }
            log.info("Picker closed; using the accessory with the PC's name that was already added")
            return (named[0], false)
        }
    }

    private nonisolated static func bluetoothFailure(_ error: any Swift.Error) -> any Swift.Error {
        switch error {
        case is PairingFailureReason, is CancellationError:
            error
        case is TimeoutError, AccessorySetup.Error.cancelled:
            PairingFailureReason.pcNotOnBluetooth
        case BLECentral.Error.bluetoothUnavailable(.bluetoothOff):
            PairingFailureReason.bluetoothOff
        case BLECentral.Error.bluetoothUnavailable(.unauthorized):
            PairingFailureReason.bluetoothDenied
        case BLECentral.Error.wrongPC:
            PairingFailureReason.otherPC
        case BLECentral.Error.pairingLost:
            PairingFailureReason.bluetoothPairingLost
        default:
            PairingFailureReason.general
        }
    }

    private func configureChannel(for record: PairedPCRecord) throws {
        guard let key = try store.bleChannelKey(for: record.pcID) else {
            throw Failure.keyMissing
        }
        let cipher = try AESGCMChannelCipher(key: key, counters: try store.counters(for: record.pcID))
        let store = store
        let pcID = record.pcID
        let log = log
        let isKnown = record.bluetoothConfirmed != false
        central.configure(cipher: cipher, hello: LocalDevice.makeHello(), pcID: record.pcID, pcName: record.name, isKnownPC: isKnown) { counters in
            do {
                try store.saveCounters(counters, for: pcID)
            } catch {
                log.error("Saving BLE counters failed: \(String(describing: error))")
            }
        }
    }
}
#endif
