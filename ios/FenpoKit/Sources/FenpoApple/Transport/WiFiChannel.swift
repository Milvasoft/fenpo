#if os(iOS)
import FenpoCore
import FenpoProtocol
import Foundation

/// The long-lived Wi-Fi control connection (path ④) while Fenpo is in front, or for one job in an
/// extension. Carries what does not fit BLE: file transfer negotiation, camera control, large items.
///
/// Notices by itself when the PC stops answering and closes then. It never connects again by itself:
/// in the app `FenpoServices` does that, in an extension nobody does.
@MainActor
public final class WiFiChannel {
    /// Connection state.
    public enum State: Equatable, Sendable {
        case idle
        case connecting
        case connected
    }

    /// Why waiting for a message ended.
    public enum Error: Swift.Error, Equatable, Sendable {
        /// The connection closed while waiting.
        case closed
    }

    /// Current state.
    public private(set) var state: State = .idle {
        didSet {
            if state != oldValue {
                log.info("Wi-Fi channel \(String(describing: self.state))")
                onStateChange?(state)
            }
        }
    }

    /// The PC this connection leads to; `nil` without one.
    public private(set) var pcID: String?

    /// What the PC agreed to on this connection.
    public private(set) var session: NegotiatedSession?

    /// How this connection goes.
    public private(set) var way = NetworkWay.wifi

    /// Address of the PC's control server on this connection; data and media connections go there too.
    public private(set) var endpoint: Endpoint?

    /// The PC, proved by its certificate, said that it does not know this iPhone any more. Cleared by
    /// the next connection that works and by a new pairing.
    public private(set) var isForgottenByPC = false

    /// What went wrong at each address when the last attempt failed; `nil` before one did and after
    /// one worked.
    public private(set) var lastFailures: [AddressFailure]?

    /// PCs Bonjour sees now, tried next to the known addresses; empty when nothing browses.
    public var foundPCs: () -> [FoundPC] = { [] }

    /// Called for every Envelope that is not a reply someone waits for and not a Ping.
    public var onEnvelope: ((Fenpo_V1_Envelope) -> Void)?

    /// Called when the PC said `Hello` again: it offers something else now, or has another name.
    public var onSessionChange: (() -> Void)?

    /// Called when the state changes.
    public var onStateChange: ((State) -> Void)?

    private let client: DataChannelClient
    private var connection: TLSControlConnection?
    private var sequencer = EnvelopeSequencer()
    private var receiveTask: Task<Void, Never>?
    private var liveness = ChannelLiveness(now: .now)
    private var livenessTask: Task<Void, Never>?
    /// Counts connects and disconnects, so an attempt that was overtaken does not become the connection.
    private var generation = 0
    private var waiters: [UUID: (matches: (Fenpo_V1_Envelope) -> Bool, continuation: CheckedContinuation<Fenpo_V1_Envelope, Swift.Error>)] = [:]
    private let log = FenpoLog("WiFi")

    /// Creates a channel.
    /// - Parameter client: Opens connections with the stored pairing and identity.
    public init(client: DataChannelClient = DataChannelClient()) {
        self.client = client
    }

    /// The client this channel opens connections with.
    public var dataClient: DataChannelClient {
        client
    }

    /// The PC this channel connects to now. Another one than `pcID` when the user changed it meanwhile.
    public var activePCID: String? {
        client.activePCID
    }

