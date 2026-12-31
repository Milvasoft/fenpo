#if os(iOS)
@preconcurrency import CoreBluetooth
import FenpoCore
import FenpoProtocol
import Foundation
import UIKit

/// Client of the Fenpo BLE channel (path ③). The phone is the central, the PC the peripheral.
///
/// Uses state restoration and a pending `connect` that never times out, so iOS wakes the app when
/// the PC comes back or sends something (RESEARCH §6). Messages are sealed with a `ChannelCipher`
/// and split with `BLEChunking`. Lives on the main queue, created once at launch.
@MainActor
public final class BLECentral: NSObject {
    /// Channel state as the UI shows it.
    public enum State: Equatable, Sendable {
        /// Bluetooth is off on the phone.
        case bluetoothOff

        /// The user denied Bluetooth access.
        case unauthorized

        /// The device has no usable Bluetooth LE.
        case unsupported

        /// Nothing to connect to yet.
        case idle

        /// Waiting for the PC, connecting or setting up the characteristics.
        case connecting

        /// Notifications from the PC are on; messages can flow.
        case ready
    }

    /// Why a call cannot be served.
    public enum Error: Swift.Error, Equatable, Sendable {
        /// The channel is not ready.
        case notReady

        /// Bluetooth is off, denied or missing.
        case bluetoothUnavailable(State)

        /// The Bluetooth link reached a PC other than the paired one.
        case wrongPC

        /// The Bluetooth pairing was refused or exists on one side only; trying has stopped.
        case pairingLost
    }

    /// Why the channel does not work although the PC may be near.
    public enum Problem: Equatable, Sendable {
        /// The Bluetooth pairing was refused or exists on one side only. Trying has stopped until
        /// `tryAgainIfStopped()` or `connect(to:)`.
        case pairingLost

        /// The PC's messages cannot be decrypted: the two sides have different channel keys.
        case keyLost
    }

    /// How a link showed that it leads to another PC.
    public enum WrongPC: Equatable, Sendable {
        /// The Bluetooth name does not fit the paired PC. The user may know better.
        case name

        /// The `Hello` carries another PC's id.
        case helloID

        /// The link is up, but nobody answered the `Hello`: a PC without this pairing's key cannot read it.
        case silent
    }

    /// Restoration identifier; must stay the same across versions.
    public static let restoreIdentifier = "com.fenpo.central"

    private static let serviceUUID = CBUUID(string: BLEChannelIdentifiers.service)
    private static let rxUUID = CBUUID(string: BLEChannelIdentifiers.rx)
    private static let txUUID = CBUUID(string: BLEChannelIdentifiers.tx)

    /// Current state.
    public private(set) var state: State = .idle {
        didSet {
            guard state != oldValue else {
                return
            }
            log.info("BLE state \(String(describing: self.state))")
            onStateChange?(state)
            notifyChange()
        }
    }

    /// Latest `PcStatus` from the PC on this connection.
    public private(set) var pcStatus: Fenpo_V1_PcStatus? {
        didSet {
            if let pcStatus {
                onStatus?(pcStatus)
            }
            notifyChange()
        }
    }

    /// Called with every `PcStatus` from the PC.
    public var onStatus: ((Fenpo_V1_PcStatus) -> Void)?

    /// What the PC agreed to in its `Hello` on this connection.
    public private(set) var session: NegotiatedSession? {
        didSet {
            notifyChange()
        }
    }

    /// What only the user can repair, if anything. Goes away once the channel works.
    public private(set) var problem: Problem? {
        didSet {
            if problem != oldValue {
                log.info("BLE problem: \(problem.map { String(describing: $0) } ?? "none")")
                onProblemChange?()
            }
        }
    }

    /// Called when `problem` changes.
    public var onProblemChange: (() -> Void)?

    /// Called on every state change.
    public var onStateChange: ((State) -> Void)?

    /// Called after the PC's `Hello` on this connection was accepted.
    public var onHello: (() -> Void)?

