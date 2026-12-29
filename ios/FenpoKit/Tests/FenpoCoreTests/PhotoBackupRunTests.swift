@testable import FenpoCore
import Foundation
import Testing

struct PhotoBackupRunTests {
    let items = ["a", "b", "c", "d"].map { PhotoBackupState.Item(id: $0, takenAt: Date(timeIntervalSince1970: 1_800_000_000)) }

    @Test
    func aFailedItemDoesNotHoldUpTheNext() {
        var run = PhotoBackupRun()
        #expect(run.next(in: items)?.id == "a")
        let goesOn = run.failed(items[0])
        #expect(goesOn)
        #expect(run.next(in: items)?.id == "b")
        let blamed = run.saved()
        #expect(blamed == [items[0]])
        let later = run.saved()
        #expect(later.isEmpty)
        #expect(run.next(in: Array(items.dropLast(3))) == nil)
    }

    /// Three items that cannot be sent at all are the oldest: a newer one still gets its turn, and then they are counted.
    @Test
    func oldFailuresDoNotEndEveryRun() {
        var state = PhotoBackupState(from: Date(timeIntervalSince1970: 0))
        for item in items.prefix(3) {
            state.doubt(item)
        }
        var run = PhotoBackupRun()
        for expected in ["a", "b"] {
            let next = run.next(in: state.pending(in: items), doubtful: state.doubtful)
            #expect(next?.id == expected)
            if let next {
                _ = run.failed(next)
            }
        }
        #expect(run.next(in: state.pending(in: items), doubtful: state.doubtful)?.id == "d")
        let blamed = run.saved()
        #expect(blamed.map(\.id) == ["a", "b"])
        state.saved(items[0], at: Date())
        #expect(state.doubtful == ["b", "c"])
    }

    /// The PC's disk is full: no photo is to blame.
    @Test
    func manyFailuresInARowEndTheRun() {
        var run = PhotoBackupRun()
        let goesOn = items.prefix(3).map { run.failed($0) }
        #expect(goesOn == [true, true, false])
    }
}
