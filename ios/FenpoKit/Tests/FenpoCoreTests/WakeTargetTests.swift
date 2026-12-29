import FenpoCore
import FenpoProtocol
import Foundation
import Testing

struct WakeTargetTests {
    func message(mac: [UInt8] = [0xAA, 1, 2, 3, 4, 5], address: String = "192.168.1.20") -> Fenpo_V1_WakeTarget {
        var message = Fenpo_V1_WakeTarget()
        message.mac = Data(mac)
        message.address = address
        message.broadcast = "192.168.1.255"
        return message
    }

    @Test
    func thePacketRepeatsTheAddress() throws {
        let packet = try #require(WakeTarget(message())).packet
        #expect(packet.count == 102)
        #expect(packet.prefix(6).allSatisfy { $0 == 0xFF })
        for index in 0..<16 {
            #expect(Array(packet[(6 + index * 6)..<(12 + index * 6)]) == [0xAA, 1, 2, 3, 4, 5])
        }
    }

    @Test(arguments: ["", "192.168.1", "192.168.1.256", "192.168.1.1.1", "255.255.255.255", "224.0.0.1", "127.0.0.1", "0.0.0.0", "a.b.c.d", "+1.2.3.4", "fe80::1", "192.168..1"])
    func refusesOtherAddresses(address: String) {
        #expect(WakeTarget(message(address: address)) == nil)
    }

    @Test
    func refusesOtherHardwareAddresses() {
        #expect(WakeTarget(message(mac: [1, 2, 3])) == nil)
        #expect(WakeTarget(message(mac: [0, 0, 0, 0, 0, 0])) == nil)
        #expect(WakeTarget(message(address: "10.0.0.7")) != nil)
    }
}
