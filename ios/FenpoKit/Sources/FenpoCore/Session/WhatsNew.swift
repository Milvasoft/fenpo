import Foundation

/// Shows what an update brought, once, and never to someone who just installed Fenpo.
public struct WhatsNew: @unchecked Sendable {
    /// Goes up by one with every release whose news is worth a card; the card's texts change with it.
    public static let edition = 2

    private static let key = "whatsNew.seenEdition"
    // UserDefaults is documented as safe to use from any thread.
    private let defaults: UserDefaults?

    /// Creates access to what the user has seen.
    /// - Parameter defaults: Where it is kept.
    public init(defaults: UserDefaults? = UserDefaults(suiteName: FenpoIdentifiers.appGroup)) {
        self.defaults = defaults
    }

    /// Whether to show the card now.
    /// - Parameters:
    ///   - firstVersion: Version of the first launch on this iPhone; `nil` before it was recorded.
    ///   - currentVersion: The running version.
    ///   - edition: The news this version has.
    public func isDue(firstVersion: String?, currentVersion: String, edition: Int = WhatsNew.edition) -> Bool {
        guard let defaults, let firstVersion else {
            return false
        }
        guard defaults.object(forKey: Self.key) != nil else {
            // The version they started with is no news; later ones are.
            guard firstVersion == currentVersion else {
                return true
            }
            defaults.set(edition, forKey: Self.key)
            return false
        }
        return defaults.integer(forKey: Self.key) < edition
    }

    /// The user closed the card.
    /// - Parameter edition: The news it showed.
    public func markSeen(edition: Int = WhatsNew.edition) {
        defaults?.set(edition, forKey: Self.key)
    }
}
