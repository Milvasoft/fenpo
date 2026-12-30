import FenpoCore
import Foundation
import Testing

struct QuickActionNoteTests {
    @Test
    func showsForAShortTime() {
        let start = Date(timeIntervalSince1970: 1000)
        let note = QuickActionNote(.pasted, date: start)
        #expect(note.isCurrent(at: start))
        #expect(note.isCurrent(at: note.end.addingTimeInterval(-1)))
        #expect(!note.isCurrent(at: note.end))
        #expect(!note.isCurrent(at: start.addingTimeInterval(-1)))
    }

    @Test
    func saysWhatWentWrong() {
        #expect(QuickActionNote(FenpoActionError.notConnected).outcome == .notConnected)
        #expect(QuickActionNote(FenpoActionError.notPaired).outcome == .notPaired)
        #expect(QuickActionNote(FenpoActionError.nothingFromPC).outcome == .nothingFromPC)
        #expect(QuickActionNote(FenpoActionError.unsupportedByPC).outcome == .failed)
        #expect(QuickActionNote(CancellationError()).outcome == .failed)
    }

    @Test
    func isKept() throws {
        let name = "note-\(UUID().uuidString)"
        let defaults = try #require(UserDefaults(suiteName: name))
        defer {
            defaults.removePersistentDomain(forName: name)
        }
        #expect(QuickActionNote.load(from: defaults) == nil)
        let note = QuickActionNote(.notConnected, date: Date(timeIntervalSince1970: 5))
        note.save(in: defaults)
        #expect(QuickActionNote.load(from: defaults) == note)
    }
}