    /// Called for every Envelope from the PC that is not handled here (Hello, Ping).
    public var onEnvelope: ((Fenpo_V1_Envelope) -> Void)?

    /// Called when the link turned out to reach another PC; the link is already dropped and
    /// reconnecting has stopped.
    public var onWrongPC: ((WrongPC) -> Void)?

    private var manager: CBCentralManager!
    private var peripheral: CBPeripheral?
    private var targetIdentifier: UUID?
    private var rx: CBCharacteristic?
    private var tx: CBCharacteristic?

    private var cipher: (any ChannelCipher)?
    private var persistCounters: ((BLEChannelCounters) -> Void)?
    private var localHello: Fenpo_V1_Hello?
    /// The paired PC, to tell it apart from another Fenpo PC nearby.
    private var expectedPC: (id: String, name: String, isKnown: Bool)?
    /// Set when the link reached another PC; `waitUntilReady()` stops on it.
    private var reachedWrongPC = false
    /// Trying to connect has stopped because of `Problem.pairingLost`.
    private var isStopped = false
    /// Refused accesses since the channel last worked.
    private var refusals = 0
    private var messageHealth = SealedMessageHealth()
    private var silence = ChannelSilence()
    private var checking: Task<Void, Never>?
    private var sequencer = EnvelopeSequencer()
    private var reassembler = BLEReassembler()
    private var outbox: [[UInt8]] = []
    private var changeWaiters: [CheckedContinuation<Void, Never>] = []
    private var pendingReplies: [UInt64: CheckedContinuation<Fenpo_V1_Envelope, Swift.Error>] = [:]
    /// Rediscovery tries since the link was last ready; sets the wait before the next one.
    private var rediscoveryAttempt = 0
    private var rediscoveryTask: Task<Void, Never>?
    private var watchdog: Task<Void, Never>?
    /// When the link to the PC came up without the Fenpo channel being ready yet.
    private var connectedSince: Date?
    private static let rediscoveryDelays: [Duration] = [.seconds(2), .seconds(4), .seconds(8), .seconds(15), .seconds(30)]
    /// A link that is up for this long without the Fenpo channel gets its service discovered again.
    private static let notReadyLimit: TimeInterval = 10
    /// How long the PC may take for a Pong.
    private static let answerLimit: Duration = .seconds(5)

    private let log = FenpoLog("BLE")

    /// Creates the central manager with state restoration. Create exactly one, at launch.
    override public init() {
        super.init()
        manager = CBCentralManager(delegate: self, queue: nil, options: [
            CBCentralManagerOptionRestoreIdentifierKey: Self.restoreIdentifier,
            CBCentralManagerOptionShowPowerAlertKey: false,
        ])
    }

    /// Sets the key, the `Hello` to send, the paired PC and where counters are saved. Call before `connect(to:)`.
    /// - Parameters:
    ///   - cipher: Channel cipher keyed with the pairing's BLE key.
    ///   - hello: This phone's `Hello`.
    ///   - pcID: The paired PC's id, checked against the `Hello` that comes back.
    ///   - pcName: The paired PC's name, checked against the Bluetooth name before the first bonding.
    ///   - isKnownPC: The accessory is already known to be the paired PC; its name is not checked.
    ///   - persistCounters: Saves counters after every seal and open.
    public func configure(cipher: some ChannelCipher, hello: Fenpo_V1_Hello, pcID: String, pcName: String, isKnownPC: Bool, persistCounters: @escaping (BLEChannelCounters) -> Void) {
        self.cipher = cipher
        self.localHello = hello
        self.expectedPC = (pcID, pcName, isKnownPC)
        self.persistCounters = persistCounters
        // A restored link can become ready before the key is set; its Hello failed then.
        if state == .ready, session == nil {
            log.info("Channel key set on a ready link; sending Hello")
            sendHello()
        }
    }

