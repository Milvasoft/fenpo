import FenpoProtocol

/// Where the PC plays what the iPhone hears.
public struct PhoneMicPlace: Equatable, Sendable {
    /// The microphone's name in the PC's apps; `nil` when not known, and while the PC has no virtual
    /// cable and nobody hears the iPhone.
    public let name: String?

    /// Apps on the PC can pick it, also when the PC gave no name.
    public let isMicrophone: Bool

    /// Creates it from the PC's message.
    public init(_ message: Fenpo_V1_PhoneMicPlace) {
        self.init(name: message.name, isMicrophone: message.asMicrophone)
    }

    /// Creates it.
    public init(name: String?, isMicrophone: Bool = true) {
        self.name = isMicrophone ? PCName.usable(name) : nil
        self.isMicrophone = isMicrophone
    }
}

/// What the iPhone does as the PC's microphone: either side starts it, and it ends with the PC. The
/// caller carries out the actions in their order.
public struct PhoneMicSession: Equatable, Sendable {
    /// Why it did not work.
    public enum End: Equatable, Sendable, CaseIterable {
        /// Fenpo may not use the microphone.
        case notAllowed

        /// The microphone or the connection for it did not work.
        case failed
    }

    /// Where it stands.
    public enum Phase: Equatable, Sendable {
        case off

        /// The PC asked while Fenpo was not in front: iOS starts a microphone only from there, so a
        /// notification waits for a tap.
        case waitingForTap

        /// iOS asks the user for the microphone, the first time.
        case asking

        /// The microphone starts and the connection is being opened.
        case opening

        /// The PC hears the iPhone, or silence.
        case running

        /// It did not work, and why.
        case ended(End)
    }

    /// Something to do.
    public enum Action: Equatable, Sendable {
        /// Show the notification.
        case notify

        /// Take the notification away.
        case withdraw

        /// Ask for the permission, or look whether it is there.
        case askPermission

        /// Start the microphone.
        case listen(String)

        /// Open the media connection for this stream.
        case open(String)

        /// Tell the PC how it stands.
        case tell(Fenpo_V1_PhoneMicStatus)

        /// Stop the microphone and close the connection.
        case close

        /// The PC started it: the user has to know.
        case announce

        /// The user, or the PC, wanted it and did not get it: say so.
        case report
    }

    /// The PC gives up after 60 seconds, so the notification goes a little earlier.
    public static let tapWithin: Duration = .seconds(55)

    /// Where it stands now.
    public private(set) var phase = Phase.off

    /// The stream that is opened or runs.
    public private(set) var streamID: String?

    /// The user muted it: the connection stays, silence goes out.
    public private(set) var isMuted = false

    /// A call, or another app, has the microphone; it goes on afterwards.
    public private(set) var isPaused = false

    /// Where the PC plays it, once it said so.
    public private(set) var place: PhoneMicPlace?

    private var isByPC = false

    /// Creates a session that is off.
    public init() {
    }

    /// It is on or about to be.
    public var isOn: Bool {
        switch phase {
        case .off, .ended: false
        case .waitingForTap, .asking, .opening, .running: true
        }
    }

    /// The microphone is in use, which keeps Fenpo running in the background.
    public var isListening: Bool {
        phase == .opening || phase == .running
    }

    /// Nothing the microphone hears may leave the iPhone.
    public var isSilent: Bool {
        isMuted || isPaused
    }

    /// The user turned it on.
    public mutating func turnOn() -> [Action] {
        guard !isOn else {
            return []
        }
        start(isByPC: false)
        return [.askPermission]
    }

    /// The user turned it off.
    public mutating func turnOff() -> [Action] {
        guard isOn else {
            // Closes the message about what went wrong.
            phase = .off
            return []
        }
        let wasWaiting = phase == .waitingForTap
        self = PhoneMicSession()
        return (wasWaiting ? [.withdraw] : [.close]) + [.tell(status(.stopped))]
    }

