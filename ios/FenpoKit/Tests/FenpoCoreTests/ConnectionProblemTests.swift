import FenpoCore
import Foundation
import Testing

struct ConnectionProblemTests {
    @Test
    func disconnectedOnPurposeComesFirst() throws {
        #expect(ConnectionProblem.find(links: .none, failures: nil, hasWiFi: true, isBluetoothOff: false, isPaused: true) == .paused)
        #expect(ConnectionProblem.find(links: .none, failures: [.localNetworkDenied], hasWiFi: false, isBluetoothOff: true, isPaused: true) == .paused)

        let name = "pause-\(UUID().uuidString)"
        let defaults = try #require(UserDefaults(suiteName: name))
        defer {
            defaults.removePersistentDomain(forName: name)
        }
        let pause = ConnectionPause(defaults: defaults)
        #expect(!pause.isOn)
        pause.set(true)
        #expect(ConnectionPause(defaults: defaults).isOn)
        pause.set(false)
        #expect(!pause.isOn)
    }

    static let up = ChannelLinks(bluetooth: false, wifi: true, usb: false)
    static let bluetoothOnly = ChannelLinks(bluetooth: true, wifi: false, usb: false)

    @Test
    func nothingToSayWhileConnectedOrLooking() {
        #expect(ConnectionProblem.find(links: Self.up, failures: [.unreachable], hasWiFi: true, isBluetoothOff: true) == nil)
        #expect(ConnectionProblem.find(links: .none, failures: nil, hasWiFi: false, isBluetoothOff: true) == nil)
    }

    @Test
    func bluetoothAloneIsFineUnlessThePermissionIsMissing() {
        #expect(ConnectionProblem.find(links: Self.bluetoothOnly, failures: [.unreachable], hasWiFi: false, isBluetoothOff: false) == nil)
        #expect(ConnectionProblem.find(links: Self.bluetoothOnly, failures: [.unreachable, .localNetworkDenied], hasWiFi: true, isBluetoothOff: false) == .localNetworkDenied)
    }

    @Test(arguments: [
        ([.unreachable], true, false, .pcUnreachable),
        ([.unreachable], nil, true, .pcUnreachable),
        ([], true, false, .pcUnreachable),
        ([.unreachable, .wrongCertificate], true, false, .otherDevice),
        ([.unreachable], false, false, .noWiFi),
        ([.wrongCertificate], false, false, .noWiFi),
        ([.unreachable], false, true, .offline),
        ([.localNetworkDenied], true, true, .localNetworkDenied),
    ] as [([AddressFailure], Bool?, Bool, ConnectionProblem)])
    func reasons(failures: [AddressFailure], hasWiFi: Bool?, isBluetoothOff: Bool, problem: ConnectionProblem) {
        #expect(ConnectionProblem.find(links: .none, failures: failures, hasWiFi: hasWiFi, isBluetoothOff: isBluetoothOff) == problem)
    }

    @Test
    func theSnapshotLooksForThePCUntilThereIsAReason() {
        var snapshot = SampleSession.pairedSnapshot()
        #expect(!snapshot.isLookingForPC)
        snapshot.links = .none
        #expect(snapshot.isLookingForPC)
        snapshot.connectionProblem = .pcUnreachable
        #expect(!snapshot.isLookingForPC)
        snapshot.connectionProblem = nil
        snapshot.pairingRemovedOnPC = true
        #expect(!snapshot.isLookingForPC)
        #expect(!SessionSnapshot.unpaired.isLookingForPC)
    }
}

struct SetupAbilityTests {
    @Test
    func everythingWorksAfterAllSteps() {
        var progress = PairingProgress()
        for step in PairingProgress.Step.allCases {
            progress.complete(step)
        }
        #expect(progress.working == [.files, .background, .notifications])
        #expect(progress.missing.isEmpty)
    }

    @Test
    func aStepLeftForLaterIsNotPromised() {
        var progress = PairingProgress.resumedAtBluetooth
        progress.skip(.bluetooth)
        #expect(progress.isFinished)
        #expect(progress.working == [.files])
        #expect(progress.missing == [.background, .notifications])

        progress = PairingProgress.resumedAtBluetooth
        progress.complete(.bluetooth)
        progress.skip(.notifications)
        #expect(progress.working == [.files, .background])
        #expect(progress.missing == [.notifications])
    }
}
