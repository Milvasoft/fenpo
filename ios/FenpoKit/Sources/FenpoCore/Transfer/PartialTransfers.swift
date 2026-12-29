import FenpoProtocol
import Foundation

/// How long the sender of an interrupted transfer goes on (protocol/README.md, "Resuming"): it gives
/// up after ten minutes without a new byte.
public struct ResumeWindow: Sendable {
    /// Longest time without a new byte.
    public static let limit: Duration = .seconds(600)

    private var lastByte: ContinuousClock.Instant
    private var bytes: UInt64 = 0

    /// Starts the window with the transfer.
    /// - Parameter now: Current time.
    public init(now: ContinuousClock.Instant) {
        lastByte = now
    }

    /// Notes how far the transfer is. Bytes that were there before an interruption are not new.
    /// - Parameters:
    ///   - bytes: Bytes over all files.
    ///   - now: Current time.
    public mutating func moved(to bytes: UInt64, at now: ContinuousClock.Instant) {
        guard bytes > self.bytes else {
            return
        }
        self.bytes = bytes
        lastByte = now
    }

    /// The transfer goes on after a pause, during which no time ran.
    /// - Parameter now: Current time.
    public mutating func restart(at now: ContinuousClock.Instant) {
        lastByte = now
    }

    /// It is time to give up.
    /// - Parameter now: Current time.
    public func isOver(at now: ContinuousClock.Instant) -> Bool {
        now - lastByte >= Self.limit
    }
}

/// What tells that a file is still the one that was offered; a changed file needs a new transfer.
public struct FileFingerprint: Equatable, Sendable {
    /// Size in bytes.
    public let size: UInt64

    /// Time of the last change.
    public let modified: Date?

    /// Reads the fingerprint of a file.
    /// - Parameter url: The file.
    public init(of url: URL) throws {
        let attributes = try FileManager.default.attributesOfItem(atPath: url.path)
        size = (attributes[.size] as? NSNumber)?.uint64Value ?? 0
        modified = attributes[.modificationDate] as? Date
    }
}

/// The bytes of a transfer from the PC until all of them are there.
public struct PartialTransfer: Sendable {
    /// Transfer id from the offer.
    public let id: String

    /// One file for each offered one, in offer order.
    public let files: [URL]

    /// Bytes that are there already, over all files: the accept's `resume_from`.
    public let resumeFrom: UInt64

    /// Everything arrived before, but the PC may not know: nothing is written any more.
    public let isFinished: Bool
}

/// A transfer from the PC that is paused.
public struct HeldTransfer: Equatable, Sendable {
    /// Transfer id from the offer.
    public let id: String

    /// The offered files.
    public let names: [String]
    public let sizes: [UInt64]

    /// Bytes that are here.
    public let bytesDone: UInt64

    /// When it was paused.
    public let since: Date
}

/// Keeps what arrived of interrupted transfers, so the PC can continue them (protocol/README.md,
/// "Resuming"). How much there is follows from the files themselves, so it also holds after Fenpo
/// was stopped in the middle.
public struct PartialTransferStore: Sendable {
    /// What is kept goes away this long after the last byte.
    public static let keepTime: TimeInterval = 3600

    /// The offered files, to tell whether a repeated offer is about the same ones.
    private struct Description: Codable, Equatable {
        struct File: Codable, Equatable {
            var name: String
            var size: UInt64
            var sha256: Data
        }

        var files: [File]
        var isFinished = false

        /// The user does not want it; missing in what an earlier version wrote.
        var isCancelled: Bool?

        /// Transfer id and time of the pause while it is paused.
        var heldID: String?
        var heldSince: Date?

        /// The PC it comes from; missing in what an earlier version wrote.
        var pcID: String?
    }

    private let folder: URL

    /// Creates a store.
    /// - Parameter folder: Its own folder; created when needed.
    public init(folder: URL) {
        self.folder = folder
    }