    /// The channel has its key; `configure` was called and `disconnect()` was not.
    public var isConfigured: Bool {
        cipher != nil
    }

    /// The key for the channel cannot be used any more; only a new pairing brings another.
    public func reportLostKey() {
        problem = .keyLost
    }

    /// Connects to the PC and keeps reconnecting until `disconnect()`.
    /// - Parameter identifier: Bluetooth identifier from AccessorySetupKit.
    public func connect(to identifier: UUID) {
        if let peripheral, peripheral.identifier != identifier {
            // The accessory of another PC, for example one iOS restored.
            drop(peripheral)
        }
        targetIdentifier = identifier
        reachedWrongPC = false
        clearProblem()
        // iOS restored the link and it is up already; `configure` has sent the Hello.
        if state == .ready, peripheral?.identifier == identifier {
            return
        }
        connectTarget()
    }

    /// Tries once more after the pairing was found lost: the user may have repaired it. If not, the
    /// first refusal stops it again.
    private func tryAgainIfStopped() {
        if isStopped {
            log.info("Trying the lost Bluetooth pairing again")
            connectTarget()
        }
    }

    /// Fenpo came to the front, or the user wants the connection now: whatever does not work is tried again.
    public func checkNow() {
        tryAgainIfStopped()
        if state == .idle, targetIdentifier != nil {
            connectTarget()
        }
        checkAnswers()
    }

    /// Asks the PC for a sign of life on an open channel and opens it again when none comes. The PC's
    /// Fenpo may have restarted without this iPhone noticing.
    public func checkAnswers() {
        guard state == .ready, session != nil, checking == nil else {
            return
        }
        checking = Task { [weak self] in
            guard let self else {
                return
            }
            do {
                var ping = Fenpo_V1_Ping()
                ping.nonce = .random(in: 1...UInt64.max)
                let body = Fenpo_V1_Envelope.OneOf_Body.ping(ping)
                _ = try await withTimeout(Self.answerLimit) {
                    try await self.request(body)
                }
            } catch is TimeoutError {
                self.reopen(reason: "no answer to a Ping")
            } catch {
                // The link ended meanwhile and comes back by itself.
            }
            self.checking = nil
        }
    }

    /// The channel to this accessory is up and the PC has answered on it.
    /// - Parameter identifier: Bluetooth identifier from AccessorySetupKit.
    public func isUp(to identifier: UUID) -> Bool {
        state == .ready && session != nil && peripheral?.identifier == identifier
    }

    /// Stops connecting and forgets the PC and its key: nothing is sealed or counted with it any more.
    public func disconnect() {
        targetIdentifier = nil
        if let peripheral {
            drop(peripheral)
        }
        resetLink()
        cipher = nil
        persistCounters = nil
        clearProblem()
        state = manager.state == .poweredOn ? .idle : state
    }

    /// Waits until Bluetooth can be used. To an app that sets up accessories with AccessorySetupKit iOS
    /// reports Bluetooth as off until the first accessory is added, and it takes a moment to correct that.
    /// - Parameter limit: How long to wait before Bluetooth counts as off.
    public func waitUntilAvailable(for limit: Duration) async throws {
        do {
            try await withTimeout(limit) {
                while await self.isUnavailable {
                    try Task.checkCancellation()
                    await self.nextChange()
                }
            }
        } catch is TimeoutError {
            throw Error.bluetoothUnavailable(state)
        }
    }

    private var isUnavailable: Bool {
        state == .bluetoothOff || state == .unauthorized || state == .unsupported
    }

    /// Waits until the channel is ready; fails while Bluetooth is off or not allowed.
    /// Cancel the task to stop waiting.
    /// - Parameter offLimit: How long Bluetooth may look off first, right after an accessory was added.
    public func waitUntilReady(offLimit: Duration = .zero) async throws {
        while state != .ready {
            try Task.checkCancellation()
            if reachedWrongPC {
                throw Error.wrongPC
            }
            if isStopped {
                throw Error.pairingLost
            }
            switch state {
            case .bluetoothOff, .unauthorized, .unsupported:
                guard offLimit > .zero else {
                    throw Error.bluetoothUnavailable(state)
                }
                try await waitUntilAvailable(for: offLimit)
            default:
                await nextChange()
            }
        }
    }

