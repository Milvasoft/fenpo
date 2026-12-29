import FenpoCore
import FenpoProtocol
import Foundation
import Testing

struct NoteBookTests {
    let start = Date(timeIntervalSince1970: 1_800_000_000)

    func note(_ id: String, _ text: String, at ms: Int64, isDeleted: Bool = false) -> Fenpo_V1_Note {
        NoteBook.change(Note(id: id, text: text, createdMs: ms, editedMs: ms, writtenOn: "PC", isDeleted: isDeleted)).notes[0]
    }

    @Test
    func writesChangesAndDeletes() throws {
        var book = NoteBook()
        #expect(book.write(nil, "  \n ", on: "iPhone", now: start) == nil)
        let writtenNote = book.write(nil, " Milk \n", on: "iPhone", now: start)
        let written = try #require(writtenNote)
        #expect(written.text == "Milk")
        #expect(written.writtenOn == "iPhone")
        #expect(UUID(uuidString: written.id) != nil)
        #expect(book.write(written.id, "Milk", on: "iPhone", now: start) == nil)

        // The clock went back: the change still comes after.
        let changedNote = book.write(written.id, "Milk, bread", on: "iPhone", now: start.addingTimeInterval(-60))
        let changed = try #require(changedNote)
        #expect(changed.editedMs == written.editedMs + 1)
        #expect(changed.createdMs == written.createdMs)

        let deletedNote = book.write(written.id, "", on: "iPhone", now: start.addingTimeInterval(5))
        let deleted = try #require(deletedNote)
        #expect(deleted.isDeleted)
        #expect(deleted.text.isEmpty)
        #expect(book.items.isEmpty)
        #expect(book.write(written.id, "", on: "iPhone", now: start.addingTimeInterval(6)) == nil)

        // Undo.
        let backNote = book.write(written.id, changed.text, on: "iPhone", now: start.addingTimeInterval(7))
        let back = try #require(backNote)
        #expect(!back.isDeleted)
        #expect(book.items.map(\.text) == ["Milk, bread"])
        #expect(book.write("unknown", "x", on: "iPhone", now: start) == nil)
    }

    @Test
    func theLastChangeWinsAndBothEndWithTheSame() {
        var phone = NoteBook()
        var pc = NoteBook()
        _ = phone.take([note("a", "old", at: 10), note("b", "same time 1", at: 20), note("c", "text", at: 30)], now: start)
        _ = pc.take([note("a", "new", at: 11), note("b", "same time 2", at: 20)], now: start)
        _ = pc.take([note("c", "x", at: 1), note("c", "", at: 30, isDeleted: true)], now: start)
        // The deletion is older than 30 days here, so take a fresh one below for that rule.
        let toPC = phone.everything(now: Date(timeIntervalSince1970: 1)).flatMap(\.notes)
        let toPhone = pc.everything(now: Date(timeIntervalSince1970: 1)).flatMap(\.notes)
        _ = phone.take(toPhone, now: Date(timeIntervalSince1970: 1))
        _ = pc.take(toPC, now: Date(timeIntervalSince1970: 1))
        #expect(phone.items == pc.items)
        #expect(phone.items.first { $0.id == "a" }?.text == "new")
        #expect(phone.items.first { $0.id == "b" }?.text == "same time 2")
    }

    @Test
    func deletionWinsAtTheSameTimeAndIsForgottenAfterThirtyDays() {
        let ms = Int64(start.timeIntervalSince1970 * 1_000)
        var book = NoteBook()
        #expect(book.take([note("a", "zzz", at: ms)], now: start) == true)
        #expect(book.take([note("a", "", at: ms, isDeleted: true)], now: start) == true)
        #expect(book.items.isEmpty)
        #expect(book.take([note("a", "zzz", at: ms)], now: start) == false)
        #expect(book.everything(now: start).flatMap(\.notes).first?.deleted == true)
        #expect(book.everything(now: start.addingTimeInterval(31 * 86_400)).isEmpty)
        // Nothing to delete here.
        #expect(book.take([note("b", "", at: ms, isDeleted: true)], now: start) == false)
    }

    @Test
    func whatMakesNoSenseIsIgnored() {
        var book = NoteBook()
        var noTime = Fenpo_V1_Note()
        noTime.id = "a"
        noTime.text = "x"
        var oddTime = note("b", "x", at: 5)
        oddTime.editedAt.seconds = .max
        var oddNanos = note("c", "x", at: 5)
        oddNanos.editedAt.nanos = -5
        let bad = [noTime, oddTime, oddNanos, note("", "x", at: 5), note(String(repeating: "i", count: 65), "x", at: 5), note("d", String(repeating: "x", count: 4_001), at: 5)]
        #expect(book.take(bad, now: start) == false)
        #expect(book.all.isEmpty)
        #expect(book.take([note("e", String(repeating: "x", count: 4_000), at: 5)], now: start) == true)
    }

    @Test
    func aPCCannotFillTheIPhone() {
        var book = NoteBook()
        _ = book.take((0..<5_000).map { note("n\($0)", "x", at: Int64($0)) }, now: start)
        #expect(book.all.count == NoteBook.maxFromPC)
        #expect(book.write(nil, "mine", on: "iPhone", now: start) != nil)
        #expect(book.items.first?.text == "mine")
    }

    @Test
    func manyLongNotesGoInMessagesThatFitAFrame() throws {
        var book = NoteBook()
        let long = String(repeating: "ş€", count: 2_000)
        for index in 0..<250 {
            _ = book.write(nil, long, on: "iPhone", now: start.addingTimeInterval(TimeInterval(index)))
        }
        let messages = book.everything(now: start)
        #expect(messages.reduce(0) { $0 + $1.notes.count } == NoteBook.maxSent)
        #expect(messages.count > 1)
        for message in messages {
            let bytes: [UInt8] = try message.serializedBytes()
            #expect(bytes.count < 512 * 1_024)
        }
        #expect(book.items.count == 250)
        #expect(messages[0].notes[0].id == book.items[0].id)
    }

    @Test
    func aLongTextIsCutBetweenCharacters() {
        #expect(NoteBook.clean(String(repeating: "a", count: 5_000)).utf16.count == 4_000)
        let cut = NoteBook.clean("a" + String(repeating: "😀", count: 3_000))
        #expect(cut.utf16.count == 3_999)
        #expect(cut.hasSuffix("😀"))
    }

    @Test
    func theFileKeepsThemAndABrokenOneIsNotEmpty() throws {
        let folder = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        defer { try? FileManager.default.removeItem(at: folder) }
        let file = NoteFile(in: folder)
        var book = try file.read()
        #expect(book.all.isEmpty)
        _ = book.write(nil, "Milk", on: "iPhone", now: start)
        try file.write(book)
        #expect(try file.read() == book)
        try Data("{".utf8).write(to: folder.appendingPathComponent("notes.json"))
        #expect(throws: NoteFile.Unreadable.self) { try file.read() }
    }
}