    /// Prepares the files of an offer: continues what was kept when the offer is about the same files,
    /// starts from the beginning otherwise.
    /// - Parameters:
    ///   - offer: The PC's offer.
    ///   - pcID: The PC. What another one sent under the same id is not continued.
    ///   - now: Current time.
    public func open(_ offer: Fenpo_V1_TransferOffer, from pcID: String? = nil, now: Date = Date()) throws -> PartialTransfer {
        removeExpired(now: now)
        let place = place(of: offer.transferID)
        var description = Description(files: offer.files.map { file in
            Description.File(name: file.name, size: file.size, sha256: file.sha256)
        })
        description.pcID = pcID
        let sizes = offer.files.map(\.size)
        let files = sizes.indices.map { place.appendingPathComponent("\($0)") }

        if offer.canResume, let kept = read(place), kept.isCancelled != true, kept.files == description.files, kept.pcID == nil || kept.pcID == pcID {
            if kept.isFinished {
                return PartialTransfer(id: offer.transferID, files: files, resumeFrom: sizes.reduce(0, +), isFinished: true)
            }
            let resumeFrom = try cut(files, to: sizes)
            return PartialTransfer(id: offer.transferID, files: files, resumeFrom: resumeFrom, isFinished: false)
        }

        try? FileManager.default.removeItem(at: place)
        try FileManager.default.createDirectory(at: place, withIntermediateDirectories: true)
        try write(description, to: place)
        for file in files {
            try Data().write(to: file)
        }
        return PartialTransfer(id: offer.transferID, files: files, resumeFrom: 0, isFinished: false)
    }

    /// The transfer is paused, or goes on. What is kept of a paused one stays for a day.
    /// - Parameters:
    ///   - transferID: Transfer id from the offer.
    ///   - since: When it was paused; `nil` when it goes on.
    public func hold(_ transferID: String, since: Date?) {
        let place = place(of: transferID)
        guard var description = read(place) else {
            return
        }
        description.heldID = since == nil ? nil : transferID
        description.heldSince = since
        try? write(description, to: place)
    }

    /// The paused transfers of a PC, also from before Fenpo was started again. What an earlier version
    /// kept without saying whose it is becomes this PC's: there was only one then.
    /// - Parameters:
    ///   - pcID: The active PC.
    ///   - now: Current time.
    public func held(from pcID: String? = nil, now: Date = Date()) -> [HeldTransfer] {
        removeExpired(now: now)
        let places = (try? FileManager.default.contentsOfDirectory(at: folder, includingPropertiesForKeys: nil)) ?? []
        return places.compactMap { place in
            guard var description = read(place), let id = description.heldID, let since = description.heldSince, !description.isFinished, description.isCancelled != true, !description.files.isEmpty else {
                return nil
            }
            if let pcID, description.pcID == nil {
                description.pcID = pcID
                try? write(description, to: place)
            }
            guard description.pcID == pcID else {
                return nil
            }
            var done: UInt64 = 0
            for (index, file) in description.files.enumerated() {
                let there = min((try? FileFingerprint(of: place.appendingPathComponent("\(index)")).size) ?? 0, file.size)
                done += there
                if there < file.size {
                    break
                }
            }
            return HeldTransfer(id: id, names: description.files.map(\.name), sizes: description.files.map(\.size), bytesDone: done, since: since)
        }
    }

    /// The files were moved to where they belong. Remembers it for a while: the PC offers the transfer
    /// once more when the connection broke before it heard so.
    /// - Parameter transferID: Transfer id from the offer.
    public func finish(_ transferID: String) {
        let place = place(of: transferID)
        guard var description = read(place) else {
            return
        }
        description.isFinished = true
        do {
            try write(description, to: place)
        } catch {
            try? FileManager.default.removeItem(at: place)
            return
        }
        for index in description.files.indices {
            try? FileManager.default.removeItem(at: place.appendingPathComponent("\(index)"))
        }
    }

    /// Throws away everything a PC sent and did not finish, with its pairing.
    /// - Parameter pcID: The PC.
    public func discardAll(from pcID: String) {
        let places = (try? FileManager.default.contentsOfDirectory(at: folder, includingPropertiesForKeys: nil)) ?? []
        for place in places where read(place)?.pcID == pcID {
            try? FileManager.default.removeItem(at: place)
        }
    }

