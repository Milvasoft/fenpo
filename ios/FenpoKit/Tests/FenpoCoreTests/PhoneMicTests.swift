import FenpoCore
import FenpoProtocol
import Foundation
import Testing

struct PhoneMicSessionTests {
    func states(_ actions: [PhoneMicSession.Action]) -> [Fenpo_V1_ScreenState] {
        actions.compactMap {
            if case .tell(let status) = $0 {
                status.state
            } else {
                nil
            }
        }
    }

    func told(_ actions: [PhoneMicSession.Action]) -> Fenpo_V1_PhoneMicStatus? {
        actions.compactMap {
            if case .tell(let status) = $0 {
                status
            } else {
                nil
            }
        }.last
    }

    func running() -> PhoneMicSession {
        var session = PhoneMicSession()
        _ = session.turnOn()
        _ = session.permission(true, id: "s")
        _ = session.listening("s")
        _ = session.opened("s")
        return session
    }

    @Test
    func theUserStartsAndStopsIt() {
        var session = PhoneMicSession()
        #expect(session.turnOn() == [.askPermission])
        #expect(session.turnOn().isEmpty)
        #expect(!session.isListening)
        #expect(session.permission(true, id: "s") == [.listen("s")])
        let listening = session.listening("s")
        #expect(told(listening)?.state == .streaming)
        #expect(told(listening)?.streamID == "s")
        #expect(told(listening)?.muted == false)
        #expect(listening.last == .open("s"))
        #expect(session.opened("s").isEmpty)
        #expect(session.phase == .running)
        let end = session.turnOff()
        #expect(end.first == .close)
        #expect(states(end) == [.stopped])
        #expect(told(end)?.streamID.isEmpty == true)
        #expect(session == PhoneMicSession())
        #expect(session.turnOff().isEmpty)
    }

    @Test
    func thePCStartsItInFront() {
        var session = PhoneMicSession()
        let start = session.pcAsked(true, isInFront: true)
        #expect(states(start) == [.waitingForConsent])
        #expect(start.last == .askPermission)
        _ = session.permission(true, id: "s")
        _ = session.listening("s")
        #expect(session.opened("s") == [.announce])
        #expect(states(session.pcAsked(true, isInFront: true)) == [.streaming])
        #expect(states(session.pcAsked(false, isInFront: true)) == [.stopped])
        #expect(session.phase == .off)
        #expect(session.pcAsked(false, isInFront: true).isEmpty)
    }

    @Test
    func fromTheBackgroundATapIsNeeded() {
        var session = PhoneMicSession()
        #expect(session.pcAsked(true, isInFront: false).last == .notify)
        #expect(session.phase == .waitingForTap)
        #expect(!session.isListening)
        #expect(session.permission(true, id: "s").isEmpty)
        #expect(session.cameToFront() == [.withdraw, .askPermission])
        #expect(session.cameToFront().isEmpty)
        #expect(session.permission(true, id: "s") == [.listen("s")])
    }

    @Test
    func nobodyTaps() {
        var session = PhoneMicSession()
        _ = session.pcAsked(true, isInFront: false)
        let end = session.unanswered()
        #expect(end.first == .withdraw)
        #expect(states(end) == [.stopped])
        #expect(session.cameToFront().isEmpty)
        _ = session.pcAsked(true, isInFront: false)
        #expect(session.turnOff().first == .withdraw)
        _ = session.pcAsked(true, isInFront: false)
        #expect(session.disconnected() == [.withdraw])
    }

    @Test
    func withoutThePermission() {
        var session = PhoneMicSession()
        _ = session.turnOn()
        let end = session.permission(false, id: "s")
        #expect(states(end) == [.failed])
        #expect(end.last == .report)
        #expect(session.phase == .ended(.notAllowed))
        #expect(!session.isOn)
        #expect(session.turnOn() == [.askPermission])
        _ = session.permission(false, id: "s")
        #expect(session.turnOff().isEmpty)
        #expect(session.phase == .off)
    }

    @Test
    func mutedAndPausedAreSilentForThePC() {
        var session = running()
        #expect(told(session.mute(true))?.muted == true)
        #expect(session.mute(true).isEmpty)
        #expect(told(session.pause(true))?.muted == true)
        // Muted before the call stays muted after it.
        #expect(told(session.pause(false))?.muted == true)
        #expect(session.isSilent)
        #expect(told(session.mute(false))?.muted == false)
        #expect(!session.isSilent)
        _ = session.turnOff()
        #expect(session.mute(true).isEmpty)
        #expect(session.pause(true).isEmpty)
        #expect(!session.isSilent)
    }

    @Test
    func reportsAboutAnOlderStreamChangeNothing() {
        var session = running()
        #expect(session.broke("old", reason: "x").isEmpty)
        #expect(session.listening("old").isEmpty)
        #expect(session.opened("old").isEmpty)
        #expect(session.phase == .running)
        #expect(states(session.broke("s", reason: "x")) == [.failed])
        #expect(session.phase == .ended(.failed))
        #expect(session.streamID == nil)
    }

