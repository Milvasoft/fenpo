import FenpoProtocol

/// The books of a session that goes on over several connections (protocol/README.md, "A session that goes
/// on"): the ids that count on, what arrived, and copies of what the PC has not confirmed yet. Told the time,
/// so it can be tested without waiting. With a PC that does not know this it only counts the ids.
public struct ResumableSession: Sendable {
    /// Most messages kept.
    public static let maxKept = 512

    /// Most bytes kept.
    public static let maxKeptBytes = 8 * 1024 * 1024

    /// A message older than this is not sent again: what the user wanted then may be wrong now.
    public static let resendWithin: Duration = .seconds(15)

    /// How long each side waits for the other after a connection broke.
    public static let patience: Duration = .seconds(12)

    /// Without a Ping of its own a busy connection would never say what arrived, and what is kept would grow
    /// to its limit.
    private static let askAfterMessages = 64
    private static let askAfterBytes = 1024 * 1024
    private static let tellAfterMessages: UInt64 = 128

    private struct Kept: Sendable {
        let envelope: Fenpo_V1_Envelope
        let size: Int
        let sentAt: ContinuousClock.Instant
    }

    /// Names the session in every `Hello` of it.
    public let id: String

    /// The highest id that arrived, `Hello` not counted.
    public private(set) var received: UInt64 = 0

    /// The PC knows sessions that go on.
    public private(set) var goesOn = false

    private var sequencer = EnvelopeSequencer()
    private var kept: [Kept] = []
    private var keptBytes = 0
    /// Since the PC was last asked what arrived there, and told what arrived here.
    private var unasked = (messages: 0, bytes: 0)
    private var told: UInt64 = 0

    /// Starts the books of a new session.
    /// - Parameter id: A random one.
    public init(id: String) {
        self.id = id
    }

    /// Messages the PC has not confirmed.
    public var keptCount: Int {
        kept.count
    }

    /// The PC answered `Hello`.
    /// - Parameter goesOn: Both sides have `CAPABILITY_SESSION_RESUME`.
    public mutating func agreed(goesOn: Bool) {
        self.goesOn = goesOn
        if !goesOn {
            forgetKept()
        }
    }

    // MARK: - Sending

    /// The `Hello` that starts this session, or goes on with it on another connection.
    /// - Parameter hello: What this phone says.
    public mutating func greeting(_ hello: Fenpo_V1_Hello) -> Fenpo_V1_Envelope {
        var hello = hello
        hello.sessionID = id
        hello.received = received
        told = received
        return sequencer.envelope(.hello(hello))
    }

    /// Wraps a message and keeps a copy if it is worth sending again.
    /// - Parameters:
    ///   - body: Message to send.
    ///   - replyTo: Id of the request this answers, or 0.
    ///   - now: Current time.
    public mutating func envelope(_ body: Fenpo_V1_Envelope.OneOf_Body, replyTo: UInt64 = 0, at now: ContinuousClock.Instant) -> Fenpo_V1_Envelope {
        let envelope = sequencer.envelope(withReceived(body), replyTo: replyTo)
        guard goesOn, body.isWorthKeeping, let bytes: [UInt8] = try? envelope.serializedBytes(), bytes.count <= EnvelopeFraming.maxFrameLength else {
            // One that is too large for any connection must not come up again and again.
            return envelope
        }
        kept.append(Kept(envelope: envelope, size: bytes.count, sentAt: now))
        keptBytes += bytes.count
        unasked.messages += 1
        unasked.bytes += bytes.count
        while kept.count > Self.maxKept || keptBytes > Self.maxKeptBytes {
            keptBytes -= kept.removeFirst().size
        }
        return envelope
    }

    /// A copy of this message is kept: it goes out again if it got lost.
    /// - Parameter id: Its id.
    public func keeps(_ id: UInt64) -> Bool {
        // The newest are asked for.
        kept.last { $0.envelope.id <= id }?.envelope.id == id
    }

    /// It is time for a Ping, whose answer says what arrived. True once, then not before more was sent or arrived.
    public mutating func wantsPing() -> Bool {
        guard goesOn, unasked.messages >= Self.askAfterMessages || unasked.bytes >= Self.askAfterBytes || received - told >= Self.tellAfterMessages else {
            return false
        }
        unasked = (0, 0)
        told = received
        return true
    }

    private mutating func withReceived(_ body: Fenpo_V1_Envelope.OneOf_Body) -> Fenpo_V1_Envelope.OneOf_Body {
        guard goesOn else {
            return body
        }
        switch body {
        case .ping(var ping):
            ping.received = received
            told = received
            return .ping(ping)
        case .pong(var pong):
            pong.received = received
            told = received
            return .pong(pong)
        default:
            return body
        }
    }

    // MARK: - Receiving