    /// Throws away what was kept of a transfer.
    /// - Parameter transferID: Transfer id from the offer.
    public func discard(_ transferID: String) {
        try? FileManager.default.removeItem(at: place(of: transferID))
    }

    /// Throws away what was kept because the user cancelled, and remembers that for a while: the PC may
    /// not have heard of it and offer the transfer once more.
    /// - Parameter transferID: Transfer id from the offer.
    public func cancel(_ transferID: String) {
        let place = place(of: transferID)
        try? FileManager.default.removeItem(at: place)
        try? FileManager.default.createDirectory(at: place, withIntermediateDirectories: true)
        try? write(Description(files: [], isCancelled: true), to: place)
    }

    /// The user cancelled this transfer a short while ago.
    /// - Parameters:
    ///   - transferID: Transfer id from the offer.
    ///   - now: Current time.
    public func isCancelled(_ transferID: String, now: Date = Date()) -> Bool {
        removeExpired(now: now)
        return read(place(of: transferID))?.isCancelled == true
    }

    /// Throws away what nobody continued in time.
    /// - Parameter now: Current time.
    public func removeExpired(now: Date = Date()) {
        let places = (try? FileManager.default.contentsOfDirectory(at: folder, includingPropertiesForKeys: nil)) ?? []
        for place in places {
            if let since = read(place)?.heldSince {
                if now.timeIntervalSince(since) >= TransferHolds.limit {
                    try? FileManager.default.removeItem(at: place)
                }
                continue
            }
            let contents = (try? FileManager.default.contentsOfDirectory(at: place, includingPropertiesForKeys: nil)) ?? []
            let changes = contents.compactMap { try? FileFingerprint(of: $0).modified }
            guard let last = changes.max(), now.timeIntervalSince(last) < Self.keepTime else {
                try? FileManager.default.removeItem(at: place)
                continue
            }
        }
    }

    // MARK: - Private

    /// Counts the bytes that are there without a gap and removes any after the first gap.
    private func cut(_ files: [URL], to sizes: [UInt64]) throws -> UInt64 {
        var total: UInt64 = 0
        var isWhole = true
        for (file, size) in zip(files, sizes) {
            let there = (try? FileFingerprint(of: file).size) ?? 0
            guard isWhole, there <= size, FileManager.default.fileExists(atPath: file.path) else {
                // After a gap nothing counts, and a file that is too long is not to be trusted.
                try Data().write(to: file)
                isWhole = isWhole && size == 0
                continue
            }
            total += there
            isWhole = there == size
        }
        return total
    }

    private func read(_ place: URL) -> Description? {
        guard let data = try? Data(contentsOf: place.appendingPathComponent("transfer.json")) else {
            return nil
        }
        return try? JSONDecoder().decode(Description.self, from: data)
    }

    private func write(_ description: Description, to place: URL) throws {
        try JSONEncoder().encode(description).write(to: place.appendingPathComponent("transfer.json"), options: .atomic)
    }

    /// The id comes from the PC, so it does not become a path as it is.
    private func place(of transferID: String) -> URL {
        let isPlain = transferID.count <= 64 && !transferID.isEmpty && transferID.utf8.allSatisfy { byte in
            (UInt8(ascii: "0")...UInt8(ascii: "9")).contains(byte)
                || (UInt8(ascii: "A")...UInt8(ascii: "Z")).contains(byte)
                || (UInt8(ascii: "a")...UInt8(ascii: "z")).contains(byte)
                || byte == UInt8(ascii: "-")
        }
        guard !isPlain else {
            return folder.appendingPathComponent(transferID, isDirectory: true)
        }
        // FNV-1a: short, and different for different ids.
        let hash = transferID.utf8.reduce(UInt64(0xCBF2_9CE4_8422_2325)) { ($0 ^ UInt64($1)) &* 0x100_0000_01B3 }
        return folder.appendingPathComponent("id-" + String(hash, radix: 16), isDirectory: true)
    }
}