    /// Connects when not connected yet. A connection to a PC that is not the active one any more is
    /// closed first.
    public func connectIfNeeded() async throws {
        switch state {
        case .connected:
            guard activePCID != pcID else {
                return
            }
            log.info("Another PC is the active one now")
            disconnect()
            try await connectIfNeeded()
        case .connecting:
            while state == .connecting {
                try await Task.sleep(for: .milliseconds(100))
            }
            if state != .connected {
                throw FenpoActionError.notConnected
            }
        case .idle:
            state = .connecting
            generation += 1
            let attempt = generation
            do {
                let channel = try await client.connect(found: foundPCs())
                let way = await channel.connection.way
                guard attempt == generation, activePCID == channel.pcID else {
                    await channel.connection.cancel()
                    throw FenpoActionError.notConnected
                }
                isForgottenByPC = false
                lastFailures = nil
                pcID = channel.pcID
                connection = channel.connection
                session = channel.session
                self.way = way
                sequencer = channel.sequencer
                endpoint = channel.endpoint
                state = .connected
                startReceiving(channel.connection)
                liveness = ChannelLiveness(now: .now)
                watchLiveness(of: channel.connection)
            } catch {
                guard attempt == generation else {
                    throw FenpoActionError.notConnected
                }
                if error as? DataChannelError == .forgottenByPC {
                    log.error("The PC does not know this iPhone any more")
                    isForgottenByPC = true
                    state = .idle
                    throw FenpoActionError.notConnected
                }
                if case .unreachable(let failures) = error as? DataChannelError {
                    lastFailures = failures
                    state = .idle
                    throw FenpoActionError.notConnected
                }
                state = .idle
                throw error
            }
        }
    }

    /// Closes the connection, or gives up one that is being opened.
    public func disconnect() {
        generation += 1
        lastFailures = nil
        closed()
    }

    /// A new pairing, or another PC is the active one: closes the connection and forgets what the PC before said.
    public func pairingChanged() {
        isForgottenByPC = false
        disconnect()
    }

    /// Asks the PC for a sign of life now, e.g. after the network changed.
    public func checkNow() {
        guard let connection else {
            return
        }
        liveness.probe()
        watchLiveness(of: connection)
    }

    /// Data arrived from the PC on another connection of this session, or it took some: it is there.
    public func noteActivity() {
        liveness.heard(at: .now)
    }

    /// Sends a message.
    /// - Parameters:
    ///   - body: Message to send.
    ///   - replyTo: Id of the request this answers, or 0.
    @discardableResult
    public func send(_ body: Fenpo_V1_Envelope.OneOf_Body, replyTo: UInt64 = 0) async throws -> UInt64 {
        guard let connection, state == .connected else {
            throw FenpoActionError.notConnected
        }
        let envelope = sequencer.envelope(body, replyTo: replyTo)
        try await send(envelope, on: connection)
        return envelope.id
    }

    /// A connection that refuses a message is gone; a message that is too large is not its fault.
    private func send(_ envelope: Fenpo_V1_Envelope, on connection: TLSControlConnection) async throws {
        do {
            try await connection.send(envelope)
        } catch let error as TLSConnectionError {
            lost(connection, reason: String(describing: error))
            throw error
        }
    }

    /// Sends a request and waits for the Envelope that answers it (`reply_to` is its id). The wait
    /// is registered before the request leaves, so a fast answer is not missed.
    /// - Parameters:
    ///   - body: The request.
    ///   - timeout: Longest wait for the answer.
    public func request(_ body: Fenpo_V1_Envelope.OneOf_Body, timeout: Duration = .seconds(15)) async throws -> Fenpo_V1_Envelope {
        guard let connection, state == .connected else {
            throw FenpoActionError.notConnected
        }
        let envelope = sequencer.envelope(body)
        let requestID = envelope.id
        let waiterID = UUID()
        let timer = Task { [weak self] in
            try? await Task.sleep(for: timeout)
            self?.fail(waiter: waiterID, with: TimeoutError(duration: timeout))
        }
        defer {
            timer.cancel()
        }
        return try await withCheckedThrowingContinuation { continuation in
            waiters[waiterID] = ({ $0.replyTo == requestID }, continuation)
            Task {
                do {
                    try await self.send(envelope, on: connection)
                } catch {
                    self.fail(waiter: waiterID, with: error)
                }
            }
        }
    }

    /// Waits for the first incoming Envelope that matches. Register before sending the request.
    /// Cancel the task to stop waiting.
    /// - Parameters:
    ///   - timeout: Longest wait.
    ///   - matches: Which Envelope ends the wait.
    public func next(timeout: Duration, where matches: @escaping (Fenpo_V1_Envelope) -> Bool) async throws -> Fenpo_V1_Envelope {
        let id = UUID()
        let timer = Task { [weak self] in
            try? await Task.sleep(for: timeout)
            self?.fail(waiter: id, with: TimeoutError(duration: timeout))
        }
        defer {
            timer.cancel()
        }
        return try await withTaskCancellationHandler {
            try await withCheckedThrowingContinuation { continuation in
                guard state == .connected else {
                    continuation.resume(throwing: Error.closed)
                    return
                }
                waiters[id] = (matches, continuation)
            }
        } onCancel: {
            Task { @MainActor [weak self] in
                self?.fail(waiter: id, with: CancellationError())
            }
        }
    }

