import FenpoCore
import FenpoProtocol
import Foundation
import Testing

struct TransferHoldsTests {
    let start = Date(timeIntervalSince1970: 1_800_000_000)

    @Test
    func thePCHearsWhatChangedWhileItWasAway() {
        var holds = TransferHolds()
        holds.set("a", isPaused: true, byPC: false, since: start)
        holds.set("b", isPaused: true, byPC: true, since: start)
        #expect(holds.isPaused("a"))
        #expect(holds.isUntold("a"))
        #expect(!holds.isUntold("b"))
        #expect(holds.untold.map(\.id) == ["a"])
        holds.told("a", isPaused: true)
        #expect(holds.untold.isEmpty)
        #expect(holds.isPaused("a"))

        holds.set("a", isPaused: false, byPC: false, since: start)
        #expect(!holds.isPaused("a"))
        #expect(holds.untold.map(\.isPaused) == [false])
        // Told late about the pause before: the newer wish still has to be said.
        holds.told("a", isPaused: true)
        #expect(holds.isUntold("a"))
        holds.told("a", isPaused: false)
        #expect(holds.untold.isEmpty)
    }

    @Test
    func theNewerWishWins() {
        var holds = TransferHolds()
        holds.set("a", isPaused: true, byPC: false, since: start)
        holds.set("a", isPaused: false, byPC: true, since: start)
        #expect(!holds.isPaused("a"))
        #expect(!holds.isUntold("a"))
        holds.set("a", isPaused: true, byPC: true, since: start)
        #expect(holds.isPaused("a"))
        holds.remove("a")
        #expect(!holds.isPaused("a"))
    }

    @Test
    func endsAfterADayAlsoWhenPausedTwice() {
        var holds = TransferHolds()
        holds.set("a", isPaused: true, byPC: false, since: start)
        holds.set("a", isPaused: true, byPC: true, since: start.addingTimeInterval(80_000))
        #expect(!holds.isUntold("a"))
        #expect(!holds.isOver("a", now: start.addingTimeInterval(86_399)))
        #expect(holds.isOver("a", now: start.addingTimeInterval(86_400)))
        #expect(!holds.isOver("b", now: start.addingTimeInterval(86_400)))
    }
}
