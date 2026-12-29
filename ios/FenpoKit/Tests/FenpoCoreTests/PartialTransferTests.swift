import FenpoCore
import FenpoProtocol
import Foundation
import Testing

struct ResumeWindowTests {
    let start = ContinuousClock.now

    @Test
    func givesUpTenMinutesAfterTheLastNewByte() {
        var window = ResumeWindow(now: start)
        #expect(!window.isOver(at: start + .seconds(599)))
        #expect(window.isOver(at: start + .seconds(600)))

        window.moved(to: 10, at: start + .seconds(500))
        #expect(!window.isOver(at: start + .seconds(1_099)))
        #expect(window.isOver(at: start + .seconds(1_100)))

        // A pause takes no time from it.
        window.restart(at: start + .seconds(9_000))
        #expect(!window.isOver(at: start + .seconds(9_599)))
        #expect(window.isOver(at: start + .seconds(9_600)))
    }

    /// Starting over from the beginning is not progress until it gets further than before.
    @Test
    func bytesSentAgainDoNotCount() {
        var window = ResumeWindow(now: start)
        window.moved(to: 100, at: start + .seconds(10))
        window.moved(to: 0, at: start + .seconds(300))
        window.moved(to: 100, at: start + .seconds(400))
        #expect(window.isOver(at: start + .seconds(610)))
    }
}

struct PartialTransferStoreTests {
    let folder = FileManager.default.temporaryDirectory.appendingPathComponent("partial-\(UUID().uuidString)", isDirectory: true)

    func offer(id: String = "7F3A", sizes: [UInt64] = [3, 0, 4], name: String = "a", canResume: Bool = true) -> Fenpo_V1_TransferOffer {
        var offer = Fenpo_V1_TransferOffer()
        offer.transferID = id
        offer.canResume = canResume
        offer.files = sizes.enumerated().map { index, size in
            var file = Fenpo_V1_FileInfo()
            file.fileID = UUID().uuidString
            file.name = "\(name)\(index).txt"
            file.size = size
            return file
        }
        return offer
    }

    func append(_ bytes: [UInt8], to url: URL) throws {
        let handle = try FileHandle(forWritingTo: url)
        try handle.seekToEnd()
        try handle.write(contentsOf: Data(bytes))
        try handle.close()
    }

    @Test
    func continuesAfterTheBytesThatAreThere() throws {
        defer { try? FileManager.default.removeItem(at: folder) }
        let store = PartialTransferStore(folder: folder)
        let first = try store.open(offer())
        #expect(first.resumeFrom == 0)
        #expect(first.files.count == 3)
        try append([1, 2, 3], to: first.files[0])
        try append([4], to: first.files[2])

        // Another instance: Fenpo may have been started again in between. The file ids are new too.
        let second = try PartialTransferStore(folder: folder).open(offer())
        #expect(second.resumeFrom == 4)
        #expect(!second.isFinished)
        #expect(try Data(contentsOf: second.files[2]) == Data([4]))
    }

    @Test
    func bytesAfterAGapDoNotCount() throws {
        defer { try? FileManager.default.removeItem(at: folder) }
        let store = PartialTransferStore(folder: folder)
        let first = try store.open(offer())
        try append([1], to: first.files[0])
        try append([4, 5], to: first.files[2])
        let second = try store.open(offer())
        #expect(second.resumeFrom == 1)
        #expect(try Data(contentsOf: second.files[2]).isEmpty)
    }

    @Test
    func otherFilesStartFromTheBeginning() throws {
        defer { try? FileManager.default.removeItem(at: folder) }
        let store = PartialTransferStore(folder: folder)
        try append([1, 2], to: try store.open(offer()).files[0])
        #expect(try store.open(offer(sizes: [3, 0, 5])).resumeFrom == 0)
        try append([1, 2], to: try store.open(offer()).files[0])
        #expect(try store.open(offer(name: "b")).resumeFrom == 0)
    }

    /// An older PC does not continue transfers: the same id twice is a new start.
    @Test
    func aSenderThatCannotResumeStartsFromTheBeginning() throws {
        defer { try? FileManager.default.removeItem(at: folder) }
        let store = PartialTransferStore(folder: folder)
        try append([1, 2], to: try store.open(offer(canResume: false)).files[0])
        #expect(try store.open(offer(canResume: false)).resumeFrom == 0)
    }

    @Test
    func aFinishedTransferIsNotReceivedTwice() throws {
        defer { try? FileManager.default.removeItem(at: folder) }
        let store = PartialTransferStore(folder: folder)
        let first = try store.open(offer())
        store.finish("7F3A")
        #expect(!FileManager.default.fileExists(atPath: first.files[0].path))
        let again = try store.open(offer())
        #expect(again.isFinished)
        #expect(again.resumeFrom == 7)
    }

