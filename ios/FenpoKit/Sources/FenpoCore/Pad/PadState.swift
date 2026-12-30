import FenpoProtocol

/// Buttons of the game controller; the bits are the protocol's (`PadButton`).
public struct PadButtons: OptionSet, Hashable, Sendable {
    public let rawValue: UInt32

    /// Creates a set from the protocol's bits.
    public init(rawValue: UInt32) {
        self.rawValue = rawValue
    }

    private init(_ button: Fenpo_V1_PadButton) {
        rawValue = UInt32(button.rawValue)
    }

    /// The lower one of the four.
    public static let a = PadButtons(.a)
    /// The right one.
    public static let b = PadButtons(.b)
    /// The left one.
    public static let x = PadButtons(.x)
    /// The upper one.
    public static let y = PadButtons(.y)
    public static let leftShoulder = PadButtons(.leftShoulder)
    public static let rightShoulder = PadButtons(.rightShoulder)
    public static let back = PadButtons(.back)
    public static let start = PadButtons(.start)
    public static let guide = PadButtons(.guide)
    /// The left stick pressed in.
    public static let leftStick = PadButtons(.leftStick)
    /// The right stick pressed in.
    public static let rightStick = PadButtons(.rightStick)
    public static let up = PadButtons(.up)
    public static let down = PadButtons(.down)
    public static let left = PadButtons(.left)
    public static let right = PadButtons(.right)

    /// Every button there is.
    public static let all: PadButtons = [.a, .b, .x, .y, .leftShoulder, .rightShoulder, .back, .start, .guide, .leftStick, .rightStick, .up, .down, .left, .right]
}

/// Where a stick stands: -1 to 1, right and up are positive.
public struct PadStick: Equatable, Sendable {
    /// Way from the middle, as part of the whole way, that counts as the middle.
    public static let deadZone: Float = 0.1

    public private(set) var x: Float
    public private(set) var y: Float

    /// In the middle.
    public static let middle = PadStick(x: 0, y: 0)

    /// Creates a stick; what lies outside the circle comes back onto it and no number means the middle.
    public init(x: Float, y: Float) {
        let isUsable = x.isFinite && y.isFinite
        let way = (x * x + y * y).squareRoot()
        let shrink = isUsable && way > 1 ? 1 / way : 1
        self.x = isUsable ? min(max(x * shrink, -1), 1) : 0
        self.y = isUsable ? min(max(y * shrink, -1), 1) : 0
    }

    /// How far it is pushed, 0 to 1.
    public var way: Float {
        min((x * x + y * y).squareRoot(), 1)
    }

    /// The same without the shaking around the middle. The way behind the dead zone counts from 0, so
    /// a slow start stays possible.
    public var withoutDeadZone: PadStick {
        let way = way
        guard way > Self.deadZone else {
            return .middle
        }
        let factor = (way - Self.deadZone) / (1 - Self.deadZone) / way
        return PadStick(x: x * factor, y: y * factor)
    }
}

/// Everything the controller says at one moment.
public struct PadState: Equatable, Sendable {
    public var buttons: PadButtons
    public var left: PadStick
    public var right: PadStick
    /// 0 to 1.
    public private(set) var leftTrigger: Float
    /// 0 to 1.
    public private(set) var rightTrigger: Float

    /// Creates a state; without anything nothing is held.
    public init(buttons: PadButtons = [], left: PadStick = .middle, right: PadStick = .middle, leftTrigger: Float = 0, rightTrigger: Float = 0) {
        self.buttons = buttons.intersection(.all)
        self.left = left
        self.right = right
        self.leftTrigger = Self.trigger(leftTrigger)
        self.rightTrigger = Self.trigger(rightTrigger)
    }

    private static func trigger(_ value: Float) -> Float {
        value.isFinite ? min(max(value, 0), 1) : 0
    }

    /// Something is pressed or pushed: the PC has to hear about it again and again.
    public var isHeld: Bool {
        self != PadState()
    }

    /// Two controllers as one, for example the buttons on the screen and a real one: a button counts
    /// when either is pressed, of the sticks and triggers the one that is pushed further.
    /// - Parameter other: The other one.
    public func joined(with other: PadState) -> PadState {
        PadState(
            buttons: buttons.union(other.buttons),
            left: other.left.way > left.way ? other.left : left,
            right: other.right.way > right.way ? other.right : right,
            leftTrigger: max(leftTrigger, other.leftTrigger),
            rightTrigger: max(rightTrigger, other.rightTrigger)
        )
    }

