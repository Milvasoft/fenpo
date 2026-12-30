import FenpoCore
import FenpoProtocol
import Testing

struct SoundBufferTests {
    /// Frames whose left sample counts up from `start` and whose right one is its negative.
    func packet(from start: Int, frames: Int) -> [UInt8] {
        (start..<(start + frames)).flatMap { number -> [UInt8] in
            let left = UInt16(bitPattern: Int16(number))
            let right = UInt16(bitPattern: Int16(-number))
            return [UInt8(left & 0xFF), UInt8(left >> 8), UInt8(right & 0xFF), UInt8(right >> 8)]
        }
    }

    func read(_ buffer: inout SoundBuffer, _ frames: Int) -> [Int] {
        var numbers: [Int] = []
        let given = buffer.read(frames) { place, left, right in
            #expect(place == numbers.count)
            #expect(left == -right)
            numbers.append(Int((left * 32_768).rounded()))
        }
        #expect(given == numbers.count)
        return numbers
    }

    @Test
    func playsInOrderOnceEnoughIsInHand() {
        var buffer = SoundBuffer()
        #expect(read(&buffer, 480).isEmpty)
        for number in 0..<4 {
            buffer.push(packet(from: number * 960, frames: 960))
        }
        #expect(read(&buffer, 480).isEmpty)
        buffer.push(packet(from: 4 * 960, frames: 960))
        #expect(buffer.count == SoundBuffer.target)
        #expect(read(&buffer, 480) == Array(0..<480))
        #expect(read(&buffer, 480) == Array(480..<960))
        #expect(buffer.dropped == 0)
    }

    @Test
    func aShortSoundIsHeardToo() {
        var buffer = SoundBuffer()
        buffer.push(packet(from: 1, frames: 960))
        var waited = 0
        while waited < SoundBuffer.target {
            #expect(read(&buffer, 480).isEmpty)
            waited += 480
        }
        #expect(read(&buffer, 2_000) == Array(1...960))
        // Empty again: the next sound waits again.
        #expect(read(&buffer, 480).isEmpty)
        buffer.push(packet(from: 1, frames: 960))
        #expect(read(&buffer, 480).isEmpty)
    }

    @Test
    func theOldestGoesWhenTooMuchIsInHand() {
        var buffer = SoundBuffer()
        for number in 0..<11 {
            buffer.push(packet(from: number * 960, frames: 960))
        }
        #expect(buffer.count == SoundBuffer.target)
        #expect(buffer.dropped == 11 * 960 - SoundBuffer.target)
        // What is left are the newest frames, across the end of the ring.
        #expect(read(&buffer, 10_000) == Array((11 * 960 - SoundBuffer.target)..<(11 * 960)))
    }

    @Test
    func oddAndHugePacketsDoNoHarm() {
        var buffer = SoundBuffer()
        buffer.push([])
        buffer.push([1, 2, 3])
        #expect(buffer.count == 0)
        buffer.push(packet(from: 7, frames: 1) + [9, 9, 9])
        #expect(buffer.count == 1)
        buffer.push(packet(from: 0, frames: 30_000))
        #expect(buffer.count == SoundBuffer.limit)
        #expect(read(&buffer, 100_000) == Array((30_000 - SoundBuffer.limit)..<30_000))
        buffer.push(packet(from: 0, frames: 960))
        buffer.clear()
        #expect(buffer.count == 0)
    }
}

struct PcSoundSessionTests {
    @Test
    func theUserStartsAndStops() {
        var session = PcSoundSession()
        #expect(session.turnOff().isEmpty)
        #expect(session.turnOn() == [.tell(true)])
        #expect(session.turnOn().isEmpty)
        #expect(session.phase == .asking)
        #expect(session.pcSaid(isOn: true, id: "s1") == [.open("s1")])
        #expect(session.phase == .opening)
        session.opened("other")
        #expect(session.phase == .opening)
        session.opened("s1")
        #expect(session.phase == .playing)
        // The same message again opens nothing twice.
        #expect(session.pcSaid(isOn: true, id: "s1").isEmpty)
        #expect(session.turnOff() == [.close, .tell(false)])
        #expect(session.phase == .off)
        #expect(session.ended("s1", isFault: true).isEmpty)
    }

    @Test
    func thePCStartsAndStops() {
        var session = PcSoundSession()
        #expect(session.pcSaid(isOn: true, id: "s1") == [.open("s1")])
        session.opened("s1")
        #expect(session.pcSaid(isOn: true, id: "s2") == [.close, .open("s2")])
        #expect(session.ended("s1", isFault: true).isEmpty)
        #expect(session.pcSaid(isOn: false, id: "") == [.close])
        #expect(session.pcSaid(isOn: false, id: "").isEmpty)
    }

