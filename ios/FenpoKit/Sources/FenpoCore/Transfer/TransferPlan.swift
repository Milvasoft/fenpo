import FenpoProtocol
import Foundation

/// A file the phone offers to the PC.
public struct OutgoingFile: Equatable, Sendable {
    /// Id inside the offer.
    public let fileID: String

    /// File name only, no path.
    public let name: String

    /// Size in bytes.
    public let size: UInt64

    /// MIME type.
    public let mimeType: String

    /// Where the bytes are read from.
    public let url: URL

    /// When a photo or video was taken; the PC sorts the photo backup by it.
    public let takenAt: Date?

    /// Creates a file entry.
    public init(fileID: String = UUID().uuidString, name: String, size: UInt64, mimeType: String, url: URL, takenAt: Date? = nil) {
        self.fileID = fileID
        self.name = name
        self.size = size
        self.mimeType = mimeType
        self.url = url
        self.takenAt = takenAt
    }
}

/// File transfer pieces that do not depend on a platform (protocol/README.md, "File transfer").
public enum TransferPlan {
    /// Builds the offer for a set of files.
    /// - Parameters:
    ///   - transferID: Unique id of the transfer.
    ///   - files: Files in the order their bytes will be written.
    ///   - purpose: What the transfer is for; files the user sent when left out.
    ///   - thrown: How the user threw these photos, for a PC that shows it.
    public static func offer(transferID: String, files: [OutgoingFile], purpose: Fenpo_V1_TransferPurpose = .unspecified, thrown: Fenpo_V1_PhotoThrow? = nil) -> Fenpo_V1_TransferOffer {
        var offer = Fenpo_V1_TransferOffer()
        offer.transferID = transferID
        offer.canResume = true
        offer.purpose = purpose
        if let thrown {
            offer.thrown = thrown
        }
        offer.files = files.map { file in
            var info = Fenpo_V1_FileInfo()
            info.fileID = file.fileID
            info.name = file.name
            info.size = file.size
            info.mimeType = file.mimeType
            if let takenAt = file.takenAt {
                let seconds = takenAt.timeIntervalSince1970.rounded(.down)
                info.takenAt.seconds = Int64(seconds)
                info.takenAt.nanos = Int32((takenAt.timeIntervalSince1970 - seconds) * 1_000_000_000)
            }
            return info
        }
        offer.totalBytes = files.reduce(0) { $0 + $1.size }
        return offer
    }

    /// First frame of a data connection: `[uint32 length][TransferStreamHeader]`.
    /// - Parameters:
    ///   - transferID: Transfer the connection carries.
    ///   - offset: The accept's `resume_from`: the stream carries only the bytes after it.
    public static func headerFrame(transferID: String, offset: UInt64 = 0) throws -> [UInt8] {
        var header = Fenpo_V1_TransferStreamHeader()
        header.transferID = transferID
        header.offset = offset
        return try EnvelopeFraming.frame(try header.serializedBytes())
    }

    /// Where a byte of a transfer is, counted over all files in offer order.
    /// - Parameters:
    ///   - offset: Bytes before it.
    ///   - sizes: File sizes in offer order.
    /// - Returns: The file and the bytes of it that come before; the end of the list when all bytes do,
    ///   `nil` when the transfer has fewer bytes than that.
    public static func position(of offset: UInt64, sizes: [UInt64]) -> (fileIndex: Int, inFile: UInt64)? {
        var left = offset
        for (index, size) in sizes.enumerated() {
            if left < size {
                return (index, left)
            }
            left -= size
        }
        return left == 0 ? (sizes.count, 0) : nil
    }

    /// The file whose bytes can be sent for a picked or shared item. A Live Photo arrives as a `.pvt` bundle, which is
    /// a folder holding the picture and its short movie, and only a file has bytes to send; the picture stands in for it.
    /// - Parameter url: Item from the picker or the share sheet.
    /// - Returns: The item itself when it is a file, otherwise the picture inside the folder.
    public static func sendableFile(at url: URL) throws -> URL {
        var isFolder: ObjCBool = false
        guard FileManager.default.fileExists(atPath: url.path, isDirectory: &isFolder) else {
            throw CocoaError(.fileNoSuchFile)
        }
        guard isFolder.boolValue else {
            return url
        }
        let names = try FileManager.default.contentsOfDirectory(atPath: url.path)
        guard let still = stillImage(among: names) else {
            throw CocoaError(.fileReadUnknown)
        }
        return url.appendingPathComponent(still)
    }

    /// Picks the picture among a Live Photo bundle's files.
    /// - Parameter names: File names in the bundle.
    /// - Returns: The first picture by format and then by name, nil when there is none.
    public static func stillImage(among names: [String]) -> String? {
        for format in ["heic", "heif", "jpg", "jpeg", "png"] {
            let matches = names.filter { $0.lowercased().hasSuffix(".\(format)") && !$0.hasPrefix(".") }
            if let first = matches.sorted().first {
                return first
            }
        }
        return nil
    }

