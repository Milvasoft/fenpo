import Foundation

/// Which transfers are paused, and what the PC still has to hear about it (protocol/README.md,
/// "Pausing"). Either side pauses and either side lets go on; the newer wish wins.
public struct TransferHolds: Equatable, Sendable {
    /// A paused transfer ends after this long, in seconds.
    public static let limit: TimeInterval = 86_400

    private struct Wish: Equatable, Sendable {
        var isPaused: Bool
        var since: Date
        var isTold: Bool
    }

    private var wishes: [String: Wish] = [:]

    /// Creates an empty list.
    public init() {
    }

    /// The user or the PC pauses a transfer or lets it go on.
    /// - Parameters:
    ///   - id: Transfer id.
    ///   - isPaused: Paused, or going on.
    ///   - byPC: The PC said so and knows it.
    ///   - since: The time.
    public mutating func set(_ id: String, isPaused: Bool, byPC: Bool, since: Date = .now) {
        guard isPaused || !byPC else {
            wishes[id] = nil
            return
        }
        if isPaused, var wish = wishes[id], wish.isPaused {
            // Paused already: the day goes on.
            wish.isTold = wish.isTold || byPC
            wishes[id] = wish
            return
        }
        wishes[id] = Wish(isPaused: isPaused, since: since, isTold: byPC)
    }

    /// The transfer is paused.
    /// - Parameter id: Transfer id.
    public func isPaused(_ id: String) -> Bool {
        wishes[id]?.isPaused == true
    }

    /// The PC does not know yet what the user wants.
    /// - Parameter id: Transfer id.
    public func isUntold(_ id: String) -> Bool {
        wishes[id]?.isTold == false
    }

    /// What the PC has to hear after its `Hello`.
    public var untold: [(id: String, isPaused: Bool)] {
        wishes.filter { !$0.value.isTold }.map { ($0.key, $0.value.isPaused) }.sorted { $0.0 < $1.0 }
    }

    /// The PC was told.
    /// - Parameters:
    ///   - id: Transfer id.
    ///   - isPaused: What it was told; nothing happens when the user changed it meanwhile.
    public mutating func told(_ id: String, isPaused: Bool) {
        guard wishes[id]?.isPaused == isPaused else {
            return
        }
        if isPaused {
            wishes[id]?.isTold = true
        } else {
            wishes[id] = nil
        }
    }

    /// The transfer ended.
    /// - Parameter id: Transfer id.
    public mutating func remove(_ id: String) {
        wishes[id] = nil
    }

    /// It was paused for so long that it ends.
    /// - Parameters:
    ///   - id: Transfer id.
    ///   - now: The time.
    public func isOver(_ id: String, now: Date = .now) -> Bool {
        guard let wish = wishes[id], wish.isPaused else {
            return false
        }
        return now.timeIntervalSince(wish.since) >= Self.limit
    }
}
