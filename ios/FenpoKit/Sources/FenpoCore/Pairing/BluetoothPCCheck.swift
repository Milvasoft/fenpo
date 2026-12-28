/// Whether a Bluetooth link leads to the paired PC. Several Fenpo PCs nearby advertise the same
/// service, and a PC's Bluetooth name can differ from the name it pairs with (long, renamed or
/// localized names). So the name is only a reason to ask the user; the id in the PC's `Hello`,
/// sealed with the pairing's key, is what decides.
public enum BluetoothPCCheck {
    /// What to do with the link.
    public enum Verdict: Equatable, Sendable {
        case proceed

        /// The link leads to another PC, or may lead to one.
        case otherPC
    }

    /// Before the first access to an encrypted characteristic, so iOS does not ask to pair with another PC.
    /// - Parameters:
    ///   - bluetoothName: Name the PC shows over Bluetooth, if any.
    ///   - pairedName: Name from the pairing.
    ///   - isKnownPC: This accessory already answered as the paired PC, or the user said it is the one.
    public static func beforeBonding(bluetoothName: String?, pairedName: String, isKnownPC: Bool) -> Verdict {
        guard !isKnownPC, let bluetoothName else {
            return .proceed
        }
        return PCBluetoothName.matches(bluetoothName: bluetoothName, pairedName: pairedName) ? .proceed : .otherPC
    }

    /// When the PC's `Hello` arrived.
    /// - Parameters:
    ///   - peerID: Device id in the `Hello`; empty from PCs that do not send one.
    ///   - pairedID: Id of the paired PC.
    public static func afterHello(peerID: String, pairedID: String) -> Verdict {
        peerID.isEmpty || peerID == pairedID ? .proceed : .otherPC
    }
}
