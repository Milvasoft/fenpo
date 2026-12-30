import FenpoCore
import Foundation
import Testing

struct ActionsTests {
    @Test
    func registryReportsUnavailableUntilTheAppRegisters() throws {
        // The shared registry is process-wide; this is the only test that touches it.
        let registry = FenpoActionsRegistry.shared
        if registry.current == nil {
            #expect(throws: FenpoActionError.unavailableHere) {
                try registry.require()
            }
        }
        registry.register(SampleActions())
        #expect(registry.current != nil)
        _ = try registry.require()
    }

    @Test
    func sampleActionsRejectEmptyText() async throws {
        let actions = SampleActions()
        await #expect(throws: FenpoActionError.emptyText) {
            try await actions.sendText("")
        }
        try await actions.sendText("merhaba")
        await #expect(throws: FenpoActionError.emptyText) {
            try await actions.sendClipboard(ClipboardPayload(.image(Data(), mimeType: "image/png")))
        }
        try await actions.sendClipboard(ClipboardPayload(.text("merhaba")))
        #expect(try await actions.fetchPCClipboard().isEmpty == false)
    }
}

struct StorageShareTests {
    @Test
    func isOffUntilTheUserTurnsItOn() throws {
        let defaults = try #require(UserDefaults(suiteName: "StorageShareTests.\(UUID().uuidString)"))
        #expect(!StorageShare.isEnabled(in: defaults))
        defaults.set(true, forKey: StorageShare.enabledKey)
        #expect(StorageShare.isEnabled(in: defaults))
        #expect(!StorageShare.isEnabled(in: nil))
    }

    @Test
    func neverGoesThroughAVPN() {
        #expect(NetworkWay.allCases.filter(StorageShare.mayGo) == [.wifi, .hotspot])
    }

    @Test
    func unknownSizesMakeThePCForget() {
        #expect(StorageShare.state(total: 128, free: 40) == (128, 40))
        #expect(StorageShare.state(total: 128, free: 200) == (128, 128))
        #expect(StorageShare.state(total: 128, free: -1) == (128, 0))
        #expect(StorageShare.state(total: nil, free: 40) == (0, 0))
        #expect(StorageShare.state(total: 128, free: nil) == (0, 0))
    }
}

struct FocusSyncTests {
    @Test
    func switchIsOnUntilTurnedOff() throws {
        let defaults = try #require(UserDefaults(suiteName: "FocusSyncTests.\(UUID().uuidString)"))
        #expect(FocusSync.isEnabled(in: defaults))
        defaults.set(false, forKey: FocusSync.enabledKey)
        #expect(!FocusSync.isEnabled(in: defaults))
        #expect(FocusSync.isEnabled(in: nil))
    }

    @Test
    func reportsFocusOnlyWhenBothAreOn() {
        #expect(FocusSync.reportedState(filterActive: true, enabled: true))
        #expect(!FocusSync.reportedState(filterActive: true, enabled: false))
        #expect(!FocusSync.reportedState(filterActive: false, enabled: true))
    }
}