    @Test
    func whatFailsIsReportedOnce() {
        var session = PcSoundSession()
        _ = session.turnOn()
        #expect(session.pcSaid(isOn: false, id: "") == [.close, .report])
        _ = session.turnOn()
        #expect(session.unanswered() == [.tell(false), .report])
        #expect(session.unanswered().isEmpty)
        _ = session.pcSaid(isOn: true, id: "s1")
        #expect(session.unanswered().isEmpty)
        #expect(session.ended("s1", isFault: true) == [.close, .tell(false), .report])
        _ = session.pcSaid(isOn: true, id: "s2")
        #expect(session.ended("s2", isFault: false) == [.close])
    }

    @Test
    func aLostConnectionEndsIt() {
        var session = PcSoundSession()
        #expect(session.disconnected().isEmpty)
        _ = session.pcSaid(isOn: true, id: "s1")
        #expect(session.disconnected() == [.close])
        #expect(session.phase == .off)
    }

    @Test
    func aStrangeIDIsNotOpened() {
        var session = PcSoundSession()
        #expect(session.pcSaid(isOn: true, id: "").isEmpty)
        #expect(session.pcSaid(isOn: true, id: String(repeating: "x", count: 1_000)).isEmpty)
        #expect(session.phase == .off)
    }
}

struct StreamPacketDecoderTests {
    @Test
    func readsPacketsInAnyChunking() throws {
        var packet = Fenpo_V1_StreamPacket()
        packet.track = .audio
        packet.ptsUs = 20_000
        packet.data = .init([1, 2, 3, 4])
        let bytes = try EnvelopeFraming.frame(try packet.serializedBytes())
        var decoder = StreamPacketDecoder()
        var packets: [Fenpo_V1_StreamPacket] = []
        for byte in bytes + bytes {
            packets += try decoder.append([byte])
        }
        #expect(packets == [packet, packet])
    }

    @Test
    func refusesWhatIsNoPacket() {
        var decoder = StreamPacketDecoder()
        #expect(throws: (any Error).self) {
            try decoder.append([0xFF, 0xFF, 0xFF, 0xFF])
        }
        var other = StreamPacketDecoder()
        #expect(throws: (any Error).self) {
            try other.append([0, 0, 0, 2, 0xFF, 0xFF])
        }
    }
}

struct OfferedFeaturesTests {
    @Test
    func onlyWhatBothHaveIsOffered() throws {
        let local = Handshake.makeHello(deviceID: "phone", deviceName: "iPhone", appVersion: "1.0")
        var remote = Fenpo_V1_Hello()
        remote.deviceID = "pc"
        remote.protocolVersions = [1]
        remote.capabilities = [.clipboard]
        #expect(OfferedFeatures.find(in: nil, hasWiFi: true).isEmpty)
        #expect(OfferedFeatures.find(in: try Handshake.negotiate(local: local, remote: remote), hasWiFi: true).isEmpty)
        // What Fenpo for Windows sends: it never lists the sound itself, and its screen only while allowed.
        remote.capabilities = [.clipboard, .notes, .pcLoad, .transferPause]
        var session = try Handshake.negotiate(local: local, remote: remote)
        #expect(OfferedFeatures.find(in: session, hasWiFi: true) == [.pcSound, .phoneMic, .notes, .pcLoad])
        #expect(OfferedFeatures.find(in: session, hasWiFi: false) == [.pcLoad])
        #expect(PCScreenAccess.find(in: nil, hasWiFi: true) == .noWiFi)
        #expect(PCScreenAccess.find(in: session, hasWiFi: false) == .noWiFi)
        #expect(PCScreenAccess.find(in: session, hasWiFi: true) == .off)
        remote.capabilities.append(.pcScreenAsk)
        session = try Handshake.negotiate(local: local, remote: remote)
        #expect(PCScreenAccess.find(in: session, hasWiFi: true) == .ask)
        remote.capabilities.append(.pcScreen)
        session = try Handshake.negotiate(local: local, remote: remote)
        #expect(OfferedFeatures.find(in: session, hasWiFi: true).contains(.pcScreen))
        #expect(PCScreenAccess.find(in: session, hasWiFi: true) == .ready)
    }

    @Test
    func theControllerIsOfferedWhileThePCAllowsIt() throws {
        let local = Handshake.makeHello(deviceID: "phone", deviceName: "iPhone", appVersion: "1.0")
        var remote = Fenpo_V1_Hello()
        remote.deviceID = "pc"
        remote.protocolVersions = [1]
        remote.capabilities = [.pad]
        #expect(OfferedFeatures.find(in: try Handshake.negotiate(local: local, remote: remote), hasWiFi: true) == [.pad])
        #expect(OfferedFeatures.find(in: try Handshake.negotiate(local: local, remote: remote), hasWiFi: false).isEmpty)
    }

    @Test
    func whatIOSCannotDoIsNeverOffered() {
        #expect(Set(Handshake.phoneCapabilities).isDisjoint(with: [.phoneInput, .phoneSound, .phoneSettings]))
    }
}
