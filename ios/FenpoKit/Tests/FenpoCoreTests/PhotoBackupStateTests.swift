@testable import FenpoCore
import Foundation
import Testing

struct PhotoBackupStateTests {
    let on = Date(timeIntervalSince1970: 1_800_000_000)

    func item(_ id: String, _ seconds: TimeInterval) -> PhotoBackupState.Item {
        PhotoBackupState.Item(id: id, takenAt: on.addingTimeInterval(seconds))
    }

    @Test
    func onlyNewItemsOldestFirst() {
        let state = PhotoBackupState(from: on)
        let items = [item("c", 30), item("old", -1), item("a", 0), item("b", 30)]
        #expect(state.pending(in: items).map(\.id) == ["a", "b", "c"])
    }

    @Test
    func eachItemGoesOnce() {
        var state = PhotoBackupState(from: on)
        state.saved(item("a", 10), at: on.addingTimeInterval(60))
        #expect(state.pending(in: [item("a", 10), item("b", 20)]).map(\.id) == ["b"])
        #expect(state.savedCount == 1)
        #expect(state.lastSavedAt == on.addingTimeInterval(60))
    }

    /// An item that arrives late from iCloud or a Watch is older than ones that went before it.
    @Test
    func anItemThatComesLateIsNotForgotten() {
        var state = PhotoBackupState(from: on)
        state.saved(item("b", 20), at: on)
        state.tidy()
        #expect(state.pending(in: [item("a", 10), item("b", 20)]).map(\.id) == ["a"])
    }

    @Test
    func anItemThatKeepsFailingIsLeftOut() {
        var state = PhotoBackupState(from: on)
        for _ in 1..<PhotoBackupState.maximumAttempts {
            state.failed(item("a", 10))
            #expect(state.pending(in: [item("a", 10)]).count == 1)
        }
        state.failed(item("a", 10))
        #expect(state.pending(in: [item("a", 10)]).isEmpty)
        #expect(state.skippedCount == 1)
        #expect(state.savedCount == 0)
    }

    @Test
    func oldIdsAreForgottenWithoutSendingAgain() {
        var state = PhotoBackupState(from: on)
        let month = PhotoBackupState.overlap
        state.saved(item("a", 0), at: on)
        state.saved(item("b", month), at: on)
        state.saved(item("c", month + 10), at: on)
        state.tidy()
        #expect(state.from == on.addingTimeInterval(10))
        #expect(state.pending(in: [item("a", 0), item("b", month), item("c", month + 10)]).isEmpty)
    }

    @Test
    func turnedOnAgainStartsFromThatMoment() {
        var state = PhotoBackupState(from: on)
        state.saved(item("a", 10), at: on)
        state.restart(from: on.addingTimeInterval(100))
        #expect(state.pending(in: [item("a", 10), item("b", 50), item("c", 150)]).map(\.id) == ["c"])
        #expect(state.savedCount == 1)
    }

    @Test
    func survivesARestartOfTheApp() throws {
        var state = PhotoBackupState(from: on)
        state.saved(item("a", 10), at: on)
        state.failed(item("b", 20))
        let copy = try JSONDecoder().decode(PhotoBackupState.self, from: JSONEncoder().encode(state))
        #expect(copy == state)
    }
}

struct PhotoBackupStatusTests {
    @Test(arguments: [
        (false, true, true, false, true, 3, .off),
        (true, false, true, false, false, 3, .needsAccess),
        (true, true, false, false, false, 3, .unsupportedByPC),
        (true, true, true, true, false, 3, .declinedByPC),
        (true, true, true, false, true, 3, .running),
        (true, true, nil, false, false, 3, .waiting),
        (true, true, nil, false, false, 0, .upToDate),
    ] as [(Bool, Bool, Bool?, Bool, Bool, Int, PhotoBackupStatus.Phase)])
    func phases(isOn: Bool, hasAccess: Bool, isSupported: Bool?, isDeclined: Bool, isRunning: Bool, pendingCount: Int, phase: PhotoBackupStatus.Phase) {
        #expect(PhotoBackupStatus.phase(isOn: isOn, hasAccess: hasAccess, isSupported: isSupported, isDeclined: isDeclined, isRunning: isRunning, pendingCount: pendingCount) == phase)
    }
}
