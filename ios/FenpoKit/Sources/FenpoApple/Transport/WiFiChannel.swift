#if os(iOS)
import FenpoCore
import FenpoProtocol
import Foundation

/// The long-lived Wi-Fi control connection (path ④) while Fenpo is in front, or for one job in an
/// extension. Carries what does not fit BLE: file transfer negotiation, camera control, large items.
///
/// Notices by itself when the PC stops answering. With a PC that knows sessions that go on
/// (protocol/README.md, "A session that goes on") the channel stays `connected` while its connection is
/// replaced or missing, for up to `ResumableSession.patience`, and looks for a new one itself. Once it is
/// `idle` it does not connect again by itself: in the app `FenpoServices` does that, in an extension nobody does.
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

    /// Called when the connection of a session that goes on is missing (`true`) and when that is over.
    var onWaiting: ((Bool) -> Void)?

    /// Called when the session goes on over another connection.
    var onRenewed: (() -> Void)?

    /// Sends a message over Bluetooth while the connection is missing; returns whether it could.
    var sendElsewhere: (Fenpo_V1_Envelope.OneOf_Body) -> Bool = { _ in false }

    private let client: DataChannelClient
    private var connection: TLSControlConnection?
    /// The books of the session; new for every session, the same over all its connections.
    private var books = ResumableSession(id: "")
    /// Looks for another connection for the session.
    private var renewing: Task<Void, Never>?
    /// Ends the session when none came in time.
    private var waiting: Task<Void, Never>?
    /// The PC said something on this connection since the network last changed.
    private var hasAnswered = false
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

    /// The session goes on when its connection breaks.
    public var goesOn: Bool {
        state == .connected && books.goesOn
    }

    /// The session has no connection right now and waits for another one.
    public var isWaiting: Bool {
        state == .connected && connection == nil
    }

    /// Connects when not connected yet; a session that waits for another connection counts as connected. A
    /// connection to a PC that is not the active one any more is closed first.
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
                let opened = try await client.open(found: foundPCs())
                guard attempt == generation else {
                    await opened.connection.cancel()
                    throw FenpoActionError.notConnected
                }
                var books = ResumableSession(id: UUID().uuidString)
                let channel = try await client.greet(on: opened.connection, record: opened.record, hello: books.greeting(client.hello))
                guard attempt == generation, activePCID == channel.pcID else {
                    await channel.connection.cancel()
                    throw FenpoActionError.notConnected
                }
                isForgottenByPC = false
                lastFailures = nil
                pcID = channel.pcID
                self.books = books
                use(channel)
                state = .connected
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

    /// Closes the connection on purpose, or gives up one that is being opened. A PC that would wait for the
    /// session to go on is told that it does not.
    /// - Returns: Ends once the PC was told; `nil` when there is nothing to tell.
    @discardableResult
    public func disconnect() -> Task<Void, Never>? {
        generation += 1
        lastFailures = nil
        guard goesOn, let connection else {
            closed()
            return nil
        }
        let goodbye = books.envelope(.sessionEnd(Fenpo_V1_SessionEnd()), at: .now)
        // Its reader stays: cancelling it would close the connection before the goodbye is out.
        receiveTask = nil
        self.connection = nil
        closed()
        return Task {
            _ = try? await withTimeout(.seconds(1)) {
                try await connection.send(goodbye)
            }
            await connection.cancel()
        }
    }

    /// A new pairing, or another PC is the active one: closes the connection and forgets what the PC before said.
    public func pairingChanged() {
        isForgottenByPC = false
        disconnect()
    }

    /// Asks the PC for a sign of life now, e.g. when Fenpo comes to the front.
    public func checkNow() {
        guard let connection else {
            tryAgain()
            return
        }
        liveness.probe()
        watchLiveness(of: connection)
    }

    /// The network changed: a session that goes on moves to a connection over the new way while the old one
    /// may still work, any other is only checked.
    public func networkChanged() {
        guard goesOn else {
            checkNow()
            return
        }
        hasAnswered = false
        if let connection {
            liveness.probeUrgently()
            watchLiveness(of: connection)
        }
        renew()
    }

    /// Something says that the PC may be reachable now: a session that waits tries at once.
    public func tryAgain() {
        if isWaiting {
            renew()
        }
    }

    /// Data arrived from the PC on another connection of this session, or it took some: it is there.
    public func noteActivity() {
        liveness.movedElsewhere(at: .now)
    }

    /// Sends a message. While the session waits for a connection it goes over Bluetooth if it can, else it
    /// leaves with the next connection, or not at all when it is worth nothing then (`isWorthKeeping`).
    /// - Parameters:
    ///   - body: Message to send.
    ///   - replyTo: Id of the request this answers, or 0.
    @discardableResult
    public func send(_ body: Fenpo_V1_Envelope.OneOf_Body, replyTo: UInt64 = 0) async throws -> UInt64 {
        guard state == .connected else {
            throw FenpoActionError.notConnected
        }
        guard let connection else {
            if replyTo == 0, body.mayGoOverBluetooth, sendElsewhere(body) {
                return 0
            }
            let envelope = books.envelope(body, replyTo: replyTo, at: .now)
            _ = try EnvelopeFraming.frame(try envelope.serializedBytes())
            return envelope.id
        }
        var id: UInt64 = 0
        do {
            // The id is made and the message handed over in one go: ids have to arrive in their order.
            try await withCheckedThrowingContinuation { (continuation: CheckedContinuation<Void, Swift.Error>) in
                let envelope = books.envelope(body, replyTo: replyTo, at: .now)
                id = envelope.id
                do {
                    try connection.post(envelope) { error in
                        if let error {
                            continuation.resume(throwing: error)
                        } else {
                            continuation.resume()
                        }
                    }
                } catch {
                    continuation.resume(throwing: error)
                }
            }
        } catch let error as TLSConnectionError {
            // A connection that refuses a message is gone; a message that is too large is not its fault.
            lost(connection, reason: String(describing: error))
            guard goesOn, books.keeps(id) else {
                throw error
            }
        }
        askWhatArrived()
        return id
    }

    /// Sends a request and waits for the Envelope that answers it (`reply_to` is its id). The wait
    /// is registered before the request leaves, so a fast answer is not missed.
    /// - Parameters:
    ///   - body: The request.
    ///   - timeout: Longest wait for the answer.
    public func request(_ body: Fenpo_V1_Envelope.OneOf_Body, timeout: Duration = .seconds(15)) async throws -> Fenpo_V1_Envelope {
        guard state == .connected else {
            throw FenpoActionError.notConnected
        }
        let waiterID = UUID()
        let timer = Task { [weak self] in
            try? await Task.sleep(for: timeout)
            self?.fail(waiter: waiterID, with: TimeoutError(duration: timeout))
        }
        defer {
            timer.cancel()
        }
        return try await withCheckedThrowingContinuation { continuation in
            let envelope = books.envelope(body, at: .now)
            let requestID = envelope.id
            waiters[waiterID] = ({ $0.replyTo == requestID }, continuation)
            guard let connection else {
                // It leaves with the next connection of the session, and the wait goes on over it.
                return
            }
            do {
                try connection.post(envelope) { [weak self] error in
                    guard let error else {
                        return
                    }
                    Task { @MainActor [weak self] in
                        self?.lost(connection, reason: String(describing: error))
                    }
                }
            } catch {
                fail(waiter: waiterID, with: error)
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

    /// Opens a data or media connection to the same PC, once the session has its own connection.
    public func openStream() async throws -> TLSControlConnection {
        while isWaiting {
            try await Task.sleep(for: .milliseconds(50))
        }
        guard let endpoint else {
            throw FenpoActionError.notConnected
        }
        return try await client.openStream(to: endpoint)
    }

    /// A data or media connection goes another way than the session does now: the network changed, and the old
    /// way may be gone without the connection noticing.
    /// - Parameter stream: One from `openStream()`.
    func leaves(behind stream: TLSControlConnection) async -> Bool {
        guard let connection, let way = await connection.localAddress else {
            return false
        }
        return await stream.localAddress != way
    }

    // MARK: - Private

    /// The connection of the session from now on.
    private func use(_ channel: DataChannel) {
        connection = channel.connection
        session = channel.session
        way = channel.way
        endpoint = channel.endpoint
        books.agreed(goesOn: channel.session.supports(.sessionResume))
        hasAnswered = true
        startReceiving(channel.connection)
        liveness = ChannelLiveness(now: .now)
        watchLiveness(of: channel.connection)
    }

    private func startReceiving(_ connection: TLSControlConnection) {
        receiveTask = Task { [weak self] in
            while !Task.isCancelled {
                do {
                    let envelope = try await connection.receive()
                    guard let self, self.connection === connection else {
                        return
                    }
                    liveness.heard(at: .now)
                    hasAnswered = true
                    guard books.take(envelope) else {
                        // The PC sent it again, but it had arrived.
                        continue
                    }
                    handle(envelope)
                    askWhatArrived()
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
            post(.ping(ping), on: connection)
            return liveness.answerTime
        case .close:
            lost(connection, reason: "no answer from the PC")
            return nil
        }
    }

    /// Sends a message whose loss is noticed by itself.
    private func post(_ body: Fenpo_V1_Envelope.OneOf_Body, replyTo: UInt64 = 0, on connection: TLSControlConnection) {
        post(books.envelope(body, replyTo: replyTo, at: .now), on: connection)
    }

    private func post(_ envelope: Fenpo_V1_Envelope, on connection: TLSControlConnection) {
        do {
            try connection.post(envelope) { [weak self] error in
                guard let error else {
                    return
                }
                Task { @MainActor [weak self] in
                    self?.lost(connection, reason: String(describing: error))
                }
            }
        } catch {
            log.error("Not sent: \(String(describing: error))")
        }
    }

    /// A busy connection has no silence that a Ping would break, but each side has to hear what arrived.
    private func askWhatArrived() {
        if let connection, books.wantsPing() {
            var ping = Fenpo_V1_Ping()
            ping.nonce = UInt64.random(in: 1...UInt64.max)
            post(.ping(ping), on: connection)
        }
    }

    /// The connection broke. A report about one that was already replaced changes nothing.
    private func lost(_ connection: TLSControlConnection, reason: String) {
        guard self.connection === connection else {
            return
        }
        guard goesOn else {
            log.info("Wi-Fi channel closed: \(reason)")
            closed()
            return
        }
        log.info("Connection lost, the session waits for another: \(reason)")
        leaveConnection()
        startWait()
        if renewing == nil {
            renew()
        }
    }

    // MARK: - A session that goes on

    /// The session waits for a connection, but not forever: the PC does not either.
    private func startWait() {
        guard waiting == nil else {
            return
        }
        waiting = Task { [weak self] in
            try? await Task.sleep(for: ResumableSession.patience)
            guard let self, !Task.isCancelled else {
                return
            }
            log.info("Wi-Fi channel closed: no other connection in time")
            closed()
        }
        onWaiting?(true)
    }

    private func endWait() {
        guard let waiting else {
            return
        }
        waiting.cancel()
        self.waiting = nil
        onWaiting?(false)
    }

    /// Tries every way to the PC at once: until one works while there is no connection, once while there still is.
    private func renew() {
        renewing?.cancel()
        renewing = Task { [weak self] in
            while !Task.isCancelled {
                guard let self, self.goesOn else {
                    return
                }
                await renewOnce()
                guard !Task.isCancelled else {
                    return
                }
                guard isWaiting else {
                    break
                }
                try? await Task.sleep(for: .milliseconds(300))
            }
            if !Task.isCancelled {
                self?.renewing = nil
            }
        }
    }

    private func renewOnce() async {
        let opened: (connection: TLSControlConnection, record: PairedPCRecord)
        do {
            opened = try await client.open(found: foundPCs())
        } catch {
            log.info("No other connection yet: \(String(describing: error))")
            return
        }
        let isSameWay: Bool
        if let connection {
            let current = await connection.localAddress
            isSameWay = await opened.connection.localAddress == current
        } else {
            isSameWay = false
        }
        guard !Task.isCancelled, goesOn, opened.record.pcID == pcID, activePCID == pcID, connection == nil || !isSameWay || !hasAnswered else {
            // Overtaken, or the old connection goes the same way and works.
            await opened.connection.cancel()
            return
        }
        // From this Hello on nothing counts that still comes on the old connection; the PC sends it again.
        let hello = books.greeting(client.hello)
        leaveConnection()
        startWait()
        do {
            let channel = try await client.greet(on: opened.connection, record: opened.record, hello: hello)
            guard !Task.isCancelled, goesOn, channel.pcID == pcID, channel.session.peerDeviceID == session?.peerDeviceID else {
                await channel.connection.cancel()
                return
            }
            goOn(over: channel)
        } catch {
            if error as? DataChannelError == .forgottenByPC, !Task.isCancelled {
                log.error("The PC does not know this iPhone any more")
                isForgottenByPC = true
                closed()
            }
        }
    }

    private func goOn(over channel: DataChannel) {
        guard channel.resumed, channel.session.supports(.sessionResume) else {
            // The PC started again, for example: whatever ran is over, and everything begins as with a new session.
            log.info("The PC does not know the session any more; it starts over")
            var fresh = books
            fresh.startOver()
            closed()
            books = fresh
            pcID = channel.pcID
            use(channel)
            state = .connected
            return
        }
        let hasChanged = channel.session != session
        use(channel)
        let missed = books.resume(after: channel.received, at: .now)
        for envelope in missed {
            post(envelope, on: channel.connection)
        }
        endWait()
        log.info("The session goes on over \(channel.way.rawValue), \(missed.count) message(s) sent again\(hasChanged ? ", the PC offers something else" : "")")
        // The way may be another one too, which Home shows.
        onSessionChange?()
        onRenewed?()
    }

    /// Nothing goes over this connection any more.
    private func leaveConnection() {
        receiveTask?.cancel()
        receiveTask = nil
        livenessTask?.cancel()
        livenessTask = nil
        if let connection {
            Task {
                await connection.cancel()
            }
        }
        connection = nil
    }

    // MARK: - Messages

    private func handle(_ envelope: Fenpo_V1_Envelope) {
        if let waiter = waiters.first(where: { $0.value.matches(envelope) }) {
            waiters.removeValue(forKey: waiter.key)
            waiter.value.continuation.resume(returning: envelope)
            return
        }
        if case .ping(let ping) = envelope.body {
            var pong = Fenpo_V1_Pong()
            pong.nonce = ping.nonce
            if let connection {
                post(.pong(pong), replyTo: envelope.id, on: connection)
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
        if case .sessionEnd = envelope.body {
            log.info("Wi-Fi channel closed: the PC left on purpose")
            closed()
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
        books.agreed(goesOn: next.supports(.sessionResume))
        onSessionChange?()
    }

    private func fail(waiter id: UUID, with error: Swift.Error) {
        waiters.removeValue(forKey: id)?.continuation.resume(throwing: error)
    }

    private func closed() {
        leaveConnection()
        renewing?.cancel()
        renewing = nil
        books = ResumableSession(id: "")
        pcID = nil
        session = nil
        endpoint = nil
        state = .idle
        endWait()
        let pending = waiters
        waiters.removeAll()
        for waiter in pending.values {
            waiter.continuation.resume(throwing: Error.closed)
        }
    }
}
#endif