    /// Waits until the PC reports that it is subscribed to ANCS (notification sharing allowed).
    public func waitForNotificationsSubscribed() async throws {
        while pcStatus?.notificationsSubscribed != true {
            try Task.checkCancellation()
            await nextChange()
        }
    }

    /// Waits for the PC's `Hello` on the current connection; fails when another PC answers.
    public func waitForPeerHello() async throws -> NegotiatedSession {
        while true {
            if let session {
                return session
            }
            try Task.checkCancellation()
            if reachedWrongPC {
                throw Error.wrongPC
            }
            if isStopped {
                throw Error.pairingLost
            }
            await nextChange()
        }
    }

    /// Seals, chunks and writes a message to the PC.
    /// - Parameter body: Message to send.
    public func send(_ body: Fenpo_V1_Envelope.OneOf_Body) throws {
        try send(envelope: sequencer.envelope(body))
    }

    /// Sends an answer to a request from the PC.
    /// - Parameters:
    ///   - body: Answer.
    ///   - replyTo: Id of the request.
    public func send(_ body: Fenpo_V1_Envelope.OneOf_Body, replyTo: UInt64) throws {
        try send(envelope: sequencer.envelope(body, replyTo: replyTo))
    }

    /// Sends a request and waits for the Envelope whose `reply_to` matches it.
    /// Cancel the task (for example with `withTimeout`) to stop waiting.
    /// - Parameter body: Request to send.
    public func request(_ body: Fenpo_V1_Envelope.OneOf_Body) async throws -> Fenpo_V1_Envelope {
        let envelope = sequencer.envelope(body)
        let id = envelope.id
        return try await withTaskCancellationHandler {
            try await withCheckedThrowingContinuation { continuation in
                pendingReplies[id] = continuation
                do {
                    try send(envelope: envelope)
                } catch {
                    pendingReplies.removeValue(forKey: id)?.resume(throwing: error)
                }
            }
        } onCancel: {
            Task { @MainActor [weak self] in
                self?.pendingReplies.removeValue(forKey: id)?.resume(throwing: CancellationError())
            }
        }
    }

    // MARK: - Private

    /// Gives up the link to an accessory; what it still says is not for the next one.
    private func drop(_ peripheral: CBPeripheral) {
        manager.cancelPeripheralConnection(peripheral)
        peripheral.delegate = nil
        self.peripheral = nil
        resetLink()
    }

    private func connectTarget() {
        guard manager.state == .poweredOn, let targetIdentifier else {
            return
        }
        if peripheral?.identifier != targetIdentifier {
            peripheral = manager.retrievePeripherals(withIdentifiers: [targetIdentifier]).first
        }
        guard let peripheral else {
            log.error("Peripheral \(targetIdentifier) is not known to the system")
            state = .idle
            return
        }
        peripheral.delegate = self
        isStopped = false
        state = .connecting
        startWatchdog()
        if peripheral.state == .connected {
            connectedSince = .now
            peripheral.discoverServices([Self.serviceUUID])
        } else {
            manager.connect(peripheral, options: nil)
        }
    }

    /// Closes a channel that only looks open and opens it anew, with a new subscription.
    private func reopen(reason: String) {
        guard state == .ready, let peripheral, targetIdentifier != nil else {
            return
        }
        log.info("Opening the Fenpo channel again: \(reason)")
        resetLink()
        state = .connecting
        // `didDisconnectPeripheral` connects again, also when iOS itself keeps the link to the PC.
        manager.cancelPeripheralConnection(peripheral)
    }

