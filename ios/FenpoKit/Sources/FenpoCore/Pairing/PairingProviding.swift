/// Which PC the Bluetooth step connects to.
public enum BluetoothChoice: Equatable, Sendable {
    /// The one from before when there is one, else the one the user picks.
    case automatic

    /// The picked one although its name differs: the user says it is the right PC.
    case confirmed

    /// Another one: the picked PC is given up and the user picks again.
    case another
}

/// Runs the pairing steps. The real implementation sits on the TLS and BLE channels; `SamplePairing` stands in until then.
/// Every step can be cancelled, and fails with an error `PairingFailureReason` can read.
public protocol PairingProviding: Sendable {
    /// Opens the TLS data channel and exchanges `PairingRequest` / `PairingResult`.
    /// There is no numeric fallback code (DECISIONS #39); without the QR there is no fingerprint to pin.
    /// - Parameters:
    ///   - scannedCode: Contents of the QR code on the PC (`fenpo://pair?...`).
    ///   - onWait: Called, in order, with what the step waits for.
    /// - Returns: The PC that accepted the pairing.
    func startDataChannel(scannedCode: String, onWait: @escaping @Sendable (PairingProgress.Wait) -> Void) async throws -> PairedPC

    /// Bonds over Bluetooth through AccessorySetupKit.
    /// - Parameter choice: Which PC to connect to.
    func bondBluetooth(_ choice: BluetoothChoice) async throws

    /// Waits until the PC reports `PcStatus.notifications_subscribed`.
    func waitForNotificationSharing() async throws
}

/// Pairing that always succeeds after short pauses, for previews and until the channels exist.
public struct SamplePairing: PairingProviding {
    /// Creates a sample pairing.
    public init() {
    }

    public func startDataChannel(scannedCode: String, onWait: @escaping @Sendable (PairingProgress.Wait) -> Void) async throws -> PairedPC {
        onWait(.approval)
        try await Task.sleep(for: .milliseconds(800))
        return SampleSession.pairedSnapshot().pc ?? PairedPC(id: "sample-pc", name: "BUGRA-PC", systemName: "Windows 11")
    }

    public func bondBluetooth(_ choice: BluetoothChoice) async throws {
        try await Task.sleep(for: .milliseconds(1_200))
    }

    public func waitForNotificationSharing() async throws {
        try await Task.sleep(for: .milliseconds(1_500))
    }
}
