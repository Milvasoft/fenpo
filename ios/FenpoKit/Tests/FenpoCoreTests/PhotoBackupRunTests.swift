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

    /// The PC's disk is full: no photo is to blame.
    @Test
    func manyFailuresInARowEndTheRun() {
        var run = PhotoBackupRun()
        let goesOn = items.prefix(3).map { run.failed($0) }
        #expect(goesOn == [true, true, false])
    }
}
