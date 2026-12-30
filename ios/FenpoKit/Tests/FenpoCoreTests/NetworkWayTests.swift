import FenpoCore
import FenpoProtocol
import Testing

struct NetworkWayTests {
    @Test(arguments: [
        // The home network, also when iOS says little about it.
        ("192.168.1.7", "192.168.1.20", "en0", true, false, .wifi),
        (nil, "192.168.1.20", nil, false, false, .wifi),
        (nil, nil, nil, false, false, .wifi),
        // A VPN by the name of its interface, or by what iOS counts it as.
        ("100.101.102.103", "100.90.1.2", "utun4", false, true, .vpn),
        ("10.8.0.3", "10.8.0.1", "ipsec0", true, false, .vpn),
        ("10.8.0.3", "10.8.0.1", nil, false, true, .vpn),
        ("192.168.1.7", "192.168.1.20", nil, true, true, .wifi),
        // The iPhone's own hotspot, over the air or the cable.
        ("172.20.10.1", "172.20.10.4", "bridge100", false, true, .hotspot),
        (nil, "172.20.10.4", nil, false, true, .hotspot),
        // Both are guests of another phone, or the network only looks like it.
        ("172.20.10.3", "172.20.10.4", "en0", true, false, .wifi),
        ("172.20.10.1", "172.20.10.200", "en0", true, false, .wifi),
        ("172.20.10.1", "172.20.10", "en0", true, false, .wifi),
        ("172.20.10.1", "172.20.10.4.5", "en0", true, false, .wifi),
    ] as [(String?, String?, String?, Bool, Bool, NetworkWay)])
    func ways(local: String?, remote: String?, interface: String?, usesWiFi: Bool, usesOther: Bool, way: NetworkWay) {
        #expect(NetworkWay.find(local: local, remote: remote, interface: interface, usesWiFi: usesWiFi, usesOther: usesOther) == way)
    }

    @Test
    func aVPNCanReplaceWiFi() {
        #expect(ConnectionProblem.find(links: .none, failures: [.unreachable], hasWiFi: false, isBluetoothOff: false, hasVPN: true) == .pcUnreachable)
        #expect(ConnectionProblem.find(links: .none, failures: [.unreachable], hasWiFi: false, isBluetoothOff: true, hasVPN: true) == .pcUnreachable)
        // An attempt was not made yet: nothing to say, whatever the network is.
        #expect(ConnectionProblem.find(links: .none, failures: nil, hasWiFi: false, isBluetoothOff: true, hasVPN: true) == nil)
    }

    @Test
    func announcedAddressesAreCheckedAndLimited() {
        let announced = ["192.168.1.20:47110", "nonsense", "192.168.1.20:47110", "", "172.20.10.2:47110", "100.90.1.2:47110"]
        #expect(PCAddresses.known(from: announced) == ["192.168.1.20:47110", "172.20.10.2:47110", "100.90.1.2:47110"])
        #expect(PCAddresses.known(from: (0..<500).map { "10.0.\($0 / 250).\($0 % 250):47110" }).count == PCAddresses.limit)
        #expect(PCAddresses.known(from: []).isEmpty)
    }
}

struct SecondHelloTests {
    @Test
    func aNameIsOneShortLine() {
        #expect(PCName.usable(nil) == nil)
        #expect(PCName.usable(" \n ") == nil)
        #expect(PCName.usable(" OFFICE\nPC ") == "OFFICE PC")
        #expect(PCName.usable(String(repeating: "a", count: 500))?.count == PCName.maxLength)
    }
    @Test
    func anotherHelloChangesWhatBothCanDo() throws {
        let local = Handshake.makeHello(deviceID: "phone", deviceName: "iPhone", appVersion: "1.0")
        var remote = Fenpo_V1_Hello()
        remote.deviceID = "pc"
        remote.deviceName = "OFFICE"
        remote.protocolVersions = [1]
        remote.capabilities = [.clipboard]
        #expect(try !Handshake.negotiate(local: local, remote: remote).supports(.pcInput))
        remote.capabilities = [.clipboard, .pcInput]
        remote.deviceName = "HOME"
        let session = try Handshake.negotiate(local: local, remote: remote)
        #expect(session.supports(.pcInput))
        #expect(session.peerName == "HOME")
    }
}
