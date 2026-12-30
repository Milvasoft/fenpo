/// Turns the iPhone's rotation into pointer moves on the PC while the user points with it like with
/// a remote control. Turning counts around the real vertical, so it does not matter how the phone
/// lies in the hand.
public struct AirPointer: Sendable {
    /// Three values along the phone's axes: x to the right edge, y to the top edge, z out of the screen.
    public struct Vector: Equatable, Sendable {
        public var x: Double
        public var y: Double
        public var z: Double

        /// Creates a vector.
        public init(x: Double, y: Double, z: Double) {
            self.x = x
            self.y = y
            self.z = z
        }

        func dot(_ other: Vector) -> Double {
            x * other.x + y * other.y + z * other.z
        }

        /// The same direction with length 1; `nil` when it has none to speak of.
        var direction: Vector? {
            let length = dot(self).squareRoot()
            guard length > 0.1 else {
                return nil
            }
            return Vector(x: x / length, y: y / length, z: z / length)
        }
    }

    /// PC pixels per radian while turning slowly: about 50 degrees cross a full HD screen.
    static let pixelsPerRadian = 2200.0

    /// Rotation a hand at rest makes, in radians per second.
    static let stillness = 0.03

    /// Longest step taken at once; a longer gap means that samples were missed.
    static let longestStep = 0.1

    private var lastTime: Double?

    /// Creates a pointer; use a new one every time the user starts pointing.
    public init() {
    }

    /// Adds a sample.
    /// - Parameters:
    ///   - rotation: Rotation rate in radians per second, right-handed around each axis.
    ///   - gravity: Where down is, in the same axes.
    ///   - time: When it was measured, in seconds.
    /// - Returns: How far to move the pointer, in the PC's pixels, down is positive.
    public mutating func move(rotation: Vector, gravity: Vector, time: Double) -> (dx: Float, dy: Float) {
        defer {
            lastTime = time
        }
        guard let lastTime, time > lastTime, let down = gravity.direction else {
            return (0, 0)
        }
        let step = min(time - lastTime, Self.longestStep)
        // The axis across the pointing direction, level with the floor. Held upright there is none:
        // then it is the phone's own.
        let across = Vector(x: -down.z, y: 0, z: down.x).direction ?? Vector(x: 1, y: 0, z: 0)
        let turn = rotation.dot(down)
        let tilt = -rotation.dot(across)
        let speed = (turn * turn + tilt * tilt).squareRoot()
        guard speed > Self.stillness else {
            return (0, 0)
        }
        // No jump at the edge of stillness, and up to twice as far for a quick swing.
        let gain = Self.pixelsPerRadian * (1 - Self.stillness / speed) * (1 + min(speed / 3, 1)) * step
        return (Float(turn * gain), Float(tilt * gain))
    }
}
