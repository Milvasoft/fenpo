@testable import FenpoApple
import FenpoCore
import Foundation
import Testing

/// The record in its own defaults suite; the keychain part needs an entitled host and is not touched.
struct PairedPCStoreTests {
    let suiteName = "test.paired-pc.\(UUID().uuidString)"

    private func withStore(_ body: (PairedPCStore, UserDefaults) throws -> Void) throws {
        let defaults = try #require(UserDefaults(suiteName: suiteName))
        defer {
            defaults.removePersistentDomain(forName: suiteName)
        }
        try body(PairedPCStore(suiteName: suiteName), defaults)
    }

    @Test
    func tellsNothingPairedFromNotReadable() throws {
        try withStore { store, defaults in
            #expect(store.state(isEmptyTrusted: false) == .unreadable)
            #expect(store.state(isEmptyTrusted: true) == .empty)

            defaults.set(Date.now, forKey: PairedPCStore.installMarkerKey)
            #expect(store.state(isEmptyTrusted: false) == .empty)

            defaults.set(Data("damaged".utf8), forKey: "pairing.record")
            #expect(store.state(isEmptyTrusted: true) == .unreadable)
        }
    }

    @Test
    func readsRecordsWithAndWithoutTheNewerFields() throws {
        try withStore { store, defaults in
            var record = PairedPCRecord(pcID: "pc-1", name: "Office PC", certificateSHA256: [1, 2], endpoints: ["10.0.0.2:47110"])
            record.bluetoothConfirmed = true
            try store.update(record)
            #expect(store.load() == nil)
            try store.add(record)
            #expect(store.load()?.bluetoothConfirmed == true)

            // As released versions wrote it.
            defaults.removeObject(forKey: "pairing.list")
            let old = #"{"pcID":"pc-1","name":"Office PC","certificateSHA256":[1,2],"endpoints":[],"pairedAt":0}"#
            defaults.set(Data(old.utf8), forKey: "pairing.record")
            let loaded = try #require(store.load())
            #expect(loaded.pcID == "pc-1")
            #expect(loaded.bluetoothConfirmed == nil)
            #expect(loaded.bluetoothReachedAnotherPC == nil)
        }
    }

    @Test
    func keepsSeveralPCsAndUsesOne() throws {
        try withStore { store, _ in
            try store.add(PairedPCRecord(pcID: "pc-1", name: "Office PC", certificateSHA256: [1], endpoints: []))
            try store.add(PairedPCRecord(pcID: "pc-2", name: "Home PC", certificateSHA256: [2], endpoints: []))
            #expect(store.load()?.pcID == "pc-2")
            try store.use("pc-1")
            #expect(store.load()?.pcID == "pc-1")
            #expect(store.list().pcs.map(\.pcID) == ["pc-1", "pc-2"])
        }
    }
}