    @Test
    func goesAwayAfterAnHourAndOnCancel() throws {
        defer { try? FileManager.default.removeItem(at: folder) }
        let store = PartialTransferStore(folder: folder)
        try append([1, 2], to: try store.open(offer()).files[0])
        #expect(try store.open(offer(), now: Date().addingTimeInterval(3_000)).resumeFrom == 2)
        #expect(try store.open(offer(), now: Date().addingTimeInterval(3_700)).resumeFrom == 0)

        try append([1, 2], to: try store.open(offer()).files[0])
        store.discard("7F3A")
        #expect(try store.open(offer()).resumeFrom == 0)
    }

    @Test
    func aPausedTransferStaysForADay() throws {
        defer { try? FileManager.default.removeItem(at: folder) }
        let store = PartialTransferStore(folder: folder)
        let start = Date()
        let first = try store.open(offer(), now: start)
        try append([1, 2, 3], to: first.files[0])
        try append([4], to: first.files[2])
        #expect(store.held(now: start).isEmpty)

        store.hold("7F3A", since: start)
        // Fenpo was started again.
        let again = PartialTransferStore(folder: folder)
        let held = try #require(again.held(now: start.addingTimeInterval(80_000)).first)
        #expect(held.id == "7F3A")
        #expect(held.names == ["a0.txt", "a1.txt", "a2.txt"])
        #expect(held.sizes == [3, 0, 4])
        #expect(held.bytesDone == 4)

        again.hold("7F3A", since: nil)
        #expect(again.held(now: Date()).isEmpty)
        #expect(try again.open(offer()).resumeFrom == 4)

        again.hold("7F3A", since: start)
        #expect(again.held(now: start.addingTimeInterval(86_400)).isEmpty)
        #expect(try again.open(offer()).resumeFrom == 0)
    }

    @Test
    func aPausedTransferBelongsToItsPC() throws {
        let store = PartialTransferStore(folder: folder)
        defer {
            try? FileManager.default.removeItem(at: folder)
        }
        try append([1, 2, 3], to: try store.open(offer(), from: "a").files[0])
        store.hold("7F3A", since: Date())
        #expect(store.held(from: "b").isEmpty)
        #expect(store.held(from: "a").count == 1)
        // Another PC does not go on with it, whatever id it uses.
        #expect(try store.open(offer(), from: "a").resumeFrom == 3)
        #expect(try store.open(offer(), from: "b").resumeFrom == 0)

        // From a version that knew one PC only.
        try append([1, 2, 3], to: try store.open(offer(id: "9C"), from: nil).files[0])
        store.hold("9C", since: Date())
        #expect(store.held(from: "a").map(\.id) == ["9C"])
        #expect(store.held(from: "b").isEmpty)
        store.discardAll(from: "a")
        #expect(store.held(from: "a").isEmpty)
    }

    /// The PC repeats an offer when it did not hear that the user cancelled.
    @Test
    func aCancelledTransferStaysCancelledForAnHour() throws {
        defer { try? FileManager.default.removeItem(at: folder) }
        let store = PartialTransferStore(folder: folder)
        try append([1, 2], to: try store.open(offer()).files[0])
        #expect(!store.isCancelled("7F3A"))

        store.cancel("7F3A")
        #expect(PartialTransferStore(folder: folder).isCancelled("7F3A"))
        #expect(!store.isCancelled("other"))
        #expect(!store.isCancelled("7F3A", now: Date().addingTimeInterval(3_700)))
        #expect(try store.open(offer()).resumeFrom == 0)
    }

    @Test
    func idsStayInsideTheFolder() throws {
        defer { try? FileManager.default.removeItem(at: folder) }
        let store = PartialTransferStore(folder: folder)
        for id in ["../../outside", "", "a/b", String(repeating: "x", count: 300)] {
            let transfer = try store.open(offer(id: id))
            #expect(transfer.files[0].deletingLastPathComponent().deletingLastPathComponent().standardizedFileURL.path == folder.standardizedFileURL.path)
        }
        #expect(try FileManager.default.contentsOfDirectory(atPath: folder.path).count == 4)
    }
}

struct FileFingerprintTests {
    @Test
    func changesWithTheFile() throws {
        let file = FileManager.default.temporaryDirectory.appendingPathComponent("\(UUID().uuidString).txt")
        defer { try? FileManager.default.removeItem(at: file) }
        try Data([1, 2]).write(to: file)
        let before = try FileFingerprint(of: file)
        #expect(try FileFingerprint(of: file) == before)
        try Data([1, 2, 3]).write(to: file)
        #expect(try FileFingerprint(of: file) != before)
    }
}
