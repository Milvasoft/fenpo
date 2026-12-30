import FenpoCore
import Testing

struct AirPointerTests {
    typealias Vector = AirPointer.Vector

    /// Lying in the hand, screen up.
    static let flat = Vector(x: 0, y: 0, z: -1)
    /// Held up, screen towards the face.
    static let upright = Vector(x: 0, y: -1, z: 0)
    /// Lying on its left edge: the right edge is up.
    static let onLeftEdge = Vector(x: -1, y: 0, z: 0)

    func move(_ rotation: Vector, _ gravity: Vector, step: Double = 0.02) -> (dx: Float, dy: Float) {
        var pointer = AirPointer()
        _ = pointer.move(rotation: rotation, gravity: gravity, time: 10)
        return pointer.move(rotation: rotation, gravity: gravity, time: 10 + step)
    }

    @Test
    func turningRightMovesRightInEveryGrip() {
        // Clockwise seen from above is a negative rotation around the axis that points up.
        for (rotation, gravity) in [
            (Vector(x: 0, y: 0, z: -1), Self.flat),
            (Vector(x: 0, y: -1, z: 0), Self.upright),
            (Vector(x: -1, y: 0, z: 0), Self.onLeftEdge),
        ] {
            let result = move(rotation, gravity)
            #expect(result.dx > 20)
            #expect(abs(result.dy) < 0.01)
        }
    }

    @Test
    func pointingUpMovesUpInEveryGrip() {
        for (rotation, gravity) in [
            (Vector(x: 1, y: 0, z: 0), Self.flat),
            (Vector(x: 1, y: 0, z: 0), Self.upright),
            (Vector(x: 0, y: 0, z: -1), Self.onLeftEdge),
        ] {
            let result = move(rotation, gravity)
            #expect(result.dy < -20)
            #expect(abs(result.dx) < 0.01)
        }
    }

    @Test
    func aHandAtRestDoesNotMoveIt() {
        #expect(move(Vector(x: 0.02, y: 0, z: 0.02), Self.flat) == (0, 0))
        // Rolling around the pointing direction does not either.
        #expect(move(Vector(x: 0, y: 2, z: 0), Self.flat) == (0, 0))
    }

    @Test
    func theFirstSampleAndGapsDoNotJump() {
        var pointer = AirPointer()
        let turn = Vector(x: 0, y: 0, z: -1)
        #expect(pointer.move(rotation: turn, gravity: Self.flat, time: 5) == (0, 0))
        let longest = pointer.move(rotation: turn, gravity: Self.flat, time: 5.1)
        let gap = pointer.move(rotation: turn, gravity: Self.flat, time: 60)
        #expect(abs(gap.dx - longest.dx) < 0.1)
        #expect(pointer.move(rotation: turn, gravity: Self.flat, time: 60) == (0, 0))
        #expect(pointer.move(rotation: turn, gravity: Vector(x: 0, y: 0, z: 0), time: 61) == (0, 0))
    }

    @Test
    func aQuickSwingGoesFurther() {
        let slow = move(Vector(x: 0, y: 0, z: -0.5), Self.flat).dx
        let quick = move(Vector(x: 0, y: 0, z: -2), Self.flat).dx
        #expect(quick > slow * 4)
    }
}
