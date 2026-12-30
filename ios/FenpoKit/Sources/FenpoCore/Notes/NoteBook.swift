import FenpoProtocol
import Foundation

/// A note to yourself, as it is kept.
public struct Note: Codable, Equatable, Hashable, Identifiable, Sendable {
    /// UUID, chosen where it was written.
    public let id: String

    /// Text; empty once deleted.
    public var text: String

    /// When it was written, in milliseconds since 1970: what both devices keep.
    public var createdMs: Int64

    /// When it was last changed or deleted.
    public var editedMs: Int64

    /// Name of the device it was written on.
    public var writtenOn: String

    /// Kept without its text for a while, so that the other device deletes it too.
    public var isDeleted: Bool

    /// Creates a note.
    public init(id: String, text: String, createdMs: Int64, editedMs: Int64, writtenOn: String, isDeleted: Bool = false) {
        self.id = id
        self.text = text
        self.createdMs = createdMs
        self.editedMs = editedMs
        self.writtenOn = writtenOn
        self.isDeleted = isDeleted
    }

    /// When it was last changed.
    public var edited: Date {
        Date(timeIntervalSince1970: TimeInterval(editedMs) / 1_000)
    }
}

/// The user's notes to themselves, the same on the iPhone and the PC (protocol/README.md, "Notes to
/// yourself"). The last change of a note wins, on both sides by the same rule, so both end with the
/// same list.
public struct NoteBook: Equatable, Sendable {
    /// Longest text, counted as Windows and Android count it.
    public static let maxTextLength = 4_000

    /// Most notes sent after `Hello`.
    public static let maxSent = 200

    /// Most notes kept because a PC sent them; the user's own are always kept.
    public static let maxFromPC = 2_000

    /// Most text of one message, in bytes: a frame holds 1 MiB.
    static let maxMessageBytes = 256 * 1_024

    private static let keepsDeletedMs: Int64 = 30 * 24 * 60 * 60 * 1_000
    private static let maxIDLength = 64

    /// Everything kept, deleted ones too.
    public private(set) var all: [Note]

    /// Creates a book.
    /// - Parameter notes: What was kept.
    public init(_ notes: [Note] = []) {
        all = notes
    }

    /// The notes to show, the last changed first.
    public var items: [Note] {
        all.filter { !$0.isDeleted }.sorted { ($0.editedMs, $0.id) > ($1.editedMs, $1.id) }
    }

    /// The text as it is kept: without space around it and not longer than allowed.
    /// - Parameter text: What the user wrote.
    public static func clean(_ text: String) -> String {
        var clean = text.trimmingCharacters(in: .whitespacesAndNewlines)
        guard clean.utf16.count > maxTextLength else {
            return clean
        }
        var length = 0
        var end = clean.startIndex
        while end < clean.endIndex {
            length += clean[end].utf16.count
            if length > maxTextLength {
                break
            }
            end = clean.index(after: end)
        }
        clean = String(clean[..<end])
        return clean
    }

    /// Writes a note or changes one.
    /// - Parameters:
    ///   - id: The note, also one that was just deleted; `nil` for a new one.
    ///   - text: Text; an empty one deletes the note.
    ///   - device: This iPhone's name.
    ///   - now: The time.
    /// - Returns: What to tell the PC; `nil` when nothing changed.
    public mutating func write(_ id: String?, _ text: String, on device: String, now: Date = .now) -> Note? {
        prune(now)
        let text = Self.clean(text)
        guard let id, let index = all.firstIndex(where: { $0.id == id }) else {
            guard id == nil, !text.isEmpty else {
                return nil
            }
            let time = Self.milliseconds(now)
            let note = Note(id: UUID().uuidString.lowercased(), text: text, createdMs: time, editedMs: time, writtenOn: device)
            all.append(note)
            return note
        }
        guard all[index].text != text || all[index].isDeleted != text.isEmpty else {
            return nil
        }
        all[index].text = text
        all[index].isDeleted = text.isEmpty
        // A change always comes after the one before, whatever the clocks say.
        all[index].editedMs = max(Self.milliseconds(now), all[index].editedMs + 1)
        return all[index]
    }

    /// Takes the PC's notes.
    /// - Parameters:
    ///   - notes: What it sent.
    ///   - now: The time.
    /// - Returns: Whether something changed here.
    public mutating func take(_ notes: [Fenpo_V1_Note], now: Date = .now) -> Bool {
        let before = all
        prune(now)
        var places = Dictionary(all.enumerated().map { ($1.id, $0) }, uniquingKeysWith: { first, _ in first })
        for message in notes {
            guard let theirs = Self.note(from: message) else {
                continue
            }
            if let place = places[theirs.id] {
                if Self.wins(theirs, over: all[place]) {
                    all[place] = theirs
                }
            } else if !theirs.isDeleted, all.count < Self.maxFromPC {
                // One that is deleted and not known here has nothing left to delete.
                places[theirs.id] = all.count
                all.append(theirs)
            }
        }
        return all != before
    }

