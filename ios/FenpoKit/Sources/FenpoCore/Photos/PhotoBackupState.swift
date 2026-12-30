import Foundation

/// Which photos and videos the backup to the PC has dealt with. Only items taken from the moment it
/// was turned on, one after the other, oldest first, each one once.
public struct PhotoBackupState: Codable, Equatable, Sendable {
    /// A photo or video as the backup sees it.
    public struct Item: Equatable, Sendable {
        /// Id in the photo library.
        public let id: String

        /// When it was taken.
        public let takenAt: Date

        /// Creates an item.
        public init(id: String, takenAt: Date) {
            self.id = id
            self.takenAt = takenAt
        }
    }

    /// Failed attempts after which an item is left out, so it does not hold up the ones after it.
    public static let maximumAttempts = 5

    /// A photo can show up in the library after a newer one, from a Watch or iCloud: ids are kept
    /// this long behind the newest one.
    static let overlap: TimeInterval = 30 * 24 * 3600

    /// Items taken before this do not belong to the backup.
    public private(set) var from: Date

    /// Items the PC has.
    public private(set) var savedCount = 0

    /// Items left out after too many attempts.
    public private(set) var skippedCount = 0

    /// When the PC last got one.
    public private(set) var lastSavedAt: Date?

    /// Items dealt with, with when they were taken.
    private var done: [String: Date] = [:]
    private var attempts: [String: Int] = [:]

    /// Items that failed without it being clear whose fault it was. Optional, so a stored state without it can be read.
    private var doubts: Set<String>?

    /// Starts a backup.
    /// - Parameter from: The moment it was turned on.
    public init(from: Date) {
        self.from = from
    }

    /// The backup was turned on again after a pause: what was taken meanwhile stays out, as the
    /// switch promises.
    /// - Parameter date: The moment it was turned on.
    public mutating func restart(from date: Date) {
        from = max(from, date)
        done = done.filter { $0.value >= from }
        attempts = [:]
        doubts = nil
    }

    /// Items that failed before; they must not take every try of a run (`PhotoBackupRun.next`).
    public var doubtful: Set<String> {
        doubts ?? []
    }

    /// An item failed, but maybe only because the PC cannot save anything now.
    /// - Parameter item: The item.
    public mutating func doubt(_ item: Item) {
        doubts = doubtful.union([item.id])
    }

    /// The items that still have to go to the PC, oldest first.
    /// - Parameter items: Items in the library, in any order.
    public func pending(in items: [Item]) -> [Item] {
        items
            .filter { $0.takenAt >= from && done[$0.id] == nil }
            .sorted { ($0.takenAt, $0.id) < ($1.takenAt, $1.id) }
    }

    /// The PC has an item now, or had it already.
    /// - Parameters:
    ///   - item: The item.
    ///   - now: Current time.
    public mutating func saved(_ item: Item, at now: Date) {
        savedCount += 1
        lastSavedAt = now
        finish(item)
    }

    /// An item could not be read or sent although the PC was there.
    /// - Parameter item: The item.
    public mutating func failed(_ item: Item) {
        let count = (attempts[item.id] ?? 0) + 1
        guard count < Self.maximumAttempts else {
            skippedCount += 1
            finish(item)
            return
        }
        attempts[item.id] = count
    }

    private mutating func finish(_ item: Item) {
        attempts[item.id] = nil
        doubts?.remove(item.id)
        done[item.id] = item.takenAt
    }

    /// Forgets ids that are no longer needed, once nothing is pending.
    public mutating func tidy() {
        guard let newest = done.values.max() else {
            return
        }
        from = max(from, newest.addingTimeInterval(-Self.overlap))
        done = done.filter { $0.value >= from }
    }
}

/// The photo backup as Settings shows it.
public struct PhotoBackupStatus: Equatable, Sendable {
    /// What the backup does now, or what it waits for.
    public enum Phase: Equatable, Sendable {
        /// The switch is off.
        case off

        /// Fenpo may not read the photos.
        case needsAccess

        /// Fenpo on the PC does not know the backup.
        case unsupportedByPC

        /// The backup is switched off on the PC, or was stopped; it is asked again with the next connection.
        case declinedByPC

        /// An item is on its way.
        case running

        /// Items wait for the PC.
        case waiting

        /// Nothing is left to send.
        case upToDate
    }

    /// What the backup does now.
    public var phase: Phase

    /// Items that still have to go.
    public var pendingCount: Int

    /// Items the PC has.
    public var savedCount: Int

    /// Items left out because they could not be sent.
    public var skippedCount: Int

    /// When the PC last got one.
    public var lastSavedAt: Date?

    /// Creates a status.
    public init(phase: Phase, pendingCount: Int = 0, savedCount: Int = 0, skippedCount: Int = 0, lastSavedAt: Date? = nil) {
        self.phase = phase
        self.pendingCount = pendingCount
        self.savedCount = savedCount
        self.skippedCount = skippedCount
        self.lastSavedAt = lastSavedAt
    }

    /// Finds the phase.
    /// - Parameters:
    ///   - isOn: The switch.
    ///   - hasAccess: Fenpo may read photos.
    ///   - isSupported: The PC knows the backup; `nil` while no PC is connected.
    ///   - isDeclined: The PC said no on this connection.
    ///   - isRunning: An item is on its way.
    ///   - pendingCount: Items that still have to go.
    public static func phase(isOn: Bool, hasAccess: Bool, isSupported: Bool?, isDeclined: Bool, isRunning: Bool, pendingCount: Int) -> Phase {
        guard isOn else {
            return .off
        }
        guard hasAccess else {
            return .needsAccess
        }
        if isSupported == false {
            return .unsupportedByPC
        }
        if isDeclined {
            return .declinedByPC
        }
        if isRunning {
            return .running
        }
        return pendingCount > 0 ? .waiting : .upToDate
    }
}
