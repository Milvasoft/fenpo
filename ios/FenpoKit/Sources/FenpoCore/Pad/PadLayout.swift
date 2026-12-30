#if canImport(CoreGraphics)
import CoreGraphics
#endif
import Foundation

/// Where the parts of the game controller lie on a screen that lies on its side. Everything keeps its
/// distance to the edge under the thumbs; the middle grows with the screen.
public struct PadLayout: Equatable, Sendable {
    /// A part that is pressed. The sticks have no place of their own: they start under the finger.
    public enum Part: CaseIterable, Hashable, Sendable {
        case leftTrigger
        case leftShoulder
        case rightTrigger
        case rightShoulder
        case back
        case guide
        case start
        case leftStickButton
        case rightStickButton
        case cross
        case a
        case b
        case x
        case y

        /// The button it is; `nil` for the triggers and the cross.
        public var button: PadButtons? {
            switch self {
            case .leftTrigger, .rightTrigger, .cross: nil
            case .leftShoulder: .leftShoulder
            case .rightShoulder: .rightShoulder
            case .back: .back
            case .guide: .guide
            case .start: .start
            case .leftStickButton: .leftStick
            case .rightStickButton: .rightStick
            case .a: .a
            case .b: .b
            case .x: .x
            case .y: .y
            }
        }

        /// One of the four a thumb slides over.
        public var isFace: Bool {
            Self.faces.contains(self)
        }

        static let faces: [Part] = [.a, .b, .x, .y]
    }

    /// The smallest iPhone, which the sizes below are for.
    private static let design = CGSize(width: 667, height: 375)

    /// Largest enlargement: hands do not grow with a tablet.
    private static let maxScale: CGFloat = 1.35

    /// The screen without the camera, the rounded corners and the bar at the bottom.
    public let area: CGRect

    /// Enlargement of the sizes.
    public let scale: CGFloat

    /// Top of the controller. On a tall screen it lies lower, where the hands hold it.
    private let top: CGFloat

    /// Creates the layout.
    /// - Parameter area: The part of the screen that may be used.
    public init(area: CGRect) {
        self.area = area
        scale = max(min(area.width / Self.design.width, area.height / Self.design.height, Self.maxScale), 0)
        top = area.minY + (area.height - Self.design.height * scale) * 0.6
    }

    /// Way from the middle to the edge of a stick.
    public var stickRadius: CGFloat {
        62 * scale
    }

    /// Where the left stick shows while nobody touches it.
    public var leftStick: CGPoint {
        point(left: 88, 172)
    }

    /// Where the right stick shows while nobody touches it.
    public var rightStick: CGPoint {
        point(right: 206, 292)
    }

    /// Middle of the row with "close" and the options.
    public var options: CGPoint {
        point(middle: 0, 84)
    }

    /// Middle of the line that says how it is going.
    public var status: CGPoint {
        point(middle: 0, 138)
    }

    /// Width the line has.
    public var statusWidth: CGFloat {
        max(area.width - 2 * 240 * scale, 0)
    }

    /// Where a part lies.
    /// - Parameter part: The part.
    public func frame(of part: Part) -> CGRect {
        switch part {
        case .leftTrigger: frame(at: point(left: 52, 34), 84, 48)
        case .leftShoulder: frame(at: point(left: 144, 34), 84, 48)
        case .rightTrigger: frame(at: point(right: 52, 34), 84, 48)
        case .rightShoulder: frame(at: point(right: 144, 34), 84, 48)
        case .back: frame(at: point(middle: -54, 34), 44, 44)
        case .guide: frame(at: point(middle: 0, 34), 44, 44)
        case .start: frame(at: point(middle: 54, 34), 44, 44)
        case .leftStickButton: frame(at: point(left: 206, 176), 44, 44)
        case .rightStickButton: frame(at: point(right: 206, 176), 44, 44)
        case .cross: frame(at: point(left: 206, 294), 132, 132)
        case .a: frame(at: point(right: 92, 172 + 46), 52, 52)
        case .b: frame(at: point(right: 92 - 46, 172), 52, 52)
        case .x: frame(at: point(right: 92 + 46, 172), 52, 52)
        case .y: frame(at: point(right: 92, 172 - 46), 52, 52)
        }
    }