    /// Notes a message from the PC.
    /// - Returns: Whether it is new; one that arrived before is ignored.
    public mutating func take(_ envelope: Fenpo_V1_Envelope) -> Bool {
        guard goesOn else {
            return true
        }
        if case .hello = envelope.body {
            return true
        }
        guard envelope.id > received else {
            return false
        }
        received = envelope.id
        switch envelope.body {
        case .ping(let ping):
            confirm(upTo: ping.received)
        case .pong(let pong):
            confirm(upTo: pong.received)
        default:
            break
        }
        return true
    }

    // MARK: - Going on

    /// The PC goes on with this session on a new connection.
    /// - Parameters:
    ///   - peerReceived: The highest id it has.
    ///   - now: Current time.
    /// - Returns: What to send again, in order.
    public mutating func resume(after peerReceived: UInt64, at now: ContinuousClock.Instant) -> [Fenpo_V1_Envelope] {
        confirm(upTo: peerReceived)
        kept.removeAll { $0.sentAt.duration(to: now) > Self.resendWithin }
        keptBytes = kept.reduce(0) { $0 + $1.size }
        return kept.map(\.envelope)
    }

    /// The PC does not know this session any more: it starts over under the same id.
    public mutating func startOver() {
        received = 0
        told = 0
        forgetKept()
    }

    private mutating func confirm(upTo id: UInt64) {
        guard let first = kept.first, first.envelope.id <= id else {
            return
        }
        let arrived = kept.prefix { $0.envelope.id <= id }
        keptBytes -= arrived.reduce(0) { $0 + $1.size }
        kept.removeFirst(arrived.count)
    }

    private mutating func forgetKept() {
        kept = []
        keptBytes = 0
        unasked = (0, 0)
    }
}

extension Fenpo_V1_Envelope.OneOf_Body {
    /// It still means the same a few seconds later. Input does not, or a click would land seconds late in
    /// another window; only what lets go of something is kept, so nothing stays held on the PC.
    public var isWorthKeeping: Bool {
        switch self {
        case .hello, .ping, .pong:
            false
        case .pcInput(let input):
            input.letsGo
        case .deviceState(let state):
            // The next connection may lead over a VPN, where the storage must not go (`StorageShare`).
            !state.saysStorage
        case .phoneInput, .peerInput, .screenInput, .padState, .padRumble, .pcLoad, .pcLoadRequest, .requestKeyFrame:
            false
        default:
            true
        }
    }

    /// While the data channel waits for a new connection it may go over Bluetooth: small, understood there, and
    /// nobody waits for its answer on the data channel.
    public var mayGoOverBluetooth: Bool {
        switch self {
        case .pcInput, .clipboard, .openURL, .lockPc, .mediaCommand, .captureStatus, .hotspotInfo, .hotspotStatus, .pcLoadRequest:
            true
        case .deviceState(let state):
            !state.saysStorage
        default:
            false
        }
    }
}

extension Fenpo_V1_DeviceState {
    fileprivate var saysStorage: Bool {
        hasStorageTotal || hasStorageFree
    }
}

extension Fenpo_V1_PcInput {
    /// It ends something that lasts: a held button or key, the laser dot, keeping the PC awake.
    fileprivate var letsGo: Bool {
        switch action {
        case .click(let click): click.kind == .release
        case .key(let key): key.phase == .up
        case .laser(let laser): !laser.active
        case .keepAwake(let isOn): !isOn
        default: false
        }
    }
}

/// How long a broken media connection is opened again for the same stream, and how often it is tried. The
/// other side keeps the stream for `ResumableSession.patience`.
public struct ReopenWindow: Sendable {
    private static let pause: Duration = .milliseconds(500)
    /// A connection that held this long was a good one; one that breaks sooner still counts as the same fault.
    private static let goodConnection: Duration = .seconds(5)

    private var end: ContinuousClock.Instant?
    private var openedAt: ContinuousClock.Instant?
    private var hasTried = false

    /// Creates a window for a connection that works.
    public init() {
    }

    /// The connection broke.
    /// - Parameter now: Current time.
    public mutating func broke(at now: ContinuousClock.Instant) {
        if end == nil || openedAt.map({ $0.duration(to: now) >= Self.goodConnection }) == true {
            end = now + ResumableSession.patience
            hasTried = false
        }
        openedAt = nil
    }

    /// It is open again.
    /// - Parameter now: Current time.
    public mutating func opened(at now: ContinuousClock.Instant) {
        openedAt = now
    }

    /// The wait before the next try, none before the first; `nil` once it is too late.
    /// - Parameter now: Current time.
    public mutating func next(at now: ContinuousClock.Instant) -> Duration? {
        guard let end, now < end else {
            return nil
        }
        defer {
            hasTried = true
        }
        return hasTried ? Self.pause : .zero
    }
}
