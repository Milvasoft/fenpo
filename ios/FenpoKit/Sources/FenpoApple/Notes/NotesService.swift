#if os(iOS)
import FenpoCore
import FenpoProtocol
import Foundation
import UIKit

/// Keeps the notes on this iPhone and on the PC the same (protocol/README.md, "Notes to yourself").
/// They are the user's own: they stay when the pairing is removed. Their text is never logged.
@MainActor
public final class NotesService {
    /// The notes, the last changed first.
    public private(set) var items: [Note] = []

    /// Called when `items` changes.
    public var onChange: (() -> Void)?

    private let wifi: WiFiChannel
    private let file: NoteFile?
    /// `nil` until the file could be read.
    private var book: NoteBook?
    private let log = FenpoLog("Notes")

    /// Creates the service.
    /// - Parameter wifi: Control channel; notes go over Wi-Fi only.
    public init(wifi: WiFiChannel) {
        self.wifi = wifi
        file = FileManager.default.containerURL(forSecurityApplicationGroupIdentifier: FenpoIdentifiers.appGroup).map { NoteFile(in: $0) }
        load()
    }

    /// Writes a note or changes one.
    /// - Parameters:
    ///   - id: The note, also one that was just deleted; `nil` for a new one.
    ///   - text: Text; an empty one deletes the note.
    /// - Returns: `false` when it could not be kept.
    @discardableResult
    public func write(_ id: String?, _ text: String) -> Bool {
        load()
        guard var changed = book else {
            return false
        }
        guard let note = changed.write(id, text, on: UIDevice.current.name) else {
            return true
        }
        guard keep(changed) else {
            return false
        }
        if wifi.state == .connected, wifi.session?.supports(.notes) == true {
            send(NoteBook.change(note))
        }
        return true
    }

    /// Handles the PC's notes; returns whether it took the message.
    /// - Parameter envelope: Message from a channel.
    func handle(_ envelope: Fenpo_V1_Envelope) -> Bool {
        guard case .notes(let message) = envelope.body else {
            return false
        }
        load()
        guard FeatureAccess.isAvailable(.notes), var changed = book else {
            return true
        }
        log.info("The PC sent \(message.notes.count) note(s)")
        if changed.take(message.notes) {
            keep(changed)
        }
        return true
    }

    /// The PC's `Hello` arrived over Wi-Fi: it gets everything.
    func connected() {
        load()
        guard wifi.session?.supports(.notes) == true, var current = book else {
            return
        }
        for message in current.everything() {
            send(message)
        }
    }

    /// Before the first unlock after a restart the file cannot be read; every use tries again.
    private func load() {
        guard book == nil, let file else {
            return
        }
        do {
            let read = try file.read()
            book = read
            items = read.items
        } catch {
            log.error("The notes cannot be read now")
        }
    }

    @discardableResult
    private func keep(_ changed: NoteBook) -> Bool {
        do {
            try file?.write(changed)
        } catch {
            log.error("The notes could not be kept: \(String(describing: error))")
            return false
        }
        book = changed
        items = changed.items
        onChange?()
        return true
    }

    /// The order does not matter: the time of a change decides, not its arrival.
    private func send(_ message: Fenpo_V1_Notes) {
        let wifi = wifi
        Task {
            _ = try? await wifi.send(.notes(message))
        }
    }
}
#endif
