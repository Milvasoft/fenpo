#if os(iOS)
import FenpoCore
import Foundation
import GameController

/// A game controller connected to this iPhone, by Bluetooth or cable, while the controller screen is open.
@MainActor
final class RealController {
    /// Called with everything it holds when that changes.
    var onState: ((PadState) -> Void)?

    /// Called when it is connected or gone.
    var onConnectionChange: (() -> Void)?

    private var controller: GCController?
    private var observers: [any NSObjectProtocol] = []
    private let log = FenpoLog("Pad")

    /// There is one.
    var isConnected: Bool {
        controller != nil
    }

    /// Its motors, if it has some.
    var haptics: GCDeviceHaptics? {
        controller?.haptics
    }

    /// Looks for one and listens to it.
    func start() {
        guard observers.isEmpty else {
            return
        }
        let names: [Notification.Name] = [.GCControllerDidConnect, .GCControllerDidDisconnect, .GCControllerDidBecomeCurrent]
        observers = names.map { name in
            NotificationCenter.default.addObserver(forName: name, object: nil, queue: .main) { [weak self] _ in
                MainActor.assumeIsolated {
                    self?.look()
                }
            }
        }
        look()
    }

    /// Lets it go.
    func stop() {
        for observer in observers {
            NotificationCenter.default.removeObserver(observer)
        }
        observers = []
        use(nil)
    }

    private func look() {
        let all = GCController.controllers().filter { $0.extendedGamepad != nil }
        // The one used last, when there are several.
        let current = GCController.current
        use(all.first { $0 === current } ?? all.first)
    }

    private func use(_ next: GCController?) {
        guard next !== controller else {
            return
        }
        if let gamepad = controller?.extendedGamepad {
            gamepad.valueChangedHandler = nil
            Self.keepFromSystem(gamepad, false)
        }
        controller = next
        if let gamepad = next?.extendedGamepad {
            Self.keepFromSystem(gamepad, true)
            // Called on the main queue, the controller's `handlerQueue`.
            gamepad.valueChangedHandler = { [weak self] gamepad, _ in
                let state = Self.state(of: gamepad)
                MainActor.assumeIsolated {
                    self?.onState?(state)
                }
            }
            onState?(Self.state(of: gamepad))
        } else {
            onState?(PadState())
        }
        log.info(next == nil ? "No controller on this iPhone" : "A controller is connected to this iPhone")
        onConnectionChange?()
    }

    /// iOS takes some buttons for itself (screenshots, the games overlay); here they belong to the PC.
    private static func keepFromSystem(_ gamepad: GCExtendedGamepad, _ isKept: Bool) {
        for button in [gamepad.buttonMenu, gamepad.buttonOptions, gamepad.buttonHome].compactMap(\.self) {
            button.preferredSystemGestureState = isKept ? .disabled : .enabled
        }
    }

    private nonisolated static func state(of gamepad: GCExtendedGamepad) -> PadState {
        var buttons: PadButtons = []
        func add(_ button: PadButtons, _ input: GCControllerButtonInput?) {
            if input?.isPressed == true {
                buttons.insert(button)
            }
        }
        add(.a, gamepad.buttonA)
        add(.b, gamepad.buttonB)
        add(.x, gamepad.buttonX)
        add(.y, gamepad.buttonY)
        add(.leftShoulder, gamepad.leftShoulder)
        add(.rightShoulder, gamepad.rightShoulder)
        add(.back, gamepad.buttonOptions)
        add(.start, gamepad.buttonMenu)
        add(.guide, gamepad.buttonHome)
        add(.leftStick, gamepad.leftThumbstickButton)
        add(.rightStick, gamepad.rightThumbstickButton)
        add(.up, gamepad.dpad.up)
        add(.down, gamepad.dpad.down)
        add(.left, gamepad.dpad.left)
        add(.right, gamepad.dpad.right)
        return PadState(
            buttons: buttons,
            left: PadStick(x: gamepad.leftThumbstick.xAxis.value, y: gamepad.leftThumbstick.yAxis.value),
            right: PadStick(x: gamepad.rightThumbstick.xAxis.value, y: gamepad.rightThumbstick.yAxis.value),
            leftTrigger: gamepad.leftTrigger.value,
            rightTrigger: gamepad.rightTrigger.value
        )
    }
}
#endif
