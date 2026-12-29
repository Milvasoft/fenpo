import FenpoCore
import FenpoProtocol
import Foundation
import Testing

struct PairedPCListTests {
    func pc(_ id: String, name: String = "PC", pairedAt: TimeInterval = 1_000) -> PairedPCRecord {
        PairedPCRecord(pcID: id, name: name, certificateSHA256: [1, 2], endpoints: ["10.0.0.2:47110"], pairedAt: Date(timeIntervalSinceReferenceDate: pairedAt))
    }

    /// As the version with one PC wrote it.
    let single = Data(#"{"pcID":"a","name":"Office PC","certificateSHA256":[1,2],"endpoints":["10.0.0.2:47110"],"bluetoothConfirmed":true,"pairedAt":1000}"#.utf8)

    @Test
    func anotherPCKeepsTheEarlierOnes() {
        var list = PairedPCList()
        list.add(pc("a"))
        list.add(pc("b"))
        #expect(list.active?.pcID == "b")
        #expect(list.pcs.map(\.pcID) == ["b", "a"])
        #expect(list["a"]?.filesDomainID != list["b"]?.filesDomainID)
    }

    @Test
    func theSamePCReplacesItsRecord() throws {
        var list = PairedPCList()
        list.add(pc("a", name: "Old"))
        let place = try #require(list["a"]?.filesDomain)
        list.add(pc("b"))
        list.add(pc("a", name: "New", pairedAt: 2_000))
        #expect(list.pcs.map(\.pcID) == ["a", "b"])
        #expect(list.active?.name == "New")
        #expect(list.active?.filesDomain == place)
    }

    @Test
    func changesOnlyToAPairedPC() {
        var list = PairedPCList([pc("a"), pc("b"), pc("c")])
        let same = list.use("a")
        let unknown = list.use("x")
        let other = list.use("c")
        #expect([same, unknown, other] == [false, false, true])
        #expect(list.pcs.map(\.pcID) == ["c", "a", "b"])
    }

    @Test
    func removingOneLeavesTheOthers() {
        var list = PairedPCList([pc("a"), pc("b"), pc("c")])
        list.remove("b")
        #expect(list.active?.pcID == "a")
        list.remove("a")
        #expect(list.active?.pcID == "c")
        let gone = list.update(pc("a"))
        #expect(!gone)
        #expect(list.pcs.count == 1)
        list.remove("c")
        #expect(list.active == nil)
    }

    @Test
    func anUpdateDoesNotChangeTheActivePC() {
        var list = PairedPCList([pc("a"), pc("b")])
        let isKept = list.update(pc("b", name: "Renamed"))
        #expect(isKept)
        #expect(list.active?.pcID == "a")
        #expect(list["b"]?.name == "Renamed")
    }

    @Test
    func anAccessoryOfAnotherPCStays() {
        let accessory = UUID()
        var second = pc("b")
        second.bluetoothIdentifier = accessory
        let list = PairedPCList([pc("a"), second])
        #expect(list.isUsed(accessory, byOtherThan: "a"))
        #expect(!list.isUsed(accessory, byOtherThan: "b"))
    }

    // MARK: - Storage

    @Test
    func theEarlierPairingIsTheList() throws {
        let list = try #require(PairedPCList.read(list: nil, record: single))
        #expect(list.pcs.count == 1)
        #expect(list.active?.name == "Office PC")
        #expect(list.active?.bluetoothConfirmed == true)
        // Its place in the Files app stays, too.
        #expect(list.active?.filesDomainID == "pc")
    }

    @Test
    func aListThatCannotBeReadLeavesTheEarlierPairing() {
        #expect(PairedPCList.read(list: Data("damaged".utf8), record: single)?.active?.pcID == "a")
        #expect(PairedPCList.read(list: Data("[{}]".utf8), record: single)?.active?.pcID == "a")
        #expect(PairedPCList.read(list: Data("damaged".utf8), record: nil) == nil)
        #expect(PairedPCList.read(list: nil, record: Data("damaged".utf8)) == nil)
        #expect(PairedPCList.read(list: nil, record: nil) == nil)
    }

    @Test
    func oneDamagedRecordDoesNotTakeTheOthers() throws {
        let stored = try #require(try PairedPCList([pc("b"), pc("c")]).stored().list)
        let text = String(decoding: stored, as: UTF8.self)
        let damaged = Data(("[{\"pcID\":\"x\"}," + text.dropFirst()).utf8)
        #expect(PairedPCList.read(list: damaged, record: nil)?.pcs.map(\.pcID) == ["b", "c"])
    }

    @Test
    func whatIsStoredComesBackAndEarlierVersionsFindTheActivePC() throws {
        var list = try #require(PairedPCList.read(list: nil, record: single))
        list.add(pc("b"))
        let changed = list.use("a")
        #expect(changed)
        let stored = try list.stored()
        #expect(PairedPCList.read(list: stored.list, record: stored.record) == list)
        let forEarlier = try JSONDecoder().decode(PairedPCRecord.self, from: try #require(stored.record))
        #expect(forEarlier.pcID == "a")
        let empty = try PairedPCList().stored()
        #expect(empty.list == nil)
        #expect(empty.record == nil)
    }

    /// Stopped between the two writes, or an earlier version of Fenpo paired meanwhile.
    @Test
    func theListAndTheSingleRecordCanDiffer() throws {
        let encoder = JSONEncoder()
        let list = try PairedPCList([pc("a"), pc("b")]).stored().list
        // The change to b was not finished: a stays the active one.
        #expect(PairedPCList.read(list: list, record: try encoder.encode(pc("b")))?.active?.pcID == "a")
        let added = try #require(PairedPCList.read(list: list, record: try encoder.encode(pc("c"))))
        #expect(added.pcs.map(\.pcID) == ["c", "a", "b"])
        #expect(added["c"]?.filesDomainID != added["a"]?.filesDomainID)
        let again = try #require(PairedPCList.read(list: list, record: try encoder.encode(pc("b", name: "New", pairedAt: 5_000))))
        #expect(again.active?.name == "New")
        #expect(again.pcs.count == 2)
    }
}

/// What belongs to one PC does not reach another.
struct SeveralPCsTests {
    func withDefaults(_ body: (UserDefaults) throws -> Void) throws {
        let name = "pcs-\(UUID().uuidString)"
        let defaults = try #require(UserDefaults(suiteName: name))
        defer {
            defaults.removePersistentDomain(forName: name)
        }
        try body(defaults)
    }

    @Test
    func eachPCHasItsOwnPhotoBackup() throws {
        try withDefaults { defaults in
            let store = PhotoBackupStore(defaults: defaults)
            store.save(PhotoBackupState(from: Date(timeIntervalSince1970: 5)), for: "a")
            store.set(true, for: "a")
            #expect(store.isOn(for: "a"))
            #expect(!store.isOn(for: "b"))
            #expect(store.state(for: "b") == nil)
            store.set(true, for: "b")
            store.remove("a")
            #expect(!store.isOn(for: "a"))
            #expect(store.state(for: "a") == nil)
            #expect(store.isOn(for: "b"))
        }
    }

    @Test
    func theBackupFromBeforeGoesOnForItsPC() throws {
        try withDefaults { defaults in
            let state = PhotoBackupState(from: Date(timeIntervalSince1970: 5))
            defaults.set(true, forKey: "feature.photoBackup")
            defaults.set(try JSONEncoder().encode(state), forKey: "photoBackup.state")
            defaults.set("a", forKey: "photoBackup.pc")
            let store = PhotoBackupStore(defaults: defaults)
            #expect(store.isOn(for: "a"))
            #expect(store.state(for: "a") == state)
            #expect(!store.isOn(for: "b"))
            store.set(false, for: "b")
            #expect(store.isOn(for: "a"))
            #expect(store.state(for: "a") == state)
            #expect(defaults.string(forKey: "photoBackup.pc") == nil)
        }
    }

    @Test
    func theCommandsOfBothPCsStay() throws {
        try withDefaults { defaults in
            defaults.set(Data(#"{"pcID":"a","commands":[{"id":"1","name":"Open","asksFirst":false}]}"#.utf8), forKey: "pcCommands")
            let store = PCCommandStore(defaults: defaults)
            #expect(store.load(for: "a").map(\.name) == ["Open"])
            #expect(store.save([PCCommand(id: "2", name: "Lock", asksFirst: true)], for: "b"))
            #expect(store.load(for: "a").map(\.name) == ["Open"])
            store.remove("a")
            #expect(store.load(for: "a").isEmpty)
            #expect(store.load(for: "b").map(\.name) == ["Lock"])
        }
    }

    @Test
    func theCameraForgetsWhatTheLastPCAskedFor() {
        var requests = CaptureRequests()
        var first = Fenpo_V1_CaptureRequest()
        first.transferID = "1"
        first.kind = .photo
        _ = requests.received(first)
        let isWanted = requests.taken("1")
        #expect(isWanted)
        var second = first
        second.transferID = "2"
        _ = requests.received(second)
        let stopped = requests.forgetPC()
        #expect(stopped == ["1"])
        #expect(requests.pending == nil)
        #expect(!requests.isSending("1"))
        #expect(requests.repeated().isEmpty)
    }

    /// One list of notes: what one PC wrote reaches the other.
    @Test
    func theNotesGoToWhicheverPCIsActive() {
        var book = NoteBook()
        let own = book.write(nil, "mine", on: "iPhone")
        #expect(own != nil)
        var fromFirst = Fenpo_V1_Note()
        fromFirst.id = "n1"
        fromFirst.text = "from the first PC"
        fromFirst.createdAt.seconds = 1_000
        fromFirst.editedAt.seconds = 1_000
        let isNew = book.take([fromFirst])
        #expect(isNew)
        let sent = book.everything().flatMap(\.notes).map(\.text)
        #expect(Set(sent) == ["mine", "from the first PC"])
    }

    @Test
    func changingAsksOnlyWhenATransferWouldStop() {
        var snapshot = SessionSnapshot.unpaired
        func transfer(_ direction: TransferRecord.Direction, isPaused: Bool = false, isBackup: Bool = false) -> ActiveTransfer {
            var transfer = ActiveTransfer(id: "1", firstFileName: "a", fileCount: 1, direction: direction, totalBytes: 1)
            transfer.isPaused = isPaused
            transfer.isBackup = isBackup
            return transfer
        }
        #expect(!snapshot.stopsTransfersOnChange)
        snapshot.activeTransfers = [transfer(.fromPC, isPaused: true), transfer(.toPC, isBackup: true)]
        #expect(!snapshot.stopsTransfersOnChange)
        snapshot.activeTransfers = [transfer(.toPC, isPaused: true)]
        #expect(snapshot.stopsTransfersOnChange)
        snapshot.activeTransfers = [transfer(.fromPC)]
        #expect(snapshot.stopsTransfersOnChange)
    }

    @Test
    func theSampleSessionChangesAndForgets() async throws {
        let session = SampleSession(snapshot: SampleSession.severalPCs())
        await session.use("sample-pc-2")
        #expect(await session.snapshot().pc?.id == "sample-pc-2")
        try await session.unpair("sample-pc-2")
        #expect(await session.snapshot().pcs.map(\.id) == ["sample-pc"])
        try await session.unpair("sample-pc")
        #expect(await session.snapshot().pc == nil)
    }
}