    /// `PhoneMicRequest` arrived.
    /// - Parameters:
    ///   - wanted: The PC wants the microphone, or no longer.
    ///   - isInFront: Fenpo is in front.
    public mutating func pcAsked(_ wanted: Bool, isInFront: Bool) -> [Action] {
        guard wanted else {
            return isOn ? turnOff() : []
        }
        switch phase {
        case .running, .opening:
            return [.tell(status(.streaming))]
        case .waitingForTap, .asking:
            return [.tell(status(.waitingForConsent))]
        case .off, .ended:
            break
        }
        if isInFront {
            start(isByPC: true)
            return [.tell(status(.waitingForConsent)), .askPermission]
        }
        self = PhoneMicSession()
        isByPC = true
        phase = .waitingForTap
        return [.tell(status(.waitingForConsent)), .notify]
    }

    /// Fenpo came to the front, with the notification or without.
    public mutating func cameToFront() -> [Action] {
        guard phase == .waitingForTap else {
            return []
        }
        phase = .asking
        return [.withdraw, .askPermission]
    }

    /// Nobody tapped the notification, or iOS may not show one.
    public mutating func unanswered() -> [Action] {
        guard phase == .waitingForTap else {
            return []
        }
        self = PhoneMicSession()
        return [.withdraw, .tell(status(.stopped, reason: "Nobody opened Fenpo on the iPhone"))]
    }

    /// The answer about the permission.
    /// - Parameters:
    ///   - isAllowed: Fenpo may use the microphone.
    ///   - id: A new stream id, used when it may.
    public mutating func permission(_ isAllowed: Bool, id: String) -> [Action] {
        guard phase == .asking else {
            return []
        }
        guard isAllowed else {
            return end(.notAllowed, reason: "Fenpo may not use the microphone")
        }
        phase = .opening
        streamID = id
        return [.listen(id)]
    }

    /// The microphone runs. The PC hears about it before the connection comes.
    public mutating func listening(_ id: String) -> [Action] {
        guard phase == .opening, streamID == id else {
            return []
        }
        return [.tell(status(.streaming)), .open(id)]
    }

    /// The media connection is open.
    public mutating func opened(_ id: String) -> [Action] {
        guard phase == .opening, streamID == id else {
            return []
        }
        phase = .running
        return isByPC ? [.announce] : []
    }

    /// The microphone or the connection of a stream did not work, or broke. A report about an older one
    /// changes nothing.
    public mutating func broke(_ id: String, reason: String) -> [Action] {
        guard isListening, streamID == id else {
            return []
        }
        return end(.failed, reason: reason)
    }

    /// The connection to the PC closed. The microphone does not start again by itself.
    public mutating func disconnected() -> [Action] {
        guard isOn else {
            return []
        }
        let wasWaiting = phase == .waitingForTap
        self = PhoneMicSession()
        return wasWaiting ? [.withdraw] : [.close]
    }

    /// The user mutes it or speaks again.
    public mutating func mute(_ isMuted: Bool) -> [Action] {
        guard isListening, isMuted != self.isMuted else {
            return []
        }
        self.isMuted = isMuted
        return [.tell(status(.streaming))]
    }

    /// A call began or ended.
    public mutating func pause(_ isPaused: Bool) -> [Action] {
        guard isListening, isPaused != self.isPaused else {
            return []
        }
        self.isPaused = isPaused
        return [.tell(status(.streaming))]
    }

    /// `PhoneMicPlace` arrived.
    public mutating func pcPlays(_ place: PhoneMicPlace) {
        if isListening {
            self.place = place
        }
    }

    private mutating func start(isByPC: Bool) {
        self = PhoneMicSession()
        self.isByPC = isByPC
        phase = .asking
    }

    private mutating func end(_ end: End, reason: String) -> [Action] {
        self = PhoneMicSession()
        phase = .ended(end)
        return [.close, .tell(status(.failed, reason: reason)), .report]
    }

    private func status(_ state: Fenpo_V1_ScreenState, reason: String = "") -> Fenpo_V1_PhoneMicStatus {
        var status = Fenpo_V1_PhoneMicStatus()
        status.state = state
        if state == .streaming {
            status.streamID = streamID ?? ""
            status.muted = isSilent
        }
        status.reason = isPaused && reason.isEmpty ? "A call has the microphone" : reason
        return status
    }
}
