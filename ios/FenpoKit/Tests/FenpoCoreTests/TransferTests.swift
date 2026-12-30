import FenpoCore
import FenpoProtocol
import Foundation
import Testing

struct TransferPlanTests {
    @Test
    func offerListsFilesInOrderWithTotal() {
        let files = [
            OutgoingFile(fileID: "a", name: "IMG_1.HEIC", size: 10, mimeType: "image/heic", url: URL(fileURLWithPath: "/tmp/a")),
            OutgoingFile(fileID: "b", name: "notes.txt", size: 5, mimeType: "text/plain", url: URL(fileURLWithPath: "/tmp/b")),
        ]
        let offer = TransferPlan.offer(transferID: "t1", files: files)
        #expect(offer.transferID == "t1")
        #expect(offer.files.map(\.name) == ["IMG_1.HEIC", "notes.txt"])
        #expect(offer.totalBytes == 15)
        #expect(offer.canResume)
        #expect(offer.purpose == .unspecified)
        #expect(!offer.files[0].hasTakenAt)
    }

    @Test
    func offerCarriesWhenAPhotoWasTaken() {
        let file = OutgoingFile(name: "IMG_1.HEIC", size: 10, mimeType: "image/heic", url: URL(fileURLWithPath: "/tmp/a"), takenAt: Date(timeIntervalSince1970: 1_700_000_000.5))
        let offer = TransferPlan.offer(transferID: "t1", files: [file], purpose: .photoBackup)
        #expect(offer.purpose == .photoBackup)
        #expect(offer.files[0].takenAt.seconds == 1_700_000_000)
        #expect(offer.files[0].takenAt.nanos == 500_000_000)
    }

    @Test
    func positionsCountOverAllFiles() {
        let sizes: [UInt64] = [3, 0, 4]
        #expect(TransferPlan.position(of: 0, sizes: sizes)! == (0, 0))
        #expect(TransferPlan.position(of: 2, sizes: sizes)! == (0, 2))
        #expect(TransferPlan.position(of: 3, sizes: sizes)! == (2, 0))
        #expect(TransferPlan.position(of: 6, sizes: sizes)! == (2, 3))
        #expect(TransferPlan.position(of: 7, sizes: sizes)! == (3, 0))
        #expect(TransferPlan.position(of: 8, sizes: sizes) == nil)
    }

    @Test
    func headerFrameIsABareFramedHeader() throws {
        let frame = try TransferPlan.headerFrame(transferID: "t1")
        var decoder = EnvelopeFrameDecoder()
        let payload = try #require(try decoder.append(frame).first)
        let header = try Fenpo_V1_TransferStreamHeader(serializedBytes: payload)
        #expect(header.transferID == "t1")
        #expect(header.offset == 0)
    }

    @Test
    func headerRepeatsWhereTheStreamStarts() throws {
        var decoder = EnvelopeFrameDecoder()
        let payload = try #require(try decoder.append(try TransferPlan.headerFrame(transferID: "t1", offset: 5_000_000_000)).first)
        #expect(try Fenpo_V1_TransferStreamHeader(serializedBytes: payload).offset == 5_000_000_000)
    }

    @Test(arguments: [
        ("report.pdf", Set<String>(), "report.pdf"),
        ("report.pdf", ["report.pdf"], "report (2).pdf"),
        ("report.pdf", ["report.pdf", "report (2).pdf"], "report (3).pdf"),
        ("../../etc/passwd", [], "passwd"),
        ("C:\\Users\\x\\a.txt", [], "a.txt"),
        (".hidden", [], "hidden"),
        ("", [], "file"),
        ("README", ["README"], "README (2)"),
    ] as [(String, Set<String>, String)])
    func safeFileNames(proposed: String, existing: Set<String>, expected: String) {
        #expect(TransferPlan.safeFileName(proposed, existing: existing) == expected)
    }

    @Test
    func mimeTypes() {
        #expect(TransferPlan.mimeType(forExtension: "HEIC") == "image/heic")
        #expect(TransferPlan.mimeType(forExtension: "weird") == "application/octet-stream")
    }

    @Test(arguments: [
        (["IMG_3681.MOV", "IMG_3681.HEIC"], "IMG_3681.HEIC"),
        (["IMG_3681.mov", "IMG_3681.jpg"], "IMG_3681.jpg"),
        (["b.heic", "a.heic", "a.png"], "a.heic"),
        ([".hidden.heic", "photo.png"], "photo.png"),
        (["IMG_3681.MOV", "Info.plist"], nil),
        ([], nil),
    ] as [([String], String?)])
    func stillImageOfALivePhoto(names: [String], expected: String?) {
        #expect(TransferPlan.stillImage(among: names) == expected)
    }

    @Test
    func aFileIsSentAsItIs() throws {
        let folder = try temporaryFolder()
        defer { try? FileManager.default.removeItem(at: folder) }
        let file = folder.appendingPathComponent("report.pdf")
        try Data([1]).write(to: file)
        #expect(try TransferPlan.sendableFile(at: file) == file)
    }