    /// Opens a data or media connection to the same PC.
    public func openStream() async throws -> TLSControlConnection {
        guard let endpoint else {
            throw FenpoActionError.notConnected
        }
        return try await client.openStream(to: endpoint)
    }

    // MARK: - Private

    private func startReceiving(_ connection: TLSControlConnection) {
        receiveTask = Task { [weak self] in
            while !Task.isCancelled {
                do {
                    let envelope = try await connection.receive()
                    guard let self, self.connection === connection else {
                        return
                    }
                    liveness.heard(at: .now)
                    handle(envelope)
                } catch {
                    self?.lost(connection, reason: String(describing: error))
                    return
                }
            }
        }
    }

    private func watchLiveness(of connection: TLSControlConnection) {
        livenessTask?.cancel()
        livenessTask = Task { [weak self] in
            while !Task.isCancelled {
                guard let pause = self?.checkLiveness(of: connection) else {
                    return
                }
                try? await Task.sleep(for: pause)
            }
        }
    }

    /// Does what `liveness` says and returns how long to wait before the next look; `nil` when the
    /// connection is not this channel's any more.
    private func checkLiveness(of connection: TLSControlConnection) -> Duration? {
        guard self.connection === connection else {
            return nil
        }
        switch liveness.next(at: .now) {
        case .wait(let duration):
            return duration
        case .ping:
            var ping = Fenpo_V1_Ping()
            ping.nonce = UInt64.random(in: 1...UInt64.max)
            Task {
                _ = try? await self.send(.ping(ping))
            }
            return ChannelLiveness.answerLimit
        case .close:
            lost(connection, reason: "no answer from the PC")
            return nil
        }
    }

    /// The connection broke. A report about one that was already replaced changes nothing.
    private func lost(_ connection: TLSControlConnection, reason: String) {
        guard self.connection === connection else {
            return
        }
        log.info("Wi-Fi channel closed: \(reason)")
        closed()
    }

    private func handle(_ envelope: Fenpo_V1_Envelope) {
        if let waiter = waiters.first(where: { $0.value.matches(envelope) }) {
            waiters.removeValue(forKey: waiter.key)
            waiter.value.continuation.resume(returning: envelope)
            return
        }
        if case .ping(let ping) = envelope.body {
            var pong = Fenpo_V1_Pong()
            pong.nonce = ping.nonce
            Task {
                _ = try? await self.send(.pong(pong), replyTo: envelope.id)
            }
            return
        }
        if case .pong = envelope.body {
            return
        }
        if case .hello = envelope.body {
            greetedAgain(envelope)
            return
        }
        // A game shakes the controller up to thirty times a second; those would fill the log.
        if case .padRumble = envelope.body {
        } else {
            log.info("Received \(envelope.bodyName) #\(envelope.id) over Wi-Fi")
        }
        onEnvelope?(envelope)
    }

    /// The user turned something on or off on the PC: what both can do changes, the connection goes on.
    private func greetedAgain(_ envelope: Fenpo_V1_Envelope) {
        guard let current = session, let next = try? Handshake.negotiate(local: client.hello, remote: envelope), next.peerDeviceID == current.peerDeviceID else {
            log.error("Ignored another Hello that does not fit this connection")
            return
        }
        log.info("The PC said Hello again")
        session = next
        onSessionChange?()
    }

    private func fail(waiter id: UUID, with error: Swift.Error) {
        waiters.removeValue(forKey: id)?.continuation.resume(throwing: error)
    }

    private func closed() {
        receiveTask?.cancel()
        livenessTask?.cancel()
        if let connection {
            Task {
                await connection.cancel()
            }
        }
        connection = nil
        pcID = nil
        session = nil
        endpoint = nil
        state = .idle
        let pending = waiters
        waiters.removeAll()
        for waiter in pending.values {
            waiter.continuation.resume(throwing: Error.closed)
        }
    }
}
#endif
