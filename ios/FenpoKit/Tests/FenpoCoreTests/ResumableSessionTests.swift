import FenpoCore
import FenpoProtocol
import Foundation
import Testing

struct ResumableSessionTests {
    let start = ContinuousClock.now

    /// A session a PC has agreed to go on with.
    func makeSession() -> ResumableSession {
        var session = ResumableSession(id: "s-1")
        _ = session.greeting(Fenpo_V1_Hello())
        session.agreed(goesOn: true)
        return session
    }

    func link(_ text: String) -> Fenpo_V1_Envelope.OneOf_Body {
        var message = Fenpo_V1_OpenUrl()
        message.url = text
        return .openURL(message)
    }

    func incoming(_ id: UInt64, _ body: Fenpo_V1_Envelope.OneOf_Body = .lockPc(Fenpo_V1_LockPc())) -> Fenpo_V1_Envelope {
        var envelope = Fenpo_V1_Envelope()
        envelope.id = id
        envelope.body = body
        return envelope
    }

    @Test
    func idsCountOnOverConnections() {
        var session = makeSession()
        let first = session.envelope(link("a"), at: start)
        let hello = session.greeting(Fenpo_V1_Hello())
        let second = session.envelope(link("b"), at: start)
        #expect([first.id, hello.id, second.id] == [2, 3, 4])
        #expect(hello.hello.sessionID == "s-1")
    }

    @Test
    func whatThePCLacksGoesOutAgainInOrderWithItsIDs() {
        var session = makeSession()
        let sent = ["a", "b", "c"].map { session.envelope(link($0), replyTo: 9, at: start) }
        let again = session.resume(after: sent[0].id, at: start + .seconds(3))
        #expect(again == Array(sent[1...]))
        #expect(session.keptCount == 2)

        // Lost once more: they are still there.
        let onceMore = session.resume(after: sent[1].id, at: start + .seconds(4))
        #expect(onceMore == [sent[2]])
    }

    @Test
    func whatIsOldIsNotSentAgain() {
        var session = makeSession()
        _ = session.envelope(link("old"), at: start)
        let young = session.envelope(link("young"), at: start + .seconds(5))
        let again = session.resume(after: 0, at: start + .seconds(16))
        #expect(again == [young])
    }

    @Test
    func whatArrivedBeforeIsIgnored() {
        var session = makeSession()
        let results = [1, 2, 2, 1, 5, 4].map { session.take(incoming($0)) }
        #expect(results == [true, true, false, false, true, false])
        #expect(session.received == 5)

        // Hello is never ignored and never counted.
        let isTaken = session.take(incoming(1, .hello(Fenpo_V1_Hello())))
        let isTakenAndHigh = session.take(incoming(90, .hello(Fenpo_V1_Hello())))
        #expect(isTaken && isTakenAndHigh)
        #expect(session.received == 5)
        #expect(session.greeting(Fenpo_V1_Hello()).hello.received == 5)
    }

    @Test
    func pingAndPongConfirmBothWays() {
        var session = makeSession()
        let sent = ["a", "b"].map { session.envelope(link($0), at: start) }
        var pong = Fenpo_V1_Pong()
        pong.received = sent[0].id
        _ = session.take(incoming(7, .pong(pong)))
        #expect(session.keptCount == 1)

        var ping = Fenpo_V1_Ping()
        ping.received = sent[1].id
        _ = session.take(incoming(8, .ping(ping)))
        #expect(session.keptCount == 0)

        #expect(session.envelope(.ping(Fenpo_V1_Ping()), at: start).ping.received == 8)
        #expect(session.envelope(.pong(Fenpo_V1_Pong()), at: start).pong.received == 8)
        #expect(session.keptCount == 0)
    }

    @Test
    func theOldestGoOverTheLimits() {
        var session = makeSession()
        let sent = (0..<(ResumableSession.maxKept + 3)).map { session.envelope(link("\($0)"), at: start) }
        #expect(session.keptCount == ResumableSession.maxKept)
        #expect(!session.keeps(sent[2].id))
        #expect(session.keeps(sent[3].id))

        var large = makeSession()
        let text = String(repeating: "x", count: 1_000_000)
        for _ in 0..<12 {
            _ = large.envelope(link(text), at: start)
        }
        #expect(large.keptCount == 8)
    }

    @Test
    func whatNoConnectionTakesIsNotKept() {
        var session = makeSession()
        _ = session.envelope(link(String(repeating: "x", count: EnvelopeFraming.maxFrameLength)), at: start)
        #expect(session.keptCount == 0)
    }

    @Test
    func aBusyConnectionAsksWhatArrived() {
        var session = makeSession()
        var asked = 0
        for _ in 0..<130 {
            _ = session.envelope(link("a"), at: start)
            if session.wantsPing() {
                asked += 1
            }
        }
        #expect(asked == 2)

        // Also when only the PC talks: its copies are as many.
        var listening = makeSession()
        var told = 0
        for id in 1...300 {
            _ = listening.take(incoming(UInt64(id)))
            if listening.wantsPing() {
                told += 1
            }
        }
        #expect(told == 2)
    }

