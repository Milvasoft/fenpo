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

    /// The next item to send in this run.
    /// - Parameter items: What still has to go, oldest first.
    public func next(in items: [PhotoBackupState.Item]) -> PhotoBackupState.Item? {
        items.first { !skipped.contains($0.id) }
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
