import Foundation

/// Showing the iPhone's storage on the PC. Apple allows it only with the user's permission and only on the
/// way between two devices in one network, never over the internet.
public enum StorageShare {
    /// The Settings switch; off until the user turns it on.
    public static let enabledKey = "feature.storage"

    /// Whether the user wants the PC to show the storage.
    /// - Parameter defaults: App Group defaults.
    public static func isEnabled(in defaults: UserDefaults?) -> Bool {
        defaults?.bool(forKey: enabledKey) ?? false
    }

    /// Whether the storage may go this way: a VPN can lead through the internet.
    /// - Parameter way: How the data channel reaches the PC.
    public static func mayGo(over way: NetworkWay) -> Bool {
        way != .vpn
    }

    /// What to tell the PC.
    /// - Parameters:
    ///   - total: Bytes of the whole storage; `nil` when iOS does not say or the switch is off.
    ///   - free: Bytes the user can still fill.
    /// - Returns: The sizes; a total of 0 makes the PC forget what it knew.
    public static func state(total: Int64?, free: Int64?) -> (total: UInt64, free: UInt64) {
        guard let total, let free, total > 0 else {
            return (0, 0)
        }
        return (UInt64(total), UInt64(min(max(free, 0), total)))
    }
}