    @Test
    func aLivePhotoBundleIsSentAsItsPicture() throws {
        let folder = try temporaryFolder()
        defer { try? FileManager.default.removeItem(at: folder) }
        let bundle = folder.appendingPathComponent("IMG_3681.pvt")
        try FileManager.default.createDirectory(at: bundle, withIntermediateDirectories: true)
        try Data([1]).write(to: bundle.appendingPathComponent("IMG_3681.MOV"))
        try Data([2]).write(to: bundle.appendingPathComponent("IMG_3681.HEIC"))
        #expect(try TransferPlan.sendableFile(at: bundle).lastPathComponent == "IMG_3681.HEIC")
    }

    @Test
    func aFolderWithoutAPictureCannotBeSent() throws {
        let folder = try temporaryFolder()
        defer { try? FileManager.default.removeItem(at: folder) }
        #expect(throws: (any Error).self) {
            try TransferPlan.sendableFile(at: folder)
        }
    }

    private func temporaryFolder() throws -> URL {
        let folder = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString, isDirectory: true)
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        return folder
    }
}

struct IncomingPhotosTests {
    @Test(arguments: [
        ("IMG_1.HEIC", IncomingPhotos.Kind.photo),
        ("photo.jpg", .photo),
        ("screen.PNG", .photo),
        ("clip.mov", .video),
        ("movie.MP4", .video),
        ("report.pdf", nil),
        ("png", nil),
        ("archive.png.zip", nil),
    ] as [(String, IncomingPhotos.Kind?)])
    func filesAreRecognizedByName(name: String, expected: IncomingPhotos.Kind?) {
        #expect(IncomingPhotos.kind(ofFileName: name) == expected)
    }

    @Test
    func savingIsOffUntilTurnedOn() throws {
        let defaults = try #require(UserDefaults(suiteName: "IncomingPhotosTests.\(UUID().uuidString)"))
        #expect(!IncomingPhotos.isEnabled(in: defaults))
        defaults.set(true, forKey: IncomingPhotos.enabledKey)
        #expect(IncomingPhotos.isEnabled(in: defaults))
    }
}

struct IncomingFileSplitterTests {
    @Test
    func splitsAcrossFilesWithAnyChunking() {
        let sizes: [UInt64] = [3, 0, 4, 2]
        let stream: [UInt8] = Array(1...9)
        for chunk in 1...9 {
            var splitter = IncomingFileSplitter(sizes: sizes)
            var files: [Int: [UInt8]] = [:]
            var completed: [Int] = []
            var offset = 0
            while offset < stream.count {
                let end = min(offset + chunk, stream.count)
                for piece in splitter.consume(Array(stream[offset..<end])) {
                    files[piece.fileIndex, default: []] += piece.bytes
                    if piece.completesFile {
                        completed.append(piece.fileIndex)
                    }
                }
                offset = end
            }
            #expect(files[0] == [1, 2, 3], "chunk \(chunk)")
            #expect(files[2] == [4, 5, 6, 7])
            #expect(files[3] == [8, 9])
            #expect(completed == [0, 2, 3])
            #expect(splitter.isComplete)
            #expect(splitter.bytesDone == 9)
        }
    }

    /// Wherever the first connection broke, the second one completes the files.
    @Test
    func continuesAnywhere() {
        let sizes: [UInt64] = [3, 0, 4, 2]
        let stream: [UInt8] = Array(1...9)
        for start in 0...9 {
            var splitter = IncomingFileSplitter(sizes: sizes, startingAt: UInt64(start))
            #expect(splitter.bytesDone == UInt64(start))
            #expect(splitter.isComplete == (start == 9))
            var files: [Int: [UInt8]] = [:]
            for piece in splitter.consume(Array(stream[start...])) {
                files[piece.fileIndex, default: []] += piece.bytes
            }
            #expect(splitter.isComplete, "from \(start)")
            #expect(splitter.bytesDone == 9)
            #expect(files.keys.sorted().flatMap { files[$0] ?? [] } == Array(stream[start...]))
            if start < 9 {
                #expect(files[3]?.last == 9)
            }
        }
    }

    @Test
    func ignoresExtraBytesAndHandlesOnlyEmptyFiles() {
        var splitter = IncomingFileSplitter(sizes: [2])
        let pieces = splitter.consume([1, 2, 3, 4])
        #expect(pieces.map(\.bytes) == [[1, 2]])
        #expect(splitter.isComplete)

        let empty = IncomingFileSplitter(sizes: [0, 0])
        #expect(empty.isComplete)
    }
}

struct ActiveTransferTests {
    @Test
    func countsFilesLeft() {
        var transfer = ActiveTransfer(id: "t", firstFileName: "a.jpg", fileCount: 3, direction: .toPC, totalBytes: 300)
        #expect(transfer.filesLeft == 3)
        transfer.filesDone = 2
        #expect(transfer.filesLeft == 1)
        transfer.filesDone = 5
        #expect(transfer.filesLeft == 0)
    }
}