    private func resetLink() {
        silence.closed()
        rx = nil
        tx = nil
        outbox.removeAll()
        reassembler = BLEReassembler()
        sequencer = EnvelopeSequencer()
        session = nil
        pcStatus = nil
        let replies = pendingReplies
        pendingReplies.removeAll()
        for reply in replies.values {
            reply.resume(throwing: Error.notReady)
        }
    }

    private func send(envelope: Fenpo_V1_Envelope) throws {
        guard state == .ready, var cipher, let peripheral, let rx else {
            throw Error.notReady
        }
        let sealed = try cipher.seal(try envelope.serializedBytes())
        self.cipher = cipher
        persistCounters?(cipher.counters)
        let length = peripheral.maximumWriteValueLength(for: .withoutResponse)
        outbox += try BLEChunking.chunks(of: sealed, maximumChunkLength: length)
        flush(peripheral: peripheral, characteristic: rx)
    }

    private func flush(peripheral: CBPeripheral, characteristic: CBCharacteristic) {
        while !outbox.isEmpty, peripheral.canSendWriteWithoutResponse {
            peripheral.writeValue(Data(outbox.removeFirst()), for: characteristic, type: .withoutResponse)
        }
    }

    private func receive(chunk: [UInt8]) {
        do {
            guard let message = try reassembler.append(chunk) else {
                return
            }
            guard var cipher else {
                log.error("Dropped a BLE message from the PC: the channel key is not set yet (app \(UIApplication.shared.applicationState.logName))")
                return
            }
            let plaintext: [UInt8]
            do {
                plaintext = try cipher.open(message)
            } catch {
                messageHealth.failed(at: .now)
                checkMessageHealth()
                throw error
            }
            self.cipher = cipher
            persistCounters?(cipher.counters)
            messageHealth.read()
            problem = nil
            handle(try Fenpo_V1_Envelope(serializedBytes: plaintext))
        } catch {
            log.error("Dropped BLE message: \(String(describing: error))")
        }
    }

    private func handle(_ envelope: Fenpo_V1_Envelope) {
        log.info("Received \(envelope.bodyName) #\(envelope.id), app \(UIApplication.shared.applicationState.logName)")
        if case .hello = envelope.body, let localHello {
            do {
                let negotiated = try Handshake.negotiate(local: localHello, remote: envelope)
                if let expectedPC, BluetoothPCCheck.afterHello(peerID: negotiated.peerDeviceID, pairedID: expectedPC.id) == .otherPC {
                    leaveWrongPC(.helloID, reason: "Hello came from another PC \(LogRedactor.mark(negotiated.peerName))")
                    return
                }
                session = negotiated
                silence.answered()
                log.info("BLE Hello from \(LogRedactor.mark(negotiated.peerName))")
                onHello?()
            } catch {
                log.error("BLE handshake failed: \(String(describing: error))")
            }
            return
        }
        if envelope.replyTo != 0, let reply = pendingReplies.removeValue(forKey: envelope.replyTo) {
            reply.resume(returning: envelope)
            return
        }
        if case .pcStatus(let status) = envelope.body {
            log.info("PcStatus: notifications \(status.notificationsSubscribed), messages \(status.messagesAvailable)")
            pcStatus = status
            return
        }
        if let reply = Handshake.automaticReply(to: envelope, sequencer: &sequencer) {
            try? send(envelope: reply)
            return
        }
        onEnvelope?(envelope)
    }

    /// Discovers the Fenpo service again on a link that is up: after the PC re-added it (Fenpo
    /// restarted on the PC keeps the Bluetooth link and only replaces its service) or when it was
    /// missing. Waits longer after each try; works in the background with bluetooth-central.
    private func rediscover(after delay: Duration, reason: String) {
        rediscoveryTask?.cancel()
        rediscoveryTask = Task { [weak self] in
            try? await Task.sleep(for: delay)
            guard let self, !Task.isCancelled else {
                return
            }
            rediscoveryTask = nil
            guard let peripheral, peripheral.state == .connected, state != .ready, !isStopped else {
                return
            }
            log.info("Rediscovering the Fenpo service (\(reason))")
            peripheral.discoverServices([Self.serviceUUID])
        }
    }