    @Test
    func endsWithThePC() {
        var session = running()
        #expect(session.disconnected() == [.close])
        #expect(session.phase == .off)
        #expect(session.disconnected().isEmpty)
    }

    @Test
    func thePlaceIsLimited() {
        var message = Fenpo_V1_PhoneMicPlace()
        message.asMicrophone = true
        message.name = String(repeating: "x", count: 5_000) + "\nz"
        #expect(PhoneMicPlace(message).name?.count == PCName.maxLength)
        message.name = "  "
        #expect(PhoneMicPlace(message).name == nil)
        #expect(PhoneMicPlace(message).isMicrophone)
        message.name = "Cable"
        message.asMicrophone = false
        #expect(PhoneMicPlace(message).name == nil)
        var session = running()
        session.pcPlays(PhoneMicPlace(name: "Cable"))
        #expect(session.place?.name == "Cable")
        _ = session.turnOff()
        session.pcPlays(PhoneMicPlace(name: "Cable"))
        #expect(session.place == nil)
    }
}

struct MicSoundTests {
    func tone(_ hertz: Double, rate: Double, seconds: Double) -> [Float] {
        (0..<Int(rate * seconds)).map { Float(0.5 * sin(2 * .pi * hertz * Double($0) / rate)) }
    }

    func values(_ packet: Fenpo_V1_StreamPacket) -> [Int16] {
        let bytes = [UInt8](packet.data)
        return stride(from: 0, to: bytes.count, by: 2).map { Int16(bitPattern: UInt16(bytes[$0]) | UInt16(bytes[$0 + 1]) << 8) }
    }

    @Test
    func packetsHoldTwentyMilliseconds() {
        var packets = MicPackets()
        #expect(packets.take([Float](repeating: 0.5, count: 900), isSilent: false).isEmpty)
        let two = packets.take([Float](repeating: 0.5, count: 1_100), isSilent: false)
        #expect(two.count == 2)
        #expect(two.allSatisfy { $0.data.count == 1_920 && $0.track == .audio })
        #expect(two.map(\.ptsUs) == [0, 20_000])
        #expect(values(two[0]).allSatisfy { $0 == 16_384 })
        #expect(packets.take([Float](repeating: 0, count: 920), isSilent: false).first?.ptsUs == 40_000)
    }

    @Test
    func tooLoudAndNoNumbersAreLimited() {
        var packets = MicPackets()
        var sound = [Float](repeating: 0, count: 960)
        sound[0] = 9
        sound[1] = -9
        sound[2] = .nan
        sound[3] = .infinity
        let sent = values(packets.take(sound, isSilent: false)[0])
        #expect(Array(sent[0..<4]) == [32_767, -32_767, 0, 0])
    }

    @Test
    func mutedIsSilenceAlsoForWhatWaits() {
        var packets = MicPackets()
        _ = packets.take([Float](repeating: 1, count: 500), isSilent: false)
        let silent = packets.take([Float](repeating: 1, count: 500), isSilent: true)
        #expect(silent.count == 1)
        #expect(silent[0].data.allSatisfy { $0 == 0 })
        #expect(packets.level() == 0)
    }

    @Test
    func levelFollowsTheEar() {
        var packets = MicPackets()
        #expect(packets.level() == 0)
        _ = packets.take([Float](repeating: 1, count: 960), isSilent: false)
        #expect(packets.level() > 0.99)
        #expect(packets.level() == 0)
        _ = packets.take([Float](repeating: 0.1, count: 960), isSilent: false)
        #expect(abs(packets.level() - 0.6) < 0.01)
        _ = packets.take([Float](repeating: 0.0001, count: 960), isSilent: false)
        #expect(packets.level() == 0)
    }

    @Test
    func theRateOfTheIPhoneNeedsNothing() {
        var resampler = MicResampler(from: 48_000)
        #expect(resampler?.take([1, 0.5, -1]) == [1, 0.5, -1])
        #expect(MicResampler(from: 0) == nil)
        #expect(MicResampler(from: .nan) == nil)
        #expect(MicResampler(from: 1e9) == nil)
    }

    @Test(arguments: [16_000.0, 24_000, 44_100, 96_000])
    func otherRatesKeepToneAndLength(rate: Double) throws {
        var resampler = try #require(MicResampler(from: rate))
        let input = tone(1_000, rate: rate, seconds: 1)
        var output: [Float] = []
        // In odd pieces, as it comes from the microphone.
        for start in stride(from: 0, to: input.count, by: 331) {
            output += resampler.take(Array(input[start..<min(start + 331, input.count)]))
        }
        #expect(abs(output.count - 48_000) < 60)
        let expected = tone(1_000, rate: 48_000, seconds: 1)
        let worst = zip(output, expected).dropFirst(200).map { abs($0 - $1) }.max() ?? 1
        #expect(worst < 0.02, "\(worst)")
    }
}
