import Foundation

/// The PCs this iPhone is paired with, the last used first. The first one is the active one: only it
/// is connected, in the app and in every extension.
public struct PairedPCList: Equatable, Sendable {
    /// All of them, the last used first.
    public private(set) var pcs: [PairedPCRecord]

    /// The one Fenpo uses.
    public var active: PairedPCRecord? {
        pcs.first
    }

    /// Creates a list; of two records of one PC the first counts.
    /// - Parameter pcs: The PCs, the active one first.
    public init(_ pcs: [PairedPCRecord] = []) {
        var ids: Set<String> = []
        self.pcs = pcs.filter { ids.insert($0.pcID).inserted }
    }

    /// Finds a PC.
    /// - Parameter pcID: Its id.
    public subscript(pcID: String) -> PairedPCRecord? {
        pcs.first { $0.pcID == pcID }
    }

    /// Adds a new pairing and makes it the active one. The same PC paired again replaces its record and
    /// keeps its place in the Files app.
    /// - Parameters:
    ///   - record: The new pairing.
    ///   - filesDomain: Place in the Files app for a PC that was not paired before.
    public mutating func add(_ record: PairedPCRecord, filesDomain: String = UUID().uuidString) {
        var record = record
        if let previous = self[record.pcID] {
            record.filesDomain = previous.filesDomain
        } else {
            record.filesDomain = record.filesDomain ?? filesDomain
        }
        pcs.removeAll { $0.pcID == record.pcID }
        pcs.insert(record, at: 0)
    }

    /// Makes another PC the active one.
    /// - Parameter pcID: Its id.
    /// - Returns: `false` when it is not paired or is the active one already.
    public mutating func use(_ pcID: String) -> Bool {
        guard let index = pcs.firstIndex(where: { $0.pcID == pcID }), index > 0 else {
            return false
        }
        pcs.insert(pcs.remove(at: index), at: 0)
        return true
    }

    /// Changes what is known about a PC, which keeps its place in the list.
    /// - Parameter record: New record.
    /// - Returns: `false` when the PC is not paired any more: it does not come back this way.
    public mutating func update(_ record: PairedPCRecord) -> Bool {
        guard let index = pcs.firstIndex(where: { $0.pcID == record.pcID }) else {
            return false
        }
        pcs[index] = record
        return true
    }

    /// Forgets a PC; the others stay. When it was the active one, the one used before it is now.
    /// - Parameter pcID: Its id.
    /// - Returns: What was known about it.
    @discardableResult
    public mutating func remove(_ pcID: String) -> PairedPCRecord? {
        guard let index = pcs.firstIndex(where: { $0.pcID == pcID }) else {
            return nil
        }
        return pcs.remove(at: index)
    }

    /// Another PC has this Bluetooth accessory, so it must not be removed with `pcID`.
    /// - Parameters:
    ///   - identifier: The accessory.
    ///   - pcID: The PC that gives it up.
    public func isUsed(_ identifier: UUID, byOtherThan pcID: String) -> Bool {
        pcs.contains { $0.pcID != pcID && $0.bluetoothIdentifier == identifier }
    }
}

// MARK: - Storage

extension PairedPCList {
    /// A record that cannot be read does not take the others with it.
    private struct Readable: Decodable {
        let record: PairedPCRecord?

        init(from decoder: any Decoder) throws {
            record = try? PairedPCRecord(from: decoder)
        }
    }

    /// Reads the list. Fenpo used to keep one record; it still does, next to the list, for the active
    /// PC. So the earlier pairing is never moved or deleted: until the list is written for the first
    /// time it is the list, and it stands in for a list that cannot be read.
    /// - Parameters:
    ///   - list: What is stored of the list.
    ///   - record: What is stored of the single record.
    /// - Returns: `nil` when neither can be read.
    public static func read(list: Data?, record: Data?) -> PairedPCList? {
        let single = record.flatMap { try? JSONDecoder().decode(PairedPCRecord.self, from: $0) }
        guard let list, let entries = try? JSONDecoder().decode([Readable].self, from: list) else {
            return single.map { PairedPCList([$0]) }
        }
        let records = entries.compactMap(\.record)
        guard !records.isEmpty else {
            return single.map { PairedPCList([$0]) }
        }
        var result = PairedPCList(records)
        // The single record is written first. A newer pairing in it was made by an earlier version of
        // Fenpo, or the list could not be written any more.
        if let single, result[single.pcID].map({ $0.pairedAt < single.pairedAt }) ?? true {
            var single = single
            if result[single.pcID] == nil, result.pcs.contains(where: { $0.filesDomainID == single.filesDomainID }) {
                single.filesDomain = "pc-\(Int64(single.pairedAt.timeIntervalSince1970))"
            }
            result.add(single)
        }
        return result
    }

    /// What to store: the list, and the active PC's record the way earlier versions keep it. Both are
    /// `nil` for an empty list.
    public func stored() throws -> (list: Data?, record: Data?) {
        guard let active else {
            return (nil, nil)
        }
        let encoder = JSONEncoder()
        return (try encoder.encode(pcs), try encoder.encode(active))
    }
}