    /// Everything the PC should have after its `Hello`, the last changed first, in messages that fit a
    /// frame.
    /// - Parameter now: The time.
    public mutating func everything(now: Date = .now) -> [Fenpo_V1_Notes] {
        prune(now)
        var messages: [Fenpo_V1_Notes] = []
        var current = Fenpo_V1_Notes()
        var bytes = 0
        for note in all.sorted(by: { $0.editedMs > $1.editedMs }).prefix(Self.maxSent) {
            let size = note.text.utf8.count
            if bytes + size > Self.maxMessageBytes, !current.notes.isEmpty {
                messages.append(current)
                current = Fenpo_V1_Notes()
                bytes = 0
            }
            bytes += size
            current.notes.append(Self.message(for: note))
        }
        if !current.notes.isEmpty {
            messages.append(current)
        }
        return messages
    }

    /// The message about one note.
    /// - Parameter note: A note that changed.
    public static func change(_ note: Note) -> Fenpo_V1_Notes {
        var message = Fenpo_V1_Notes()
        message.notes = [Self.message(for: note)]
        return message
    }

    private static func wins(_ theirs: Note, over ours: Note) -> Bool {
        if theirs.editedMs != ours.editedMs {
            return theirs.editedMs > ours.editedMs
        }
        if theirs.isDeleted != ours.isDeleted {
            return theirs.isDeleted
        }
        return ours.text.utf8.lexicographicallyPrecedes(theirs.text.utf8)
    }

    private static func note(from message: Fenpo_V1_Note) -> Note? {
        guard !message.id.isEmpty, message.id.utf8.count <= maxIDLength, message.text.utf16.count <= maxTextLength, message.hasEditedAt,
              let edited = milliseconds(seconds: message.editedAt.seconds, nanos: message.editedAt.nanos) else {
            return nil
        }
        let created = message.hasCreatedAt ? milliseconds(seconds: message.createdAt.seconds, nanos: message.createdAt.nanos) : nil
        return Note(
            id: message.id,
            text: message.deleted ? "" : message.text,
            createdMs: created ?? edited,
            editedMs: edited,
            writtenOn: PCName.usable(message.writtenOn) ?? "",
            isDeleted: message.deleted
        )
    }

    private static func message(for note: Note) -> Fenpo_V1_Note {
        var message = Fenpo_V1_Note()
        message.id = note.id
        message.text = note.text
        message.createdAt.seconds = note.createdMs / 1_000
        message.createdAt.nanos = Int32(note.createdMs % 1_000) * 1_000_000
        message.editedAt.seconds = note.editedMs / 1_000
        message.editedAt.nanos = Int32(note.editedMs % 1_000) * 1_000_000
        message.deleted = note.isDeleted
        message.writtenOn = note.writtenOn
        return message
    }

    private static func milliseconds(_ date: Date) -> Int64 {
        max(0, Int64(date.timeIntervalSince1970 * 1_000))
    }

    /// `nil` for a time no clock shows.
    private static func milliseconds(seconds: Int64, nanos: Int32) -> Int64? {
        // From 1970 to the year 9999.
        guard (0...253_402_300_799).contains(seconds), (0..<1_000_000_000).contains(nanos) else {
            return nil
        }
        return seconds * 1_000 + Int64(nanos) / 1_000_000
    }

    private mutating func prune(_ now: Date) {
        let oldest = Self.milliseconds(now) - Self.keepsDeletedMs
        all.removeAll { $0.isDeleted && $0.editedMs < oldest }
    }
}

/// The notes in a file of the App Group.
public struct NoteFile: Sendable {
    /// The file is there but cannot be read: the iPhone was not unlocked since its restart, or the
    /// file is broken. Writing now would lose the notes.
    public struct Unreadable: Error {
    }

    private let url: URL

    /// Creates a file.
    /// - Parameter directory: Folder it lies in.
    public init(in directory: URL) {
        url = directory.appendingPathComponent("notes.json")
    }

    /// Reads the notes; none when there is no file yet.
    /// - Throws: `Unreadable`.
    public func read() throws -> NoteBook {
        guard FileManager.default.fileExists(atPath: url.path) else {
            return NoteBook()
        }
        do {
            return NoteBook(try JSONDecoder().decode([Note].self, from: Data(contentsOf: url)))
        } catch {
            throw Unreadable()
        }
    }

    /// Writes the notes.
    /// - Parameter book: All of them.
    public func write(_ book: NoteBook) throws {
        #if os(iOS)
        let options: Data.WritingOptions = [.atomic, .completeFileProtectionUntilFirstUserAuthentication]
        #else
        let options: Data.WritingOptions = [.atomic]
        #endif
        try JSONEncoder().encode(book.all).write(to: url, options: options)
    }
}
