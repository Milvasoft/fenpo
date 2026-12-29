import CoreMotion
import FenpoCore
import SwiftUI

/// Reads the iPhone's motion while the user points at the PC's screen. Needs no permission: iOS asks
/// only for the step counter and the like.
@MainActor
final class AirMouse {
    private let manager = CMMotionManager()
    private var reading: Task<Void, Never>?

    /// The iPhone has the sensors.
    var isAvailable: Bool {
        manager.isDeviceMotionAvailable
    }

    /// Starts moving the pointer.
    /// - Parameter onMove: Gets each move in the PC's pixels.
    func start(onMove: @escaping @MainActor (Float, Float) -> Void) {
        guard reading == nil, manager.isDeviceMotionAvailable else {
            return
        }
        manager.deviceMotionUpdateInterval = 1.0 / 60
        manager.startDeviceMotionUpdates()
        reading = Task { [manager] in
            var pointer = AirPointer()
            while !Task.isCancelled {
                if let motion = manager.deviceMotion {
                    let rate = motion.rotationRate
                    let gravity = motion.gravity
                    let move = pointer.move(
                        rotation: AirPointer.Vector(x: rate.x, y: rate.y, z: rate.z),
                        gravity: AirPointer.Vector(x: gravity.x, y: gravity.y, z: gravity.z),
                        time: motion.timestamp
                    )
                    if move.dx != 0 || move.dy != 0 {
                        onMove(move.dx, move.dy)
                    }
                }
                try? await Task.sleep(for: .milliseconds(16))
            }
        }
    }

    /// Stops the sensors.
    func stop() {
        reading?.cancel()
        reading = nil
        manager.stopDeviceMotionUpdates()
    }
}

/// Moves the PC's pointer with the iPhone in the air for as long as it is held.
struct AirMouseButton: View {
    let onMove: @MainActor (Float, Float) -> Void

    @State private var airMouse = AirMouse()
    /// Goes back by itself when iOS takes the touch away, e.g. for a call.
    @GestureState private var isHeld = false

    var body: some View {
        Label("touchpad.air", systemImage: "wand.and.rays")
            .font(.headline)
            .lineLimit(1)
            .minimumScaleFactor(0.7)
            .foregroundStyle(isHeld ? Color.onAccent : Color.textPrimary)
            .padding(.horizontal, 8)
            .frame(maxWidth: .infinity, maxHeight: .infinity)
            .background(isHeld ? Color.bloom : Color.card, in: .rect(cornerRadius: 22, style: .continuous))
            .contentShape(.rect)
            .gesture(
                DragGesture(minimumDistance: 0)
                    .updating($isHeld) { _, isHeld, _ in
                        isHeld = true
                    }
            )
            .onChange(of: isHeld) { _, isHeld in
                if isHeld {
                    airMouse.start(onMove: onMove)
                } else {
                    airMouse.stop()
                }
            }
            .onDisappear {
                airMouse.stop()
            }
            .sensoryFeedback(.impact, trigger: isHeld) { _, isHeld in
                isHeld
            }
            .accessibilityHint("touchpad.air.hint")
    }
}