    /// The part under a finger, with a little room around it.
    /// - Parameter point: Where the finger is.
    public func part(at point: CGPoint) -> Part? {
        if let face = faces(at: point).first ?? nearestFace(to: point) {
            return face
        }
        let room = -6 * scale
        return Part.allCases.first { !$0.isFace && frame(of: $0).insetBy(dx: room, dy: room).contains(point) }
    }

    /// The four buttons a thumb presses: one, or two when it lies between them.
    /// - Parameter point: Where the finger is.
    public func faces(at point: CGPoint) -> [Part] {
        Part.faces.filter { distance(from: point, to: $0) <= 36 * scale }
    }

    /// The directions of the cross for a finger, also one that slid off it.
    /// - Parameter point: Where the finger is.
    public func directions(at point: CGPoint) -> PadButtons {
        let cross = frame(of: .cross)
        let x = point.x - cross.midX
        let y = point.y - cross.midY
        guard hypot(x, y) > 10 * scale else {
            return []
        }
        // Eight directions of the same width: a side counts from 22.5 degrees on.
        let slope: CGFloat = 0.414
        var directions: PadButtons = []
        if abs(x) > abs(y) * slope {
            directions.insert(x > 0 ? .right : .left)
        }
        if abs(y) > abs(x) * slope {
            directions.insert(y > 0 ? .down : .up)
        }
        return directions
    }

    /// The left half of the screen, where the left stick starts.
    /// - Parameter point: Where the finger is.
    public func isLeft(_ point: CGPoint) -> Bool {
        point.x < area.midX
    }

    private func nearestFace(to point: CGPoint) -> Part? {
        Part.faces
            .map { (part: $0, distance: distance(from: point, to: $0)) }
            .filter { $0.distance <= 48 * scale }
            .min { $0.distance < $1.distance }?
            .part
    }

    private func distance(from point: CGPoint, to part: Part) -> CGFloat {
        let frame = frame(of: part)
        return hypot(point.x - frame.midX, point.y - frame.midY)
    }

    private func point(left x: CGFloat, _ y: CGFloat) -> CGPoint {
        CGPoint(x: area.minX + x * scale, y: top + y * scale)
    }

    private func point(right x: CGFloat, _ y: CGFloat) -> CGPoint {
        CGPoint(x: area.maxX - x * scale, y: top + y * scale)
    }

    private func point(middle x: CGFloat, _ y: CGFloat) -> CGPoint {
        CGPoint(x: area.midX + x * scale, y: top + y * scale)
    }

    private func frame(at middle: CGPoint, _ width: CGFloat, _ height: CGFloat) -> CGRect {
        CGRect(x: middle.x - width * scale / 2, y: middle.y - height * scale / 2, width: width * scale, height: height * scale)
    }
}

/// What the fingers on the controller do. Every finger keeps what it took until it is lifted.
public struct PadTouches: Sendable {
    /// A stick under a finger.
    public struct Stick: Equatable, Sendable {
        /// Where the finger landed; the middle.
        public let middle: CGPoint

        /// Where the finger is, not further from the middle than the stick goes.
        public fileprivate(set) var knob: CGPoint

        /// Pressed in: a quick tap before this touch.
        public let isPressed: Bool

        fileprivate var value = PadStick.middle
        fileprivate let landedAt: TimeInterval
        fileprivate var isTap = true
    }

    private enum Hold {
        case part(PadLayout.Part)
        case faces([PadLayout.Part])
        case cross(PadButtons)
        case leftStick
        case rightStick
    }

    /// Longest touch that is a tap, and longest pause until the touch it presses the stick for.
    private static let tapTime: TimeInterval = 0.2
    private static let tapPause: TimeInterval = 0.25
    /// Way, as part of the stick's, that ends a tap.
    private static let tapWay: Float = 0.25

    /// Where everything lies.
    public private(set) var layout: PadLayout

    /// The left stick while a finger is on it.
    public private(set) var leftStick: Stick?

    /// The right stick while a finger is on it.
    public private(set) var rightStick: Stick?

    private var holds: [Int: Hold] = [:]
    private var lastLeftTap: TimeInterval?
    private var lastRightTap: TimeInterval?

    /// Creates it without a finger.
    /// - Parameter layout: Where everything lies.
    public init(layout: PadLayout) {
        self.layout = layout
    }

    /// The screen has another size: what the fingers held is let go.
    /// - Parameter layout: Where everything lies now.
    public mutating func change(to layout: PadLayout) {
        if layout != self.layout {
            self = PadTouches(layout: layout)
        }
    }

