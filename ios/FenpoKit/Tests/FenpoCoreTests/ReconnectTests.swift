import FenpoCore
import Testing

struct ReconnectScheduleTests {
    @Test
    func waitsGrowAndThenStay() {
        var schedule = ReconnectSchedule()
        let waits = (0..<7).map { _ in schedule.next() }
        #expect(waits == [1, 2, 4, 8, 15, 15, 15].map { Duration.seconds($0) })

        schedule.reset()
        let first = schedule.next()
        #expect(first == .seconds(1))
    }
}

struct ChannelLivenessTests {
    let start = ContinuousClock.now

    @Test
    func asksAfterSilenceAndClosesAfterTwoMisses() {
        var liveness = ChannelLiveness(now: start)
        let steps = [0, 14, 15, 20, 25, 34, 35].map { liveness.next(at: start + .seconds($0)) }
        #expect(steps == [.wait(.seconds(15)), .wait(.seconds(1)), .ping, .wait(.seconds(5)), .ping, .wait(.seconds(1)), .close])
    }

    @Test
    func anyMessageCountsAsAnAnswer() {
        var liveness = ChannelLiveness(now: start)
        let first = liveness.next(at: start + .seconds(15))
        let second = liveness.next(at: start + .seconds(25))
        #expect(first == .ping)
        #expect(second == .ping)

        liveness.heard(at: start + .seconds(30))
        let afterAnswer = liveness.next(at: start + .seconds(35))
        #expect(afterAnswer == .wait(.seconds(10)))

        // The misses from before are forgotten: one more silence does not close.
        let nextPing = liveness.next(at: start + .seconds(45))
        let nextMiss = liveness.next(at: start + .seconds(55))
        #expect(nextPing == .ping)
        #expect(nextMiss == .ping)
    }

    @Test
    func aNetworkChangeAsksAtOnce() {
        var liveness = ChannelLiveness(now: start)
        liveness.probe()
        let ping = liveness.next(at: start + .seconds(1))
        let wait = liveness.next(at: start + .seconds(2))
        #expect(ping == .ping)
        #expect(wait == .wait(.seconds(9)))
    }

    @Test
    func probingWhileAPingIsOpenDoesNotRestartIt() {
        var liveness = ChannelLiveness(now: start)
        _ = liveness.next(at: start + .seconds(15))
        liveness.probe()
        let wait = liveness.next(at: start + .seconds(20))
        #expect(wait == .wait(.seconds(5)))
    }

    @Test
    func aSessionThatCanGoOnIsNotWaitedForLong() {
        var liveness = ChannelLiveness(now: start)
        _ = liveness.next(at: start + .seconds(15))
        liveness.probeUrgently()
        // What moves on other connections proves nothing about this one now.
        liveness.movedElsewhere(at: start + .seconds(16))
        let steps = [16, 17, 18].map { liveness.next(at: start + .seconds($0)) }
        #expect(steps == [.ping, .wait(.seconds(1)), .close])
    }

    @Test
    func anAnswerEndsTheHurry() {
        var liveness = ChannelLiveness(now: start)
        liveness.probeUrgently()
        _ = liveness.next(at: start)
        #expect(liveness.answerTime == .seconds(2))
        liveness.heard(at: start + .seconds(1))
        #expect(liveness.answerTime == .seconds(10))
        liveness.movedElsewhere(at: start + .seconds(5))
        let wait = liveness.next(at: start + .seconds(6))
        #expect(wait == .wait(.seconds(14)))
    }
}

struct PCAddressesTests {
    @Test
    func onlyThePairedPCsServicesAreUsed() {
        let mine = FoundPC(id: "pc-1", serviceName: "BUGRAKOSEN", domain: "local.")
        let other = FoundPC(id: "pc-2", serviceName: "SENAKOSEN", domain: "local.")
        let unnamed = FoundPC(id: "", serviceName: "Something", domain: "local.")
        #expect(PCAddresses.services(in: [other, mine, unnamed], of: "pc-1") == [mine])
        #expect(PCAddresses.services(in: [other], of: "pc-1").isEmpty)
        #expect(PCAddresses.services(in: [unnamed], of: "").isEmpty)
    }

    @Test
    func aWorkingAddressComesFirstOnce() {
        let address = Endpoint(host: "192.168.1.20", port: 47_110)
        #expect(PCAddresses.adding(address, to: ["10.0.0.4:47110", "192.168.1.20:47110"]) == ["192.168.1.20:47110", "10.0.0.4:47110"])
        #expect(PCAddresses.adding(address, to: []) == ["192.168.1.20:47110"])
    }

    @Test
    func oldAddressesAreDroppedBeyondTheLimit() {
        let known = (1...PCAddresses.limit).map { "10.0.0.\($0):47110" }
        let result = PCAddresses.adding(Endpoint(host: "10.0.1.1", port: 47_110), to: known)
        #expect(result.count == PCAddresses.limit)
        #expect(result.first == "10.0.1.1:47110")
        #expect(!result.contains("10.0.0.\(PCAddresses.limit):47110"))
    }
}
