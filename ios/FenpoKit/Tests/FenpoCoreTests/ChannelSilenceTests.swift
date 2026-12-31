import FenpoCore
import Testing

struct ChannelSilenceTests {
    private let start = ContinuousClock.now

    @Test func aHelloWithoutAnAnswerOpensTheChannelAgain() {
        var silence = ChannelSilence()
        silence.opened(at: start)

        let early = silence.shouldReopen(at: start + .seconds(9))
        let late = silence.shouldReopen(at: start + .seconds(10))
        let twice = silence.shouldReopen(at: start + .seconds(60))

        #expect(!early)
        #expect(late)
        #expect(!twice)
    }

    @Test func anAnswerEndsTheWait() {
        var silence = ChannelSilence()
        silence.opened(at: start)
        silence.answered()

        let reopens = silence.shouldReopen(at: start + .seconds(3600))

        #expect(!reopens)
    }

    @Test func aPCThatStaysSilentIsAskedLessOften() {
        var silence = ChannelSilence()
        var now = start
        for limit in ChannelSilence.limits + [.seconds(300), .seconds(300)] {
            silence.closed()
            silence.opened(at: now)
            let early = silence.shouldReopen(at: now + limit - .seconds(1))
            let late = silence.shouldReopen(at: now + limit)
            #expect(!early)
            #expect(late)
            now += limit
        }
        silence.answered()
        silence.opened(at: now)
        let reopens = silence.shouldReopen(at: now + .seconds(10))
        #expect(reopens)
    }
}
