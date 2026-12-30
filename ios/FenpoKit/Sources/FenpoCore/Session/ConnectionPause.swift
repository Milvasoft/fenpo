import Foundation

/// The user disconnected from the PC on purpose: Fenpo stays away until they connect again, also
/// after a restart and in the extensions. The pairing stays.
public struct ConnectionPause: @unchecked Sendable {
    private static let key = "connection.paused"
    // UserDefaults is documented as safe to use from any thread.
    private let defaults: UserDefaults?

    /// Creates access to the switch.
    /// - Parameter defaults: Where it is; the App Group's defaults in the app and its extensions.
    public init(defaults: UserDefaults? = UserDefaults(suiteName: FenpoIdentifiers.appGroup)) {
        self.defaults = defaults
    }

    /// Whether Fenpo stays away from the PC.
    public var isOn: Bool {
        defaults?.bool(forKey: Self.key) ?? false
    }

    /// Turns it on or off.
    /// - Parameter isOn: New state.
    public func set(_ isOn: Bool) {
        if isOn {
            defaults?.set(true, forKey: Self.key)
        } else {
            defaults?.removeObject(forKey: Self.key)
        }
    }
}