    @Test
    func aPCThatForgotStartsOverUnderTheSameID() {
        var session = makeSession()
        _ = session.envelope(link("a"), at: start)
        _ = session.take(incoming(40))
        session.startOver()
        #expect(session.received == 0)
        #expect(session.keptCount == 0)
        #expect(session.id == "s-1")
        let isNew = session.take(incoming(1))
        #expect(isNew)
    }

    @Test
    func withAnOlderPCNothingIsKeptOrIgnored() {
        var session = ResumableSession(id: "s-1")
        _ = session.greeting(Fenpo_V1_Hello())
        session.agreed(goesOn: false)
        _ = session.envelope(link("a"), at: start)
        #expect(session.keptCount == 0)
        #expect(session.envelope(.ping(Fenpo_V1_Ping()), at: start).ping.received == 0)
        let results = [3, 3, 1].map { session.take(incoming($0)) }
        #expect(results == [true, true, true])
        let asks = session.wantsPing()
        #expect(!asks)
    }

    @Test
    func inputIsNotKeptButLettingGoIs() {
        func isKept(_ input: Fenpo_V1_PcInput) -> Bool {
            Fenpo_V1_Envelope.OneOf_Body.pcInput(input).isWorthKeeping
        }
        #expect(![.move(dx: 1, dy: 1), .scroll(dx: 0, dy: 1), .click(), .click(.left, .press), .text("a"), .key(.enter), .laser(active: true), .keepAwake(true), .presenter(.next)].contains(where: isKept))
        var up = Fenpo_V1_PcInput.key(.enter)
        up.key.phase = .up
        #expect([.click(.left, .release), up, .laser(active: false), .keepAwake(false)].allSatisfy(isKept))
        #expect(!Fenpo_V1_Envelope.OneOf_Body.padState(Fenpo_V1_PadState()).isWorthKeeping)
        #expect(!Fenpo_V1_Envelope.OneOf_Body.pcLoadRequest(Fenpo_V1_PcLoadRequest()).isWorthKeeping)
        #expect(!Fenpo_V1_Envelope.OneOf_Body.requestKeyFrame(Fenpo_V1_RequestKeyFrame()).isWorthKeeping)
        #expect(Fenpo_V1_Envelope.OneOf_Body.transferOffer(Fenpo_V1_TransferOffer()).isWorthKeeping)
    }

    @Test
    func theStorageNeitherWaitsNorGoesOverBluetooth() {
        var focus = Fenpo_V1_DeviceState()
        focus.focusActive = true
        var storage = Fenpo_V1_DeviceState()
        storage.storageTotal = 0
        #expect(Fenpo_V1_Envelope.OneOf_Body.deviceState(focus).isWorthKeeping)
        #expect(Fenpo_V1_Envelope.OneOf_Body.deviceState(focus).mayGoOverBluetooth)
        #expect(!Fenpo_V1_Envelope.OneOf_Body.deviceState(storage).isWorthKeeping)
        #expect(!Fenpo_V1_Envelope.OneOf_Body.deviceState(storage).mayGoOverBluetooth)
    }

    @Test
    func onlyTheAppsSessionGoesOn() {
        func offers(_ role: Fenpo_V1_SessionRole) -> Bool {
            Handshake.makeHello(deviceID: "a", deviceName: "b", appVersion: "1", role: role).capabilities.contains(.sessionResume)
        }
        #expect(offers(.app))
        #expect(!offers(.share))
        #expect(!offers(.files))
        #expect(!offers(.broadcast))
    }
}

struct ReopenWindowTests {
    let start = ContinuousClock.now

    @Test
    func triesAtOnceThenTwiceASecondForAsLongAsThePCWaits() {
        var window = ReopenWindow()
        let before = window.next(at: start)
        #expect(before == nil)
        window.broke(at: start)
        let waits = [0, 1, 11, 12].map { window.next(at: start + .seconds($0)) }
        #expect(waits == [.zero, .milliseconds(500), .milliseconds(500), nil])
    }

    @Test
    func aConnectionThatBreaksAtOnceGetsNoNewWindow() {
        var window = ReopenWindow()
        window.broke(at: start)
        _ = window.next(at: start)
        window.opened(at: start + .seconds(1))
        window.broke(at: start + .seconds(2))
        let soon = window.next(at: start + .seconds(2))
        let late = window.next(at: start + .seconds(12))
        #expect(soon == .milliseconds(500))
        #expect(late == nil)

        window.opened(at: start + .seconds(12))
        window.broke(at: start + .seconds(30))
        let fresh = window.next(at: start + .seconds(30))
        #expect(fresh == .zero)
    }
}
