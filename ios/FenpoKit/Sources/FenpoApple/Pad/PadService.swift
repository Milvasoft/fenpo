#if os(iOS)
import FenpoCore
import FenpoProtocol
import Foundation

/// The phone as the PC's game controller while its screen is open (protocol/README.md, "The phone as a
/// game controller"): the fingers on the screen, and a real controller connected to this iPhone.
@MainActor
public final class PadService {
    /// What the screen shows about it.
    public struct State: Equatable, Sendable {
        /// Where it stands.
        public var phase: PadSession.Phase

        /// A real controller is connected to this iPhone; what is pressed on it goes to the PC as well.
        public var hasRealController: Bool

        /// Creates a state.
        public init(phase: PadSession.Phase = .off, hasRealController: Bool = false) {
            self.phase = phase
            self.hasRealController = hasRealController
        }
    }

    /// The state now.
    public var state: State {
        State(phase: session.phase, hasRealController: controller.isConnected)
    }

    /// Called when `state` changes.
    public var onChange: (() -> Void)?

    private static let answerLimit: Duration = .seconds(6)
    /// How often it is looked whether the PC has to hear again of what is held.
    private static let heartbeat: Duration = .milliseconds(150)
    private let wifi: WiFiChannel
    private let controller = RealController()
    private let shaker = PadShaker()
    private var session = PadSession()
    private var pacer = PadPacer()
    /// What the fingers hold, and what is held on the real controller.
    private var fingers = PadState()
    private var held = PadState()
    /// One entry is enough: it says that there may be something to send.
    private var wake: AsyncStream<Void>.Continuation?
    private var sending: Task<Void, Never>?
    private var beating: Task<Void, Never>?
    private var answerTimer: Task<Void, Never>?
    private let log = FenpoLog("Pad")

    /// Creates the service.
    /// - Parameter wifi: Control channel; everything goes over it.
    public init(wifi: WiFiChannel) {
        self.wifi = wifi
        controller.onState = { [weak self] state in
            self?.held = state
            self?.changed()
        }
        controller.onConnectionChange = { [weak self] in
            guard let self else {
                return
            }
            shaker.use(controller.haptics)
            onChange?()
        }
    }

    /// The user opened the screen, or tries again.
    public func begin() {
        guard FeatureAccess.isAvailable(.pad) else {
            return
        }
        controller.start()
        perform(session.begin(isConnected: wifi.state == .connected))
        Task {
            try? await wifi.connectIfNeeded()
        }
    }

    /// The user closed the screen.
    public func end() {
        fingers = PadState()
        held = PadState()
        pacer = PadPacer()
        controller.stop()
        perform(session.end())
    }

    /// The fingers on the screen hold something else.
    /// - Parameter state: What they hold now.
    public func hold(_ state: PadState) {
        fingers = state
        changed()
    }

    /// Handles the PC's messages about the controller; returns whether it took the message.
    /// - Parameter envelope: Message from a channel.
    func handle(_ envelope: Fenpo_V1_Envelope) -> Bool {
        switch envelope.body {
        case .padStatus(let status):
            log.info("Controller: \(String(describing: status.result)), \(String(describing: status.mode))\(status.controllerMissing ? ", no driver" : "")")
            let wasAsking = session.phase == .asking
            session.pcSaid(status)
            if wasAsking, session.isOpen {
                pacer.startOver()
            }
            perform([])
            return true
        case .padRumble(let rumble):
            if session.isOpen {
                shaker.shake(PadShake(rumble))
            }
            return true
        default:
            return false
        }
    }

    /// The connection to the PC is up.
    func connected() {
        perform(session.connected())
    }

    /// The session goes on over another connection: what was let go of meanwhile is not sent again, so the PC
    /// hears how it stands now.
    func sessionWentOn() {
        if session.isOpen {
            send(.padState(fingers.joined(with: held).message))
        }
    }

    /// The connection to the PC closed.
    func disconnected() {
        session.disconnected()
        perform([])
    }

    /// Fenpo came to the front.
    func appBecameActive() {
        perform(session.comeBack(isConnected: wifi.state == .connected))
    }

    /// Fenpo went to the background, where it gets neither touches nor buttons.
    func appEnteredBackground() {
        fingers = PadState()
        held = PadState()
        pacer.set(PadState())
        perform(session.leave())
    }

    // MARK: - Private

    private func perform(_ actions: [PadSession.Action]) {
        if session.phase != .asking {
            answerTimer?.cancel()
            answerTimer = nil
        }
        for action in actions {
            switch action {
            case .open:
                var request = Fenpo_V1_PadOpen()
                request.wanted = .controller
                send(.padOpen(request))
                waitForAnswer()
            case .close:
                send(.padClose(Fenpo_V1_PadClose()))
            }
        }
        if session.isOpen {
            startSending()
        } else {
            stopSending()
        }
        onChange?()
    }

    private func waitForAnswer() {
        answerTimer?.cancel()
        answerTimer = Task { [weak self] in
            try? await Task.sleep(for: Self.answerLimit)
            guard let self, !Task.isCancelled else {
                return
            }
            perform(session.unanswered())
        }
    }

    private func send(_ body: Fenpo_V1_Envelope.OneOf_Body) {
        let wifi = wifi
        Task {
            _ = try? await wifi.send(body)
        }
    }

    private func changed() {
        pacer.set(fingers.joined(with: held))
        wake?.yield()
    }

    /// One message after the other: while the network is slow the newest state waits, not a queue of old ones.
    private func startSending() {
        guard sending == nil else {
            return
        }
        let (stream, wake) = AsyncStream<Void>.makeStream(bufferingPolicy: .bufferingNewest(1))
        self.wake = wake
        sending = Task { [weak self] in
            for await _ in stream {
                await self?.sendWhatIsDue()
            }
        }
        beating = Task {
            while !Task.isCancelled {
                wake.yield()
                try? await Task.sleep(for: Self.heartbeat)
            }
        }
    }

    private func stopSending() {
        beating?.cancel()
        beating = nil
        wake?.finish()
        wake = nil
        sending?.cancel()
        sending = nil
        shaker.stop()
    }

    private func sendWhatIsDue() async {
        while session.isOpen, !Task.isCancelled {
            if let state = pacer.next(at: .now) {
                // A failed message means a closed connection, which `disconnected` says.
                _ = try? await wifi.send(.padState(state.message))
            } else if let pause = pacer.pause(at: .now) {
                try? await Task.sleep(for: pause, tolerance: .milliseconds(1))
            } else {
                return
            }
        }
    }
}
#endif
