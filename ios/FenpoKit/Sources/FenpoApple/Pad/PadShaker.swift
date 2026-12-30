#if os(iOS)
import CoreHaptics
import FenpoCore
import Foundation
import GameController

/// Shakes this iPhone, or the real controller connected to it, the way a game shakes a controller.
@MainActor
final class PadShaker {
    private var controllerHaptics: GCDeviceHaptics?
    private var engine: CHHapticEngine?
    private var player: (any CHHapticAdvancedPatternPlayer)?
    private var ending: Task<Void, Never>?
    /// Nothing here can shake: an iPad, or a controller without motors on one.
    private var isStill = false
    private let log = FenpoLog("Pad")

    /// Shakes the real controller from now on, or this iPhone again.
    /// - Parameter haptics: The motors of the controller; `nil` for this iPhone.
    func use(_ haptics: GCDeviceHaptics?) {
        guard haptics !== controllerHaptics else {
            return
        }
        stop()
        isStill = false
        controllerHaptics = haptics
    }

    /// Shakes like this until the next call, at most for `PadShake.limit`.
    /// - Parameter shake: How; `nil` ends it.
    func shake(_ shake: PadShake?) {
        ending?.cancel()
        ending = nil
        guard let shake else {
            quiet()
            return
        }
        guard !isStill else {
            return
        }
        do {
            let player = try player ?? start()
            try player.sendParameters([
                CHHapticDynamicParameter(parameterID: .hapticIntensityControl, value: shake.intensity, relativeTime: 0),
                CHHapticDynamicParameter(parameterID: .hapticSharpnessControl, value: shake.sharpness - Self.sharpness, relativeTime: 0),
            ], atTime: CHHapticTimeImmediate)
        } catch {
            log.error("Shaking failed: \(String(describing: error))")
            isStill = error is NoMotor
            stop()
            return
        }
        ending = Task { [weak self] in
            try? await Task.sleep(for: PadShake.limit)
            if !Task.isCancelled {
                self?.quiet()
            }
        }
    }

    /// The sharpness the pattern has; the control adds to it.
    private static let sharpness: Float = 0.5

    /// Starts a shaking without an end; how strong it is, the parameters say.
    private func start() throws -> any CHHapticAdvancedPatternPlayer {
        let engine = try engine ?? makeEngine()
        try engine.start()
        self.engine = engine
        let event = CHHapticEvent(
            eventType: .hapticContinuous,
            parameters: [
                CHHapticEventParameter(parameterID: .hapticIntensity, value: 1),
                CHHapticEventParameter(parameterID: .hapticSharpness, value: Self.sharpness),
            ],
            relativeTime: 0,
            duration: 10
        )
        let player = try engine.makeAdvancedPlayer(with: CHHapticPattern(events: [event], parameters: []))
        player.loopEnabled = true
        try player.start(atTime: CHHapticTimeImmediate)
        self.player = player
        return player
    }

    private func makeEngine() throws -> CHHapticEngine {
        let engine: CHHapticEngine
        if let made = controllerHaptics?.createEngine(withLocality: .default) {
            engine = made
        } else {
            guard CHHapticEngine.capabilitiesForHardware().supportsHaptics else {
                throw NoMotor()
            }
            engine = try CHHapticEngine()
        }
        // Without sound of its own it stays out of the audio session of the PC's sound and the microphone.
        engine.playsHapticsOnly = true
        // Between two shakings it stays ready, since starting takes a moment; long unused it stops.
        engine.isAutoShutdownEnabled = true
        // Both are called on a queue of the engine.
        engine.stoppedHandler = { @Sendable [weak self] _ in
            Task { @MainActor [weak self] in
                self?.forget()
            }
        }
        engine.resetHandler = { @Sendable [weak self] in
            Task { @MainActor [weak self] in
                self?.forget()
            }
        }
        return engine
    }

    /// Ends everything; the controller screen closed.
    func stop() {
        ending?.cancel()
        ending = nil
        quiet()
        engine?.stop(completionHandler: nil)
        engine = nil
    }

    private func quiet() {
        try? player?.stop(atTime: CHHapticTimeImmediate)
        player = nil
    }

    /// The engine stopped by itself; the next message starts another.
    private func forget() {
        player = nil
        engine = nil
    }

    private struct NoMotor: Error {}
}
#endif
