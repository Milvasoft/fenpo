#if DEBUG
import FenpoApple
import FenpoCore
import Foundation
import SwiftUI

/// Screens CI opens directly to take simulator screenshots (`-fenpo.screenshot <name>`, see ios/scripts/screenshots.sh).
enum ScreenshotScene: String {
    case home
    case homeUnpaired = "home-unpaired"
    /// Home after the Bluetooth link turned out to reach another PC.
    case homeBluetoothOtherPC = "home-bluetooth-other-pc"
    /// Home after the Bluetooth pairing was deleted on one side.
    case homeBluetoothLost = "home-bluetooth-lost"
    /// Home after the PC forgot this iPhone.
    case homePairingRemoved = "home-pairing-removed"
    /// Home while the PC does not answer.
    case homeUnreachable = "home-unreachable"
    /// Home and Settings with two paired PCs.
    case homeSeveralPCs = "home-several-pcs"
    case settingsSeveralPCs = "settings-several-pcs"
    case transfers
    case pc
    case settings
    case scan
    case developer
    case steps
    /// The Bluetooth step after the user picked a PC with another name.
    case stepsOtherPC = "steps-other-pc"
    case ringing
    case camera
    case touchpad
    case presenter
    case commands
    /// The PC's screen, without a picture.
    case pcScreen = "pc-screen"
    /// The PC asks its user whether the iPhone may see its screen.
    case pcScreenAsking = "pc-screen-asking"
    /// The iPhone as a second screen, which the PC could not add.
    case extraScreen = "extra-screen"
    /// The game controller, with two fingers on it.
    case pad
    case notes
    /// The PC tab while the PC hears the iPhone.
    case phoneMic = "phone-mic"
    /// The commands screen before any were added on the PC.
    case commandsEmpty = "commands-empty"
    /// The PC tab with a PC that lacks new features.
    case pcOlder = "pc-older"
    case transferDetail = "transfer-detail"
    case cameraReady = "camera-ready"
    /// The newest photos, to throw one to the PC.
    case throwPhotos = "throw-photos"
    /// The App Store preview: the screens one after the other, recorded from the simulator.
    case demo

    /// The scene requested by the launch arguments, if any.
    static var current: ScreenshotScene? {
        UserDefaults.standard.string(forKey: "fenpo.screenshot").flatMap(ScreenshotScene.init(rawValue:))
    }

    /// A model that opens this scene.
    @MainActor
    func makeModel() -> AppModel {
        let model = AppModel(session: makeSession())
        switch self {
        case .home, .homeUnpaired, .homeBluetoothOtherPC, .homeBluetoothLost, .homePairingRemoved, .homeUnreachable, .homeSeveralPCs:
            model.selectedTab = .home
        case .transfers:
            model.selectedTab = .transfers
        case .pc:
            model.selectedTab = .pc
        case .settings, .settingsSeveralPCs, .developer:
            model.selectedTab = .settings
        case .scan:
            model.pairingEntry = .scan
        case .steps, .stepsOtherPC:
            model.snapshot = SampleSession.pairedSnapshot()
            model.pairingEntry = .bluetooth(isQuestioned: self == .stepsOtherPC)
        case .ringing:
            model.isRinging = true
        case .camera:
            model.cameraState = .sample
        case .touchpad:
            model.selectedTab = .pc
            model.pcPath = [.touchpad]
        case .presenter:
            model.selectedTab = .pc
            model.pcPath = [.presenter]
        case .commands, .commandsEmpty:
            model.selectedTab = .pc
            model.pcPath = [.commands]
        case .pcOlder:
            model.selectedTab = .pc
        case .phoneMic:
            model.selectedTab = .pc
            model.phoneMic = .sample
        case .pcScreen:
            model.selectedTab = .pc
            model.pcScreenState = PcScreenService.State(phase: .showing)
            model.openPCScreen()
        case .pcScreenAsking:
            model.selectedTab = .pc
            model.pcScreenState = PcScreenService.State(phase: .waitingForUser)
            model.openPCScreen()
        case .extraScreen:
            model.selectedTab = .pc
            model.pcScreenState = PcScreenService.State(phase: .ended(.noExtraScreen), isExtra: true)
            model.openPCScreen(asExtra: true)
        case .pad:
            model.selectedTab = .pc
            model.padState = PadService.State(phase: .open(PadSession.Opened(isController: true, player: 1)))
            model.isPadOpen = true
        case .notes:
            model.selectedTab = .pc
            model.pcPath = [.notes]
        case .cameraReady:
            model.isCameraReadyPresented = true
        case .throwPhotos:
            model.isThrowOpen = true
        case .demo:
            model.selectedTab = .home
            Self.runDemoTour(model)
        case .transferDetail:
            model.selectedTab = .transfers
            if let first = SampleSession.pairedSnapshot().transfers.first {
                model.transfersPath = [TransferRoute(id: first.id)]
            }
        }
        return model
    }

    private func makeSession() -> SampleSession {
        switch self {
        case .homeUnpaired:
            return SampleSession(paired: false)
        case .homeBluetoothOtherPC, .homeBluetoothLost:
            var snapshot = SampleSession.pairedSnapshot()
            snapshot.links.bluetooth = false
            snapshot.bluetoothProblem = self == .homeBluetoothLost ? .pairingLost : .otherPC
            return SampleSession(snapshot: snapshot)
        case .homePairingRemoved:
            var snapshot = SampleSession.pairedSnapshot()
            snapshot.links = .none
            snapshot.pairingRemovedOnPC = true
            return SampleSession(snapshot: snapshot)
        case .homeSeveralPCs, .settingsSeveralPCs:
            return SampleSession(snapshot: SampleSession.severalPCs())
        case .commandsEmpty:
            var snapshot = SampleSession.pairedSnapshot()
            snapshot.commands = []
            return SampleSession(snapshot: snapshot)
        case .pcOlder:
            var snapshot = SampleSession.pairedSnapshot()
            snapshot.commands = []
            snapshot.runsCommands = false
            snapshot.versionGap = .pcIsOlder
            snapshot.offered = []
            return SampleSession(snapshot: snapshot)
        case .homeUnreachable:
            var snapshot = SampleSession.pairedSnapshot()
            snapshot.links = .none
            snapshot.connectionProblem = .pcUnreachable
            snapshot.canWakePC = true
            snapshot.activeTransfers = []
            snapshot.pcMedia = nil
            return SampleSession(snapshot: snapshot)
        default:
            return SampleSession()
        }
    }

    /// Seconds each screen of the demo tour stays; the App Store preview's captions follow the same
    /// steps (design/store/scripts).
    static let demoStep: Duration = .milliseconds(3_500)

    /// Home, Transfers, the webcam screen, the PC tab, the touchpad, the presentation remote and
    /// Settings, `demoStep` each. Home stays longer (3 s more) so the preview's poster frame at 5 s
    /// still shows it.
    @MainActor
    private static func runDemoTour(_ model: AppModel) {
        let steps: [@MainActor (AppModel) -> Void] = [
            { $0.selectedTab = .transfers },
            { $0.isCameraReadyPresented = true },
            { model in
                model.isCameraReadyPresented = false
                model.selectedTab = .pc
            },
            { $0.pcPath = [.touchpad] },
            { $0.pcPath = [.presenter] },
            { model in
                model.pcPath = []
                model.selectedTab = .settings
            },
        ]
        Task { @MainActor in
            try? await Task.sleep(for: .seconds(3))
            for step in steps {
                try? await Task.sleep(for: demoStep)
                withAnimation(.snappy) {
                    step(model)
                }
            }
        }
    }
}
#endif
