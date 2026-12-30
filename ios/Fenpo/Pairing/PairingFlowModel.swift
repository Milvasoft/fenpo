import FenpoApple
import FenpoCore
import Foundation
import Observation

/// Where the pairing flow starts.
enum PairingEntry: Hashable, Identifiable {
    /// At the scanner, for a new pairing.
    case scan

    /// At the Bluetooth step of the current pairing, left for later or broken.
    /// - Parameter isQuestioned: The picked PC may be another one; the user is asked first.
    case bluetooth(isQuestioned: Bool)

    var id: Self {
        self
    }
}

/// State of the pairing flow. One step runs at a time; leaving or starting over cancels it.
@MainActor
@Observable
final class PairingFlowModel {
    enum Stage {
        case scanning
        case setup
    }

    private(set) var stage: Stage
    private(set) var progress: PairingProgress

    /// Name of the PC, once it is known.
    private(set) var pcName: String

    @ObservationIgnored private let pairing: any PairingProviding
    @ObservationIgnored private var scannedCode: String?
    @ObservationIgnored private var usedCode: String?
    @ObservationIgnored private var task: Task<Void, Never>?
    private let log = FenpoLog("Pairing")

    /// Creates the state of a flow that was just opened.
    /// - Parameters:
    ///   - entry: Where to start.
    ///   - pairing: Runs the steps.
    ///   - pcName: Name of the paired PC, for a flow that continues a pairing.
    init(entry: PairingEntry, pairing: any PairingProviding, pcName: String = "") {
        self.pairing = pairing
        self.pcName = pcName
        switch entry {
        case .scan:
            stage = .scanning
            progress = PairingProgress()
        case .bluetooth(let isQuestioned):
            stage = .setup
            progress = .resumedAtBluetooth
            if isQuestioned {
                progress.fail(.bluetooth, .otherPC)
            }
        }
    }

    /// Takes a scanned text. A pairing code starts the setup; anything else leaves the scanner open.
    /// - Parameter text: Contents of a QR code.
    /// - Returns: Why the code cannot be used, or `nil` when it can.
    func accept(_ text: String) -> PairingFailureReason? {
        guard text != usedCode else {
            return .codeExpired
        }
        do {
            pcName = try PairingQRCode(parsing: text).pcName
        } catch {
            return PairingFailureReason(error: error)
        }
        scannedCode = text
        progress = PairingProgress()
        stage = .setup
        runDataChannel()
        return nil
    }

    /// Runs the failed step again.
    func tryAgain() {
        guard let step = progress.current else {
            return
        }
        switch step {
        case .dataChannel:
            if progress.start(.dataChannel) {
                runDataChannel()
            }
        case .bluetooth:
            connectBluetooth(.automatic)
        case .notifications:
            if progress.start(.notifications) {
                run {
                    await self.waitForNotifications()
                }
            }
        }
    }

    /// Runs the Bluetooth step, then waits for notification sharing.
    /// - Parameter choice: Which PC to connect to.
    func connectBluetooth(_ choice: BluetoothChoice) {
        guard progress.start(.bluetooth) else {
            return
        }
        run {
            do {
                try await self.pairing.bondBluetooth(choice)
                guard !Task.isCancelled else {
                    return
                }
                self.progress.complete(.bluetooth)
            } catch {
                self.fail(.bluetooth, error)
                return
            }
            await self.waitForNotifications()
        }
    }

    /// Leaves the current step for later. The pairing stays.
    func skip() {
        guard let step = progress.current else {
            return
        }
        cancel()
        progress.skip(step)
    }

    /// Goes back to the scanner.
    func scanAgain() {
        cancel()
        // The PC may still show the code whose token is used up; the camera would take it at once.
        if progress.isPaired || progress.wait == .approval {
            usedCode = scannedCode
        }
        scannedCode = nil
        stage = .scanning
    }

    /// Stops what still runs; the flow goes away.
    func cancel() {
        task?.cancel()
        task = nil
    }

    private func runDataChannel() {
        guard let scannedCode else {
            return
        }
        // The steps report from any thread; a stream keeps the reports in order.
        let (waits, reports) = AsyncStream.makeStream(of: PairingProgress.Wait.self)
        run {
            let listener = Task {
                for await wait in waits where !Task.isCancelled {
                    self.progress.wait = wait
                }
            }
            defer {
                reports.finish()
                listener.cancel()
            }
            do {
                let pc = try await self.pairing.startDataChannel(scannedCode: scannedCode) { wait in
                    reports.yield(wait)
                }
                guard !Task.isCancelled else {
                    return
                }
                self.pcName = pc.name
                self.progress.complete(.dataChannel)
            } catch {
                self.fail(.dataChannel, error)
            }
        }
    }

    private func waitForNotifications() async {
        do {
            try await pairing.waitForNotificationSharing()
            guard !Task.isCancelled else {
                return
            }
            progress.complete(.notifications)
        } catch {
            fail(.notifications, error)
        }
    }

    private func run(_ work: @escaping @MainActor () async -> Void) {
        task?.cancel()
        task = Task {
            await work()
        }
    }

    private func fail(_ step: PairingProgress.Step, _ error: any Error) {
        guard !Task.isCancelled else {
            return
        }
        log.error("Pairing step \(step) failed: \(String(describing: error))")
        progress.fail(step, PairingFailureReason(error: error))
    }
}
