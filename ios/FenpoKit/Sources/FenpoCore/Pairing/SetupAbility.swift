/// What Fenpo can do after the setup, for the result screen: only what was set up is promised.
public enum SetupAbility: Equatable, Sendable, CaseIterable {
    /// Files, photos and the camera, over Wi-Fi.
    case files

    /// Clipboard, lock and remote, also with Fenpo in the background, over Bluetooth.
    case background

    /// The iPhone's notifications on the PC.
    case notifications

    /// The step that brings it.
    public var step: PairingProgress.Step {
        switch self {
        case .files:
            .dataChannel
        case .background:
            .bluetooth
        case .notifications:
            .notifications
        }
    }
}

extension PairingProgress {
    /// What works now.
    public var working: [SetupAbility] {
        SetupAbility.allCases.filter { state(of: $0.step) == .done }
    }

    /// What does not work until a step left for later is done.
    public var missing: [SetupAbility] {
        SetupAbility.allCases.filter { state(of: $0.step) != .done }
    }
}
