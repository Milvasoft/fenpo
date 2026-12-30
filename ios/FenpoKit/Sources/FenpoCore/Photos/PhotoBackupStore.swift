import Foundation

/// Keeps the photo backup's switch and state, for each PC its own: a photo goes only to a PC the
/// backup was turned on for.
public struct PhotoBackupStore: @unchecked Sendable {
    private struct Entry: Codable {
        var isOn: Bool
        var state: PhotoBackupState?
    }

    private static let key = "photoBackup.pcs"
    // Where it was while there could be only one PC.
    private static let singleEnabledKey = "feature.photoBackup"
    private static let singleStateKey = "photoBackup.state"
    private static let singlePCKey = "photoBackup.pc"

    // UserDefaults is documented as safe to use from any thread.
    private let defaults: UserDefaults?

    /// Creates a store.
    /// - Parameter defaults: Where it is kept.
    public init(defaults: UserDefaults? = UserDefaults(suiteName: FenpoIdentifiers.appGroup)) {
        self.defaults = defaults
    }

    /// The switch is on for a PC.
    /// - Parameter pcID: The PC.
    public func isOn(for pcID: String) -> Bool {
        entries[pcID]?.isOn ?? false
    }

    /// Turns the switch on or off for a PC.
    /// - Parameters:
    ///   - isOn: New state.
    ///   - pcID: The PC.
    public func set(_ isOn: Bool, for pcID: String) {
        change(pcID) { $0.isOn = isOn }
    }

    /// What was backed up to a PC; `nil` when nothing ever was.
    /// - Parameter pcID: The PC.
    public func state(for pcID: String) -> PhotoBackupState? {
        entries[pcID]?.state
    }

    /// Keeps the state of a PC's backup.
    /// - Parameters:
    ///   - state: New state.
    ///   - pcID: The PC.
    public func save(_ state: PhotoBackupState, for pcID: String) {
        change(pcID) { $0.state = state }
    }

    /// The PC was removed: paired again, it must not get photos without being asked for.
    /// - Parameter pcID: The PC.
    public func remove(_ pcID: String) {
        var all = entries
        all[pcID] = nil
        write(all)
    }

    private func change(_ pcID: String, _ change: (inout Entry) -> Void) {
        var all = entries
        var entry = all[pcID] ?? Entry(isOn: false)
        change(&entry)
        all[pcID] = entry
        write(all)
    }

    private func write(_ entries: [String: Entry]) {
        guard let defaults, let data = try? JSONEncoder().encode(entries) else {
            return
        }
        defaults.set(data, forKey: Self.key)
        for key in [Self.singleEnabledKey, Self.singleStateKey, Self.singlePCKey] {
            defaults.removeObject(forKey: key)
        }
    }

    private var entries: [String: Entry] {
        if let data = defaults?.data(forKey: Self.key) {
            return (try? JSONDecoder().decode([String: Entry].self, from: data)) ?? [:]
        }
        guard let defaults, let pcID = defaults.string(forKey: Self.singlePCKey) else {
            return [:]
        }
        let state = defaults.data(forKey: Self.singleStateKey).flatMap { try? JSONDecoder().decode(PhotoBackupState.self, from: $0) }
        return [pcID: Entry(isOn: defaults.bool(forKey: Self.singleEnabledKey), state: state)]
    }
}
