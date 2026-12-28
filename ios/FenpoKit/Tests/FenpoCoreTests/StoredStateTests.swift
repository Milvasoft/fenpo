import FenpoCore
import Foundation
import Testing

struct StoredStateTests {
    private func read(_ text: String?, hasMarker: Bool = false, isEmptyTrusted: Bool = false) -> StoredState<Int> {
        StoredState(data: text.map { Data($0.utf8) }, hasMarker: hasMarker, isEmptyTrusted: isEmptyTrusted) { data in
            Int(String(decoding: data, as: UTF8.self))
        }
    }

    @Test
    func aLockedStorageIsNotEmpty() {
        #expect(read(nil) == .unreadable)
        #expect(read(nil, hasMarker: true) == .empty)
        #expect(read(nil, isEmptyTrusted: true) == .empty)
    }

    @Test
    func whatIsThereCounts() {
        #expect(read("7") == .present(7))
        #expect(read("7").value == 7)
        #expect(read("damaged", hasMarker: true, isEmptyTrusted: true) == .unreadable)
        #expect(read("damaged").isUnreadable)
    }

    /// Keys are removed in exactly one case: nothing recorded, nothing paired, and both certain.
    @Test(arguments: [
        (false, true, .empty, .removeLeftoversAndRecord),
        (false, true, .present(1), .record),
        (false, true, .unreadable, .wait),
        (false, false, .empty, .wait),
        (false, false, .present(1), .record),
        (false, false, .unreadable, .wait),
        (true, true, .empty, .nothing),
        (true, false, .unreadable, .nothing),
        (true, true, .present(1), .nothing),
    ] as [(Bool, Bool, StoredState<Int>, FirstLaunchStep)])
    func firstLaunch(isRecorded: Bool, isEmptyTrusted: Bool, pairing: StoredState<Int>, step: FirstLaunchStep) {
        #expect(FirstLaunchStep(isRecorded: isRecorded, isEmptyTrusted: isEmptyTrusted, pairing: pairing) == step)
    }
}
