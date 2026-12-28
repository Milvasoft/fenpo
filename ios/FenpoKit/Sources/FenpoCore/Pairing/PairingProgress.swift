/// Progress of the steps after the QR code is scanned: data channel, Bluetooth bond, notification sharing.
///
/// The first step makes the pairing valid. The other two can be skipped and done later.
public struct PairingProgress: Equatable, Sendable {
    /// A pairing step, in the order they run.
    public enum Step: CaseIterable, Sendable {
        /// TLS data channel over Wi-Fi.
        case dataChannel

        /// Bluetooth bond through AccessorySetupKit.
        case bluetooth

        /// iOS asks whether to share notifications with the PC.
        case notifications
    }

    /// State of a single step.
    public enum State: Equatable, Sendable {
        case queued

        /// Waits for the user to start it.
        case ready
        case inProgress
        case done
        case failed(PairingFailureReason)

        /// Left for later by the user.
        case skipped
    }

    /// What the data channel step waits for.
    public enum Wait: Equatable, Sendable {
        /// Looking for the PC at its addresses.
        case connecting

        /// iOS holds the connection back until local network access is allowed.
        case localNetwork

        /// The PC asks its user.
        case approval
    }

    /// What the data channel step waits for now.
    public var wait: Wait = .connecting

    private var states: [Step: State]

    /// Starts with the data channel in progress and the rest queued.
    public init() {
        states = [.dataChannel: .inProgress, .bluetooth: .queued, .notifications: .queued]
    }

    /// Continues a pairing whose Bluetooth step was left for later.
    public static var resumedAtBluetooth: PairingProgress {
        var progress = PairingProgress()
        progress.complete(.dataChannel)
        return progress
    }

    /// State of the given step.
    /// - Parameter step: Step to look up.
    public func state(of step: Step) -> State {
        states[step] ?? .queued
    }

    /// The first step that still needs something, or `nil` when everything is done or skipped.
    public var current: Step? {
        Step.allCases.first { state(of: $0) != .done && state(of: $0) != .skipped }
    }

    /// Nothing is left to do.
    public var isFinished: Bool {
        current == nil
    }

    /// The PC accepted: the pairing stays, whatever happens to the other steps.
    public var isPaired: Bool {
        state(of: .dataChannel) == .done
    }

    /// Why the current step failed, if it did.
    public var failure: PairingFailureReason? {
        guard let current, case .failed(let reason) = state(of: current) else {
            return nil
        }
        return reason
    }

    /// Whether the current step failed and can run again without a new code.
    public var canTryAgain: Bool {
        guard let failure else {
            return false
        }
        return current != .dataChannel || failure.keepsCode
    }

    /// Marks a step done and moves on: Bluetooth waits for the user, notification sharing starts by itself.
    /// - Parameter step: Step that finished.
    public mutating func complete(_ step: Step) {
        states[step] = .done
        if let next = current, state(of: next) == .queued {
            states[next] = next == .bluetooth ? .ready : .inProgress
        }
    }

    /// Marks a step failed.
    /// - Parameters:
    ///   - step: Step that failed.
    ///   - reason: Why.
    public mutating func fail(_ step: Step, _ reason: PairingFailureReason) {
        states[step] = .failed(reason)
    }

    /// Starts a step that waits for the user, or a failed one that can run again.
    /// - Parameter step: Step to start.
    /// - Returns: Whether it runs now.
    @discardableResult
    public mutating func start(_ step: Step) -> Bool {
        guard step == current, state(of: step) == .ready || canTryAgain else {
            return false
        }
        wait = .connecting
        states[step] = .inProgress
        return true
    }

    /// Leaves a step for later. Without Bluetooth there is no notification sharing either.
    /// - Parameter step: Bluetooth or notifications; the data channel cannot be skipped.
    public mutating func skip(_ step: Step) {
        guard isPaired, step != .dataChannel, state(of: step) != .done else {
            return
        }
        states[step] = .skipped
        if step == .bluetooth {
            states[.notifications] = .skipped
        }
    }
}