    private func retryDiscovery(reason: String) {
        let delays = Self.rediscoveryDelays
        let delay = delays[min(rediscoveryAttempt, delays.count - 1)]
        rediscoveryAttempt += 1
        rediscover(after: delay, reason: reason)
    }

    private func clearProblem() {
        isStopped = false
        refusals = 0
        messageHealth = SealedMessageHealth()
        problem = nil
    }

    private func checkMessageHealth() {
        if problem == nil, messageHealth.isKeyLost(at: .now) {
            problem = .keyLost
        }
    }

    /// Looks at an error of the link and stops trying when only the user can repair its cause.
    /// - Returns: Whether trying has stopped.
    private func stops(on error: (any Swift.Error)?) -> Bool {
        guard let error = error as NSError? else {
            return false
        }
        let fault = BluetoothFault(domain: error.domain, code: error.code)
        guard fault != .other else {
            return false
        }
        refusals += 1
        guard fault.stopsRetrying(inARow: refusals, isKnownPC: expectedPC?.isKnown ?? true) else {
            return false
        }
        log.error("The Bluetooth pairing does not work any more: \(String(describing: error)); stopped trying")
        isStopped = true
        rediscoveryTask?.cancel()
        rediscoveryTask = nil
        connectedSince = nil
        if let peripheral {
            manager.cancelPeripheralConnection(peripheral)
        }
        resetLink()
        state = manager.state == .poweredOn ? .idle : state
        problem = .pairingLost
        notifyChange()
        return true
    }

    /// Checks every few seconds that a connected link has a ready Fenpo channel.
    private func startWatchdog() {
        guard watchdog == nil else {
            return
        }
        watchdog = Task { [weak self] in
            while !Task.isCancelled {
                try? await Task.sleep(for: .seconds(5))
                guard let self else {
                    return
                }
                guard let peripheral, peripheral.state == .connected, targetIdentifier != nil, !isStopped else {
                    connectedSince = nil
                    continue
                }
                if state == .ready, tx?.isNotifying == true {
                    checkMessageHealth()
                    if problem == nil, silence.shouldReopen(at: .now) {
                        reopen(reason: "no answer to the Hello")
                    }
                    connectedSince = nil
                    continue
                }
                let since = connectedSince ?? .now
                connectedSince = since
                if Date().timeIntervalSince(since) > Self.notReadyLimit, rediscoveryTask == nil {
                    log.info("Link up for \(Int(Self.notReadyLimit)) s without the Fenpo channel")
                    connectedSince = .now
                    retryDiscovery(reason: "watchdog")
                }
            }
        }
    }

    /// Whether this peripheral may be another PC. Checked before the first access to the encrypted
    /// characteristics, so iOS does not ask to pair with another PC before the user has decided.
    private func mayBeAnotherPC(_ peripheral: CBPeripheral) -> Bool {
        guard let expectedPC, expectedPC.id != TestPeripheral.pcID else {
            return false
        }
        return BluetoothPCCheck.beforeBonding(bluetoothName: peripheral.name, pairedName: expectedPC.name, isKnownPC: expectedPC.isKnown) == .otherPC
    }

    /// Drops a link that reached another Fenpo PC and stops reconnecting to it.
    private func leaveWrongPC(_ wrongPC: WrongPC, reason: String) {
        log.error("Left the Bluetooth link: \(reason); expected \(LogRedactor.mark(self.expectedPC?.name))")
        reachedWrongPC = true
        disconnect()
        notifyChange()
        onWrongPC?(wrongPC)
    }