    /// MIME type for a file extension, `application/octet-stream` when unknown.
    /// - Parameter fileExtension: Extension without the dot, any case.
    public static func mimeType(forExtension fileExtension: String) -> String {
        switch fileExtension.lowercased() {
        case "jpg", "jpeg": "image/jpeg"
        case "png": "image/png"
        case "heic": "image/heic"
        case "heif": "image/heif"
        case "gif": "image/gif"
        case "webp": "image/webp"
        case "mov": "video/quicktime"
        case "mp4", "m4v": "video/mp4"
        case "pdf": "application/pdf"
        case "txt", "md": "text/plain"
        case "zip": "application/zip"
        case "docx": "application/vnd.openxmlformats-officedocument.wordprocessingml.document"
        case "xlsx": "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet"
        case "pptx": "application/vnd.openxmlformats-officedocument.presentationml.presentation"
        case "mp3": "audio/mpeg"
        case "m4a": "audio/mp4"
        default: "application/octet-stream"
        }
    }

    /// A name that is safe to create in a folder: no path parts, no control characters, not hidden,
    /// and not taken by an existing file ("name (2).ext").
    /// - Parameters:
    ///   - proposed: Name from the other device.
    ///   - existing: Names already in the folder.
    public static func safeFileName(_ proposed: String, existing: Set<String>) -> String {
        let lastComponent = proposed
            .replacingOccurrences(of: "\\", with: "/")
            .split(separator: "/")
            .last
            .map(String.init) ?? ""
        var cleaned = String(lastComponent.unicodeScalars.filter { !CharacterSet.controlCharacters.contains($0) && $0 != ":" })
            .trimmingCharacters(in: .whitespacesAndNewlines)
        while cleaned.hasPrefix(".") {
            cleaned.removeFirst()
        }
        if cleaned.isEmpty {
            cleaned = "file"
        }

        guard existing.contains(cleaned) else {
            return cleaned
        }
        let base: String
        let suffix: String
        if let dot = cleaned.lastIndex(of: "."), dot != cleaned.startIndex {
            base = String(cleaned[..<dot])
            suffix = String(cleaned[dot...])
        } else {
            base = cleaned
            suffix = ""
        }
        var number = 2
        while existing.contains("\(base) (\(number))\(suffix)") {
            number += 1
        }
        return "\(base) (\(number))\(suffix)"
    }
}

/// Splits the bytes of a data connection into the offered files by their sizes.
public struct IncomingFileSplitter: Sendable {
    /// A piece of one file.
    public struct Piece: Equatable, Sendable {
        /// Index of the file in the offer.
        public let fileIndex: Int

        /// Bytes for that file.
        public let bytes: [UInt8]

        /// This piece completes the file.
        public let completesFile: Bool
    }

    private let sizes: [UInt64]
    private var fileIndex = 0
    private var writtenInFile: UInt64 = 0

    /// Bytes received for all files so far.
    public private(set) var bytesDone: UInt64 = 0

    /// Creates a splitter.
    /// - Parameters:
    ///   - sizes: File sizes in offer order.
    ///   - offset: Bytes that are there already; the stream starts after them.
    public init(sizes: [UInt64], startingAt offset: UInt64 = 0) {
        self.sizes = sizes
        if let position = TransferPlan.position(of: offset, sizes: sizes) {
            fileIndex = position.fileIndex
            writtenInFile = position.inFile
            bytesDone = offset
        }
        skipEmptyFiles()
    }

    /// Every file has all its bytes.
    public var isComplete: Bool {
        fileIndex >= sizes.count
    }

    /// Index of the file the next byte belongs to (empty files are reported as completed first).
    public var currentFileIndex: Int {
        fileIndex
    }

    /// Files with size 0 that precede the current one have no bytes; callers create them up front.
    private mutating func skipEmptyFiles() {
        while fileIndex < sizes.count && sizes[fileIndex] == 0 {
            fileIndex += 1
        }
    }

    /// Splits received bytes. Bytes beyond the last file are ignored.
    /// - Parameter bytes: Newly received bytes.
    public mutating func consume(_ bytes: [UInt8]) -> [Piece] {
        var pieces: [Piece] = []
        var offset = 0
        while offset < bytes.count && fileIndex < sizes.count {
            let remaining = sizes[fileIndex] - writtenInFile
            let take = Int(min(UInt64(bytes.count - offset), remaining))
            writtenInFile += UInt64(take)
            bytesDone += UInt64(take)
            let completes = writtenInFile == sizes[fileIndex]
            pieces.append(Piece(fileIndex: fileIndex, bytes: Array(bytes[offset..<(offset + take)]), completesFile: completes))
            offset += take
            if completes {
                fileIndex += 1
                writtenInFile = 0
                skipEmptyFiles()
            }
        }
        return pieces
    }
}
