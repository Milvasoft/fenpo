import Foundation

/// Collects one page of photos whose file name contains what the PC's user typed. iOS cannot search
/// by file name, so the names are read one after the other, newest photo first.
public struct PhotoSearch: Sendable {
    /// The PC waits 15 seconds for a page. A page that has something goes out earlier; the PC asks
    /// for the rest.
    public static let patience: Duration = .seconds(5)

    /// Without a match the search goes on longer, but answers before the PC gives up.
    public static let limitWithoutMatch: Duration = .seconds(11)

    /// Number of items the page takes.
    public let limit: Int

    /// Matches on this page so far.
    public private(set) var count = 0

    /// There may be more matches after this page.
    public private(set) var hasMore = false

    private let query: String
    private let start: ContinuousClock.Instant

    /// Starts a search.
    /// - Parameters:
    ///   - query: Part of the file name, in upper or lower case.
    ///   - limit: Number of items the page takes.
    ///   - now: Current time.
    public init(query: String, limit: Int, now: ContinuousClock.Instant) {
        self.query = query
        self.limit = limit
        start = now
    }

    /// Whether to read the next name.
    /// - Parameter now: Current time.
    public mutating func goesOn(at now: ContinuousClock.Instant) -> Bool {
        guard !hasMore else {
            return false
        }
        if count > 0, now - start >= Self.patience {
            hasMore = true
            return false
        }
        // An empty page with "more" would send the PC in circles.
        return now - start < Self.limitWithoutMatch
    }

    /// Looks at one name.
    /// - Parameter name: File name of the next photo.
    /// - Returns: The photo belongs on the page.
    public mutating func takes(_ name: String) -> Bool {
        guard Self.matches(name, query: query) else {
            return false
        }
        guard count < limit else {
            hasMore = true
            return false
        }
        count += 1
        return true
    }

    /// Whether a file name contains the text, upper and lower case alike.
    /// - Parameters:
    ///   - name: File name.
    ///   - query: Text to look for; every name contains the empty text.
    public static func matches(_ name: String, query: String) -> Bool {
        query.isEmpty || name.range(of: query, options: .caseInsensitive) != nil
    }
}
