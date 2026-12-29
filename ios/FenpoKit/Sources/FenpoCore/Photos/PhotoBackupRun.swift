/// One run of the photo backup: goes on after an item that failed, but tells an item that cannot be
/// sent from a PC that cannot take any, for example because its disk is full. Only the first counts
/// against the item.
public struct PhotoBackupRun: Sendable {
    /// Failures in a row after which the run ends without blaming the items.
    public static let maximumFailures = 3

    /// Items that failed since the last one that went.
    private var failed: [PhotoBackupState.Item] = []
    private var skipped: Set<String> = []

    /// Starts a run.
    public init() {}

    /// The next item to send in this run. The last try before the run ends goes to an item that never failed,
    /// if there is one: a few old items that cannot be sent at all would otherwise end every run.
    /// - Parameters:
    ///   - items: What still has to go, oldest first.
    ///   - doubtful: Items that failed in this run or an earlier one.
    public func next(in items: [PhotoBackupState.Item], doubtful: Set<String> = []) -> PhotoBackupState.Item? {
        let left = items.filter { !skipped.contains($0.id) }
        if failed.count == Self.maximumFailures - 1, let fresh = left.first(where: { !doubtful.contains($0.id) }) {
            return fresh
        }
        return left.first
    }

    /// An item did not go.
    /// - Parameter item: The item.
    /// - Returns: Whether another one is worth a try.
    public mutating func failed(_ item: PhotoBackupState.Item) -> Bool {
        failed.append(item)
        skipped.insert(item.id)
        return failed.count < Self.maximumFailures
    }

    /// An item went, so the PC can take them.
    /// - Returns: The items before it whose failure was their own.
    public mutating func saved() -> [PhotoBackupState.Item] {
        defer {
            failed = []
        }
        return failed
    }
}