    /// A button or trigger went down since then.
    /// - Parameter earlier: The state before.
    public func pressesMore(than earlier: PadState) -> Bool {
        !buttons.subtracting(earlier.buttons).isEmpty
            || (leftTrigger > 0 && earlier.leftTrigger == 0)
            || (rightTrigger > 0 && earlier.rightTrigger == 0)
    }

    /// For the PC.
    public var message: Fenpo_V1_PadState {
        var message = Fenpo_V1_PadState()
        message.buttons = buttons.rawValue
        message.leftX = left.x
        message.leftY = left.y
        message.rightX = right.x
        message.rightY = right.y
        message.leftTrigger = leftTrigger
        message.rightTrigger = rightTrigger
        return message
    }
}

/// Decides when the PC hears of a state: on every change, at most 120 times a second with the newest
/// one, and once a second while something is held.
public struct PadPacer: Sendable {
    /// Shortest time between two messages.
    public static let interval: Duration = .microseconds(8_334)

    /// While something is held the PC hears it again after this long. It lets go after three seconds.
    public static let repeatAfter: Duration = .milliseconds(800)

    private var newest = PadState()
    /// Went down since the last message, also when it is up again: a quick press is never lost.
    private var pressed = PadState()
    private var sent = PadState()
    private var sentAt: ContinuousClock.Instant?

    /// Creates a pacer for a controller nobody holds.
    public init() {
    }

    /// Something changed, or not: the same state again does nothing.
    /// - Parameter state: The state now.
    public mutating func set(_ state: PadState) {
        pressed = PadState(
            buttons: pressed.buttons.union(state.buttons.subtracting(newest.buttons)),
            leftTrigger: newest.leftTrigger == 0 ? max(pressed.leftTrigger, state.leftTrigger) : pressed.leftTrigger,
            rightTrigger: newest.rightTrigger == 0 ? max(pressed.rightTrigger, state.rightTrigger) : pressed.rightTrigger
        )
        newest = state
    }

    /// What to send now, if anything.
    /// - Parameter now: The time.
    public mutating func next(at now: ContinuousClock.Instant) -> PadState? {
        let state = due
        guard state != sent || state.isHeld else {
            return nil
        }
        if let sentAt, now - sentAt < (state == sent ? Self.repeatAfter : Self.interval) {
            return nil
        }
        sent = state
        sentAt = now
        pressed = PadState()
        return state
    }

    /// How long a change has to wait because the last message was just now; `nil` when nothing waits.
    /// - Parameter now: The time.
    public func pause(at now: ContinuousClock.Instant) -> Duration? {
        guard due != sent, let sentAt else {
            return nil
        }
        let rest = Self.interval - (now - sentAt)
        return rest > .zero ? rest : nil
    }

    /// The newest state with what was pressed since the last message.
    private var due: PadState {
        PadState(
            buttons: newest.buttons.union(pressed.buttons),
            left: newest.left,
            right: newest.right,
            leftTrigger: newest.leftTrigger > 0 ? newest.leftTrigger : pressed.leftTrigger,
            rightTrigger: newest.rightTrigger > 0 ? newest.rightTrigger : pressed.rightTrigger
        )
    }

    /// The PC opened the controller, where nothing is held yet. What is held now goes there next.
    public mutating func startOver() {
        sent = PadState()
        sentAt = nil
        pressed = PadState()
    }
}

/// How the phone shakes for `PadRumble`.
public struct PadShake: Equatable, Sendable {
    /// Without another message the shaking ends after this long.
    public static let limit: Duration = .seconds(2)

    /// How strong, 0 to 1.
    public let intensity: Float

    /// From dull, the slow motor, to sharp, the quick one: 0 to 1.
    public let sharpness: Float

    /// Creates it from the PC's message; `nil` when the shaking ends.
    public init?(_ message: Fenpo_V1_PadRumble) {
        func part(_ value: Float) -> Float {
            value.isFinite ? min(max(value, 0), 1) : 0
        }
        let strong = part(message.strong)
        let weak = part(message.weak)
        guard strong > 0 || weak > 0 else {
            return nil
        }
        // The quick motor of a controller is the small one.
        intensity = max(strong, weak * 0.7)
        sharpness = weak / (strong + weak)
    }
}
