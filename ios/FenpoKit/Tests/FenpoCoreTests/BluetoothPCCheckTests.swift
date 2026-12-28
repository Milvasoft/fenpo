import FenpoCore
import Testing

struct BluetoothPCCheckTests {
    @Test(arguments: [
        ("BUGRAKOSEN", false, .proceed),
        ("Living room", false, .otherPC),
        // Renamed after pairing: the accessory is known, its name no longer matters.
        ("Living room", true, .proceed),
        (nil, false, .proceed),
        (nil, true, .proceed),
    ] as [(String?, Bool, BluetoothPCCheck.Verdict)])
    func nameOnlyMattersForANewAccessory(bluetoothName: String?, isKnownPC: Bool, verdict: BluetoothPCCheck.Verdict) {
        #expect(BluetoothPCCheck.beforeBonding(bluetoothName: bluetoothName, pairedName: "BUGRAKOSEN", isKnownPC: isKnownPC) == verdict)
    }

    @Test(arguments: [
        ("pc-1", .proceed),
        ("", .proceed),
        ("pc-2", .otherPC),
    ] as [(String, BluetoothPCCheck.Verdict)])
    func theHelloDecides(peerID: String, verdict: BluetoothPCCheck.Verdict) {
        #expect(BluetoothPCCheck.afterHello(peerID: peerID, pairedID: "pc-1") == verdict)
    }
}