    /// Drops a link on which the `Hello` stayed without an answer. Does nothing when it was answered after all.
    /// - Returns: Whether the link was dropped.
    public func leaveSilentPC() -> Bool {
        guard session == nil else {
            return false
        }
        leaveWrongPC(.silent, reason: "no answer to the Hello")
        return true
    }

    private func becameReady() {
        rediscoveryAttempt = 0
        rediscoveryTask?.cancel()
        rediscoveryTask = nil
        connectedSince = nil
        // The PC's encrypted characteristic answered: the Bluetooth pairing works.
        refusals = 0
        if problem == .pairingLost {
            problem = nil
        }
        state = .ready
        silence.opened(at: .now)
        sendHello()
    }

    private func sendHello() {
        guard let localHello else {
            log.error("No Hello to send yet")
            return
        }
        do {
            try send(.hello(localHello))
        } catch {
            log.error("Sending Hello failed: \(String(describing: error))")
        }
    }

    private func nextChange() async {
        await withTaskCancellationHandler {
            await withCheckedContinuation { continuation in
                changeWaiters.append(continuation)
            }
        } onCancel: {
            Task { @MainActor [weak self] in
                self?.notifyChange()
            }
        }
    }

    private func notifyChange() {
        let waiters = changeWaiters
        changeWaiters.removeAll()
        for waiter in waiters {
            waiter.resume()
        }
    }
}

extension CBPeripheralState {
    /// Short name for logs.
    var logName: String {
        switch self {
        case .disconnected:
            "disconnected"
        case .connecting:
            "connecting"
        case .connected:
            "connected"
        case .disconnecting:
            "disconnecting"
        @unknown default:
            "unknown"
        }
    }
}

extension BLECentral: @preconcurrency CBCentralManagerDelegate {
    public func centralManagerDidUpdateState(_ central: CBCentralManager) {
        switch central.state {
        case .poweredOn:
            if state == .bluetoothOff || state == .unauthorized || state == .unsupported {
                state = .idle
            }
            connectTarget()
        case .poweredOff, .resetting:
            resetLink()
            state = .bluetoothOff
        case .unauthorized:
            state = .unauthorized
        case .unsupported:
            state = .unsupported
        default:
            break
        }
    }

    public func centralManager(_ central: CBCentralManager, willRestoreState dict: [String: Any]) {
        let restored = dict[CBCentralManagerRestoredStatePeripheralsKey] as? [CBPeripheral] ?? []
        let details = restored.map { peripheral in
            let notifying = peripheral.services?.first { $0.uuid == Self.serviceUUID }?.characteristics?.first { $0.uuid == Self.txUUID }?.isNotifying
            return "\(peripheral.state.logName), tx \(notifying.map { $0 ? "notifying" : "not notifying" } ?? "not discovered")"
        }
        log.info("Restoring \(restored.count) peripheral(s): \(details.joined(separator: "; ")); app \(UIApplication.shared.applicationState.logName)")
        // Fenpo may have started to connect already: then only that accessory counts.
        if let first = restored.first(where: { targetIdentifier == nil || $0.identifier == targetIdentifier }) {
            peripheral = first
            first.delegate = self
            targetIdentifier = first.identifier
        }
    }

    public func centralManager(_ central: CBCentralManager, didConnect peripheral: CBPeripheral) {
        log.info("Connected to \(peripheral.identifier)")
        guard peripheral.identifier == targetIdentifier else {
            return
        }
        connectedSince = .now
        startWatchdog()
        peripheral.discoverServices([Self.serviceUUID])
    }

    public func centralManager(_ central: CBCentralManager, didFailToConnect peripheral: CBPeripheral, error: (any Swift.Error)?) {
        log.error("Connect failed: \(String(describing: error))")
        if peripheral.identifier == targetIdentifier, stops(on: error) {
            return
        }
        reconnect(peripheral)
    }

    public func centralManager(_ central: CBCentralManager, didDisconnectPeripheral peripheral: CBPeripheral, error: (any Swift.Error)?) {
        log.info("Disconnected: \(String(describing: error))")
        if peripheral.identifier == targetIdentifier, stops(on: error) {
            return
        }
        reconnect(peripheral)
    }

