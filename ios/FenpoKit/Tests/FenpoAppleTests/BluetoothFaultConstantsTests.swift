import CoreBluetooth
import FenpoCore
import Testing

/// FenpoCore spells out CoreBluetooth's error domains and codes; they must stay the same.
struct BluetoothFaultConstantsTests {
    @Test
    func constantsMatchCoreBluetooth() {
        #expect(BluetoothFault.connectionDomain == CBErrorDomain)
        #expect(BluetoothFault.attributeDomain == CBATTErrorDomain)
        #expect(BluetoothFault.pairingRemovedCode == CBError.Code.peerRemovedPairingInformation.rawValue)

        let refused: [CBATTError.Code] = [.insufficientAuthentication, .insufficientAuthorization, .insufficientEncryptionKeySize, .insufficientEncryption]
        #expect(BluetoothFault.accessRefusedCodes == Set(refused.map(\.rawValue)))
    }
}
