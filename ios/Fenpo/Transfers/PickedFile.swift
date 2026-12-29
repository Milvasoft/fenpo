import CoreTransferable
import FenpoCore
import Foundation
import UniformTypeIdentifiers

/// A photo or video from the picker, copied to a temporary file so it can be streamed to the PC.
struct PickedFile: Transferable {
    let url: URL

    // Image comes first so a Live Photo arrives as its picture, not as a .pvt bundle (a folder).
    static var transferRepresentation: some TransferRepresentation {
        FileRepresentation(importedContentType: .image, importing: copy)
        FileRepresentation(importedContentType: .movie, importing: copy)
        FileRepresentation(importedContentType: .item, importing: copy)
    }

    /// Copies files from the file picker, which are readable only until their access is given back.
    /// Runs in the background: a large file from iCloud Drive takes a while.
    /// - Parameter urls: What the picker returned.
    /// - Returns: The copies; a file that cannot be read is left out.
    static func copies(of urls: [URL]) async -> [URL] {
        urls.compactMap { url in
            let isScoped = url.startAccessingSecurityScopedResource()
            defer {
                if isScoped {
                    url.stopAccessingSecurityScopedResource()
                }
            }
            return try? copy(fileAt: url).url
        }
    }

    @Sendable
    private static func copy(_ received: ReceivedTransferredFile) throws -> PickedFile {
        try copy(fileAt: received.file)
    }

    private static func copy(fileAt file: URL) throws -> PickedFile {
        let source = try TransferPlan.sendableFile(at: file)
        let folder = FileManager.default.temporaryDirectory.appendingPathComponent("Outgoing", isDirectory: true)
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        let existing = Set((try? FileManager.default.contentsOfDirectory(atPath: folder.path)) ?? [])
        let name = TransferPlan.safeFileName(source.lastPathComponent, existing: existing)
        let target = folder.appendingPathComponent(name)
        try FileManager.default.copyItem(at: source, to: target)
        return PickedFile(url: target)
    }
}

extension OutgoingFile {
    /// Describes a local file for an offer.
    /// - Parameter url: File to send.
    init(fileAt url: URL) throws {
        let size = (try FileManager.default.attributesOfItem(atPath: url.path)[.size] as? NSNumber)?.uint64Value ?? 0
        self.init(name: url.lastPathComponent, size: size, mimeType: TransferPlan.mimeType(forExtension: url.pathExtension), url: url)
    }
}
