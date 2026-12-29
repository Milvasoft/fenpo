import FenpoCore
import FenpoProtocol
import Testing

struct VersionGapTests {
    func gap(_ capabilities: [Fenpo_V1_Capability]) throws -> VersionGap? {
        let local = Handshake.makeHello(deviceID: "phone", deviceName: "iPhone", appVersion: "1.0")
        var remote = Fenpo_V1_Hello()
        remote.deviceID = "pc"
        remote.platform = .windows
        remote.appVersion = "0.9.0"
        remote.protocolVersions = [1]
        remote.capabilities = capabilities
        let session = try Handshake.negotiate(local: local, remote: remote)
        #expect(session.peerAppVersion == "0.9.0")
        #expect(session.peerCapabilities == Set(capabilities))
        return VersionGap.find(in: session)
    }

    @Test
    func theSideThatLacksSomethingIsNamed() throws {
        let released: [Fenpo_V1_Capability] = [.clipboard, .fileTransfer, .photos, .camera]
        #expect(try gap(released) == .pcIsOlder)
        #expect(try gap(released + [.photoBackup]) == .pcIsOlder)
        #expect(try gap(released + [.photoBackup, .pcCommands]) == .pcIsOlder)
        let newest = released + [.photoBackup, .pcCommands, .notes, .pcLoad, .transferPause]
        #expect(try gap(newest) == nil)
        #expect(try gap(newest + [.UNRECOGNIZED(99)]) == .phoneIsOlder)
        // What only another kind of phone offers says nothing about versions.
        #expect(try gap(newest + [.notificationMirror]) == nil)
        // The PC's screen comes and goes with a setting on the PC.
        #expect(try gap(newest + [.pcScreen]) == nil)
    }
}
