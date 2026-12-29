import FenpoCore
import Foundation

/// Keeps the paired PCs in the App Group, and each one's BLE channel key and counters in the keychain.
/// What reads "the paired PC" gets the active one.
public struct PairedPCStore: Sendable {
    /// Why a pairing's secrets cannot be used.
    public enum Error: Swift.Error, Equatable, Sendable {
        /// The counters of the channel key are gone. Starting over at zero would use nonces of this
        /// key twice, so the key is lost with them.
        case countersMissing
    }

    /// Set by the first launch of every installation (`InstallRecord`): when it can be read, so can the record.
    static let installMarkerKey = "install.firstDate"

    private static let listKey = "pairing.list"
    /// The active PC's record, where versions with one PC keep theirs.
    private static let recordKey = "pairing.record"
    private static let keyService = "com.fenpo.ble-key"
    private static let countersService = "com.fenpo.ble-counters"

    private let suiteName: String?
    private let keychain: Keychain

    /// Creates a store.
    /// - Parameters:
    ///   - suiteName: UserDefaults suite; the App Group by default.
    ///   - keychain: Keychain group for secrets.
    public init(suiteName: String? = FenpoIdentifiers.appGroup, keychain: Keychain = .shared) {
        self.suiteName = suiteName
        self.keychain = keychain
    }

    private var defaults: UserDefaults {
        suiteName.flatMap(UserDefaults.init(suiteName:)) ?? .standard
    }

    /// The active PC, if any, and if it can be read now.
    public func load() -> PairedPCRecord? {
        state(isEmptyTrusted: false).value
    }

    /// Every paired PC, the active one first; empty when none is, or when it cannot be read now.
    public func list() -> PairedPCList {
        let defaults = defaults
        return PairedPCList.read(list: defaults.data(forKey: Self.listKey), record: defaults.data(forKey: Self.recordKey)) ?? PairedPCList()
    }

    /// The active PC, with "not paired" told apart from "cannot be read now".
    /// - Parameter isEmptyTrusted: The iPhone was unlocked when this process started.
    public func state(isEmptyTrusted: Bool) -> StoredState<PairedPCRecord> {
        let defaults = defaults
        let list = defaults.data(forKey: Self.listKey)
        let record = defaults.data(forKey: Self.recordKey)
        return StoredState(
            data: list ?? record,
            hasMarker: defaults.object(forKey: Self.installMarkerKey) != nil,
            isEmptyTrusted: isEmptyTrusted
        ) { _ in
            PairedPCList.read(list: list, record: record)?.active
        }
    }

    /// Reads the storage again, after it was locked when this process first looked.
    func reload() {
        defaults.synchronize()
    }

    /// Saves a new pairing with its BLE channel key and makes that PC the active one. The others stay; the
    /// same PC paired before is replaced.
    /// - Parameters:
    ///   - record: Pairing record.
    ///   - bleChannelKey: `PairingResult.ble_channel_key`.
    public func save(_ record: PairedPCRecord, bleChannelKey: [UInt8]) throws {
        try keychain.set(Data(bleChannelKey), service: Self.keyService, account: record.pcID)
        try saveCounters(BLEChannelCounters(), for: record.pcID)
        try add(record)
    }

    /// Puts a pairing in the list, without its secrets.
    func add(_ record: PairedPCRecord) throws {
        var list = list()
        list.add(record)
        try write(list)
    }

    /// Updates what is known about a PC without touching the secrets. Does nothing for one that is not
    /// paired any more.
    /// - Parameter record: New record.
    public func update(_ record: PairedPCRecord) throws {
        var list = list()
        if list.update(record) {
            try write(list)
        }
    }

    /// Makes another PC the active one. Its connections must be closed before.
    /// - Parameter pcID: PC id.
    public func use(_ pcID: String) throws {
        var list = list()
        if list.use(pcID) {
            try write(list)
        }
    }

    /// The single record first: `PairedPCList.read` finds a pairing that only got that far.
    private func write(_ list: PairedPCList) throws {
        let stored = try list.stored()
        let defaults = defaults
        for (key, data) in [(Self.recordKey, stored.record), (Self.listKey, stored.list)] {
            if let data {
                defaults.set(data, forKey: key)
            } else {
                defaults.removeObject(forKey: key)
            }
        }
    }

    /// The BLE channel key of a PC.
    /// - Parameter pcID: PC id.
    public func bleChannelKey(for pcID: String) throws -> [UInt8]? {
        try keychain.data(service: Self.keyService, account: pcID).map(Array.init)
    }

    /// Persisted AES-GCM counters of a PC's channel key. They are written together with the key, so
    /// there is no key without them.
    /// - Parameter pcID: PC id.
    /// - Throws: `Error.countersMissing`, or `KeychainError` while the keychain cannot be read.
    public func counters(for pcID: String) throws -> BLEChannelCounters {
        guard let data = try keychain.data(service: Self.countersService, account: pcID) else {
            throw Error.countersMissing
        }
        guard let counters = try? JSONDecoder().decode(BLEChannelCounters.self, from: data) else {
            throw Error.countersMissing
        }
        return counters
    }

    /// Saves AES-GCM counters; call after every seal and open.
    /// - Parameters:
    ///   - counters: Current counters.
    ///   - pcID: PC id.
    public func saveCounters(_ counters: BLEChannelCounters, for pcID: String) throws {
        try keychain.set(try JSONEncoder().encode(counters), service: Self.countersService, account: pcID)
    }

    /// Forgets a PC and its secrets; the others stay.
    /// - Parameter pcID: PC id.
    public func remove(_ pcID: String) throws {
        var list = list()
        guard list.remove(pcID) != nil else {
            return
        }
        try removeSecrets(for: pcID)
        try write(list)
    }

    private func removeSecrets(for pcID: String) throws {
        try keychain.delete(service: Self.keyService, account: pcID)
        try keychain.delete(service: Self.countersService, account: pcID)
    }
}

/// Facts about this phone for `Hello` and `PairingRequest`.
public enum LocalDevice {
    private static let deviceIDKey = "device.id"

    /// Stable id created on first use, shared with the extensions. Read it only after the pairing
    /// record was read or while the user pairs: before the first unlock after a restart the stored
    /// id looks missing, and a new one would replace it.
    public static var deviceID: String {
        let defaults = UserDefaults(suiteName: FenpoIdentifiers.appGroup) ?? .standard
        if let id = defaults.string(forKey: deviceIDKey) {
            return id
        }
        let id = UUID().uuidString
        defaults.set(id, forKey: deviceIDKey)
        return id
    }

    /// Operating system and version, e.g. "iOS 27.0.1", for `Hello.os_version`.
    public static var osVersion: String {
        let version = ProcessInfo.processInfo.operatingSystemVersion
        let patch = version.patchVersion > 0 ? ".\(version.patchVersion)" : ""
        return "iOS \(version.majorVersion).\(version.minorVersion)\(patch)"
    }

    /// Hardware model identifier, e.g. "iPhone14,5", for `Hello.model`.
    public static var model: String {
        var info = utsname()
        uname(&info)
        return withUnsafeBytes(of: &info.machine) { bytes in
            String(decoding: bytes.prefix { $0 != 0 }, as: UTF8.self)
        }
    }

    /// Marketing version of the running app.
    public static var appVersion: String {
        Bundle.main.object(forInfoDictionaryKey: "CFBundleShortVersionString") as? String ?? "0.0.0"
    }
}
