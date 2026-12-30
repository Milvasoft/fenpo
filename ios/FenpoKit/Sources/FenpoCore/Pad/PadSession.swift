import FenpoProtocol

/// What the phone does to be the PC's game controller while its screen is open (protocol/README.md,
/// "The phone as a game controller"). The caller carries out the actions in their order.
public struct PadSession: Equatable, Sendable {
    /// Why the controller does nothing.
    public enum End: Equatable, Sendable, CaseIterable {
        /// The PC's user turned input from the phone off.
        case notAllowed

        /// The PC ended it.
        case closed

        /// The PC could not open it.
        case failed

        /// The PC did not answer.
        case noAnswer

        /// The PC is not reachable; it goes on by itself.
        case notConnected
    }

    /// What the PC makes of it.
    public struct Opened: Equatable, Sendable {
        /// Games see a controller; otherwise the buttons press keys.
        public let isController: Bool

        /// The PC lacks the driver for a real controller, and says there how to get it.
        public let isControllerMissing: Bool

        /// The player the games see, 1 to 4; `nil` when not known.
        public let player: Int?

        /// Creates it.
        public init(isController: Bool, isControllerMissing: Bool = false, player: Int? = nil) {
            self.isController = isController
            self.isControllerMissing = isControllerMissing
            self.player = player
        }
    }

    /// Where it stands.
    public enum Phase: Equatable, Sendable {
        /// The screen is closed.
        case off

        /// The PC was asked and has not answered.
        case asking

        /// The PC takes what is pressed.
        case open(Opened)

        /// It does nothing, and why.
        case ended(End)
    }

    /// Something to do.
    public enum Action: Equatable, Sendable {
        /// Ask the PC to open a controller.
        case open

        /// Tell the PC that nobody holds it any more.
        case close
    }

    /// Where it stands now.
    public private(set) var phase = Phase.off

    /// Fenpo is not in front, where it gets no touches.
    private var isAway = false

    /// Creates a session with the screen closed.
    public init() {
    }

    /// What is pressed goes to the PC.
    public var isOpen: Bool {
        if case .open = phase {
            return true
        }
        return false
    }

    /// The user opened the screen or tries again.
    /// - Parameter isConnected: The data channel is up.
    public mutating func begin(isConnected: Bool) -> [Action] {
        guard phase != .asking, !isOpen else {
            return []
        }
        guard isConnected else {
            phase = .ended(.notConnected)
            return []
        }
        phase = .asking
        return [.open]
    }

    /// The user closed the screen.
    public mutating func end() -> [Action] {
        let wasRunning = phase == .asking || isOpen
        self = PadSession()
        return wasRunning ? [.close] : []
    }

    /// `PadStatus` arrived.
    /// - Parameter status: From the PC.
    public mutating func pcSaid(_ status: Fenpo_V1_PadStatus) {
        guard phase != .off, !isAway else {
            return
        }
        switch status.result {
        case .open:
            // A mode this app does not know is not called a controller.
            let isController = status.mode == .controller
            phase = .open(Opened(
                isController: isController,
                isControllerMissing: !isController && status.controllerMissing,
                player: isController && (1...4).contains(status.number) ? Int(status.number) : nil
            ))
        case .closed:
            // The answer to a close from before, when it is being opened again already.
            if phase != .asking {
                phase = .ended(.closed)
            }
        case .notAllowed:
            phase = .ended(.notAllowed)
        case .failed:
            phase = .ended(.failed)
        case .unspecified, .UNRECOGNIZED:
            break
        }
    }

    /// The PC did not answer in time.
    public mutating func unanswered() -> [Action] {
        guard phase == .asking else {
            return []
        }
        phase = .ended(.noAnswer)
        return [.close]
    }

    /// The connection to the PC closed.
    public mutating func disconnected() {
        if phase != .off {
            phase = .ended(.notConnected)
        }
    }

    /// The connection to the PC is back: who still has the screen open goes on.
    public mutating func connected() -> [Action] {
        phase == .ended(.notConnected) && !isAway ? begin(isConnected: true) : []
    }

    /// Fenpo left the front.
    public mutating func leave() -> [Action] {
        guard phase != .off, !isAway else {
            return []
        }
        let wasRunning = phase == .asking || isOpen
        isAway = true
        phase = .ended(.notConnected)
        return wasRunning ? [.close] : []
    }

    /// Fenpo is in front again.
    /// - Parameter isConnected: The data channel is up.
    public mutating func comeBack(isConnected: Bool) -> [Action] {
        guard isAway else {
            return []
        }
        isAway = false
        return begin(isConnected: isConnected)
    }
}