    private func reconnect(_ peripheral: CBPeripheral) {
        // The end of the link to the PC used before says nothing about this one.
        guard self.peripheral == nil || self.peripheral?.identifier == peripheral.identifier else {
            return
        }
        resetLink()
        guard peripheral.identifier == targetIdentifier, manager.state == .poweredOn, !isStopped else {
            return
        }
        state = .connecting
        // A pending connect never times out; iOS completes it whenever the PC is in range again.
        manager.connect(peripheral, options: nil)
    }
}

extension BLECentral: @preconcurrency CBPeripheralDelegate {
    /// The PC changed its GATT services without dropping the link, e.g. Fenpo restarted on the PC.
    public func peripheral(_ peripheral: CBPeripheral, didModifyServices invalidatedServices: [CBService]) {
        guard invalidatedServices.contains(where: { $0.uuid == Self.serviceUUID }) else {
            return
        }
        log.info("Fenpo service changed on the PC; rediscovering")
        resetLink()
        state = .connecting
        connectedSince = .now
        rediscoveryAttempt = 0
        peripheral.discoverServices([Self.serviceUUID])
    }

    public func peripheral(_ peripheral: CBPeripheral, didDiscoverServices error: (any Swift.Error)?) {
        guard let service = peripheral.services?.first(where: { $0.uuid == Self.serviceUUID }) else {
            // The PC may be between removing and re-adding its service: try again shortly.
            log.error("Fenpo service missing: \(String(describing: error)); trying again")
            retryDiscovery(reason: "service missing")
            return
        }
        log.info("Fenpo service found")
        peripheral.discoverCharacteristics([Self.rxUUID, Self.txUUID], for: service)
    }

    public func peripheral(_ peripheral: CBPeripheral, didDiscoverCharacteristicsFor service: CBService, error: (any Swift.Error)?) {
        rx = service.characteristics?.first { $0.uuid == Self.rxUUID }
        tx = service.characteristics?.first { $0.uuid == Self.txUUID }
        guard let tx, rx != nil else {
            log.error("Fenpo characteristics missing: \(String(describing: error)); trying again")
            retryDiscovery(reason: "characteristics missing")
            return
        }
        if mayBeAnotherPC(peripheral) {
            leaveWrongPC(.name, reason: "Bluetooth name \(LogRedactor.mark(peripheral.name)) does not fit the paired PC")
            return
        }
        if tx.isNotifying {
            // A link restored by iOS keeps its subscription; no new callback comes for it.
            log.info("Already subscribed to tx; sending Hello")
            becameReady()
            return
        }
        // tx requires encryption: the first subscription makes iOS pair (bond) with the PC.
        peripheral.setNotifyValue(true, for: tx)
    }

    public func peripheral(_ peripheral: CBPeripheral, didUpdateNotificationStateFor characteristic: CBCharacteristic, error: (any Swift.Error)?) {
        guard characteristic.uuid == Self.txUUID else {
            return
        }
        if let error {
            if stops(on: error) {
                return
            }
            log.error("Subscribing to tx failed: \(String(describing: error)); trying again")
            retryDiscovery(reason: "subscribe failed")
            return
        }
        if characteristic.isNotifying, state != .ready {
            log.info("Subscribed to tx; sending Hello")
            becameReady()
        }
    }

    public func peripheral(_ peripheral: CBPeripheral, didUpdateValueFor characteristic: CBCharacteristic, error: (any Swift.Error)?) {
        guard characteristic.uuid == Self.txUUID, let value = characteristic.value else {
            return
        }
        receive(chunk: Array(value))
    }

    public func peripheralIsReady(toSendWriteWithoutResponse peripheral: CBPeripheral) {
        if let rx {
            flush(peripheral: peripheral, characteristic: rx)
        }
    }
}
#endif