    /// A finger landed.
    /// - Parameters:
    ///   - finger: Stays the same until the finger is lifted.
    ///   - point: Where.
    ///   - time: When, in seconds on a clock that only goes forward.
    public mutating func began(_ finger: Int, at point: CGPoint, time: TimeInterval) {
        ended(finger, time: time)
        if let part = layout.part(at: point) {
            if part.isFace {
                let faces = layout.faces(at: point)
                holds[finger] = .faces(faces.isEmpty ? [part] : faces)
            } else if part == .cross {
                holds[finger] = .cross(layout.directions(at: point))
            } else {
                holds[finger] = .part(part)
            }
        } else if layout.isLeft(point) {
            if leftStick == nil {
                leftStick = Stick(middle: point, knob: point, isPressed: Self.follows(lastLeftTap, time), landedAt: time)
                holds[finger] = .leftStick
            }
        } else if rightStick == nil {
            rightStick = Stick(middle: point, knob: point, isPressed: Self.follows(lastRightTap, time), landedAt: time)
            holds[finger] = .rightStick
        }
    }

    /// A finger moved.
    public mutating func moved(_ finger: Int, to point: CGPoint) {
        switch holds[finger] {
        case .faces:
            // Off all of them the last one stays: a thumb slips.
            let faces = layout.faces(at: point)
            if !faces.isEmpty {
                holds[finger] = .faces(faces)
            }
        case .cross:
            holds[finger] = .cross(layout.directions(at: point))
        case .leftStick:
            leftStick = leftStick.map { push($0, to: point) }
        case .rightStick:
            rightStick = rightStick.map { push($0, to: point) }
        case .part, nil:
            break
        }
    }

    /// A finger was lifted, or iOS took the touch away.
    public mutating func ended(_ finger: Int, time: TimeInterval) {
        switch holds.removeValue(forKey: finger) {
        case .leftStick:
            lastLeftTap = leftStick.flatMap { Self.isTap($0, at: time) ? time : nil }
            leftStick = nil
        case .rightStick:
            lastRightTap = rightStick.flatMap { Self.isTap($0, at: time) ? time : nil }
            rightStick = nil
        case .part, .faces, .cross, nil:
            break
        }
    }

    /// What the fingers hold now.
    public var state: PadState {
        var buttons: PadButtons = []
        var leftTrigger: Float = 0
        var rightTrigger: Float = 0
        for hold in holds.values {
            switch hold {
            case .part(.leftTrigger):
                leftTrigger = 1
            case .part(.rightTrigger):
                rightTrigger = 1
            case .part(let part):
                buttons.formUnion(part.button ?? [])
            case .faces(let faces):
                for face in faces {
                    buttons.formUnion(face.button ?? [])
                }
            case .cross(let directions):
                buttons.formUnion(directions)
            case .leftStick, .rightStick:
                break
            }
        }
        if leftStick?.isPressed == true {
            buttons.insert(.leftStick)
        }
        if rightStick?.isPressed == true {
            buttons.insert(.rightStick)
        }
        return PadState(
            buttons: buttons,
            left: leftStick?.value.withoutDeadZone ?? .middle,
            right: rightStick?.value.withoutDeadZone ?? .middle,
            leftTrigger: leftTrigger,
            rightTrigger: rightTrigger
        )
    }

    private func push(_ stick: Stick, to point: CGPoint) -> Stick {
        let radius = layout.stickRadius
        guard radius > 0 else {
            return stick
        }
        var stick = stick
        // On the screen down is positive, on a stick up.
        stick.value = PadStick(x: Float((point.x - stick.middle.x) / radius), y: Float((stick.middle.y - point.y) / radius))
        stick.knob = CGPoint(x: stick.middle.x + CGFloat(stick.value.x) * radius, y: stick.middle.y - CGFloat(stick.value.y) * radius)
        if stick.value.way > Self.tapWay {
            stick.isTap = false
        }
        return stick
    }

    private static func follows(_ tap: TimeInterval?, _ time: TimeInterval) -> Bool {
        tap.map { time - $0 <= tapPause } ?? false
    }

    private static func isTap(_ stick: Stick, at time: TimeInterval) -> Bool {
        stick.isTap && time - stick.landedAt <= tapTime
    }
}
