import Foundation

/// What the phone remembers about a paired PC.
public struct PairedPCRecord: Codable, Equatable, Sendable {
    /// Stable PC id.
    public var pcID: String

    /// User visible name.
    public var name: String

    /// SHA-256 of the PC certificate, pinned on every connection.
    public var certificateSHA256: [UInt8]

    /// Last known data channel addresses, as `host:port`.
    public var endpoints: [String]

    /// Bluetooth identifier of the PC as AccessorySetupKit reported it.
    public var bluetoothIdentifier: UUID?

    /// When pairing finished.
    public var pairedAt: Date

    /// Set when the Bluetooth accessory is, or by its name may be, another Fenpo PC; the phone stops
    /// using it until the user decides. `nil` in records from before this was checked.
    public var bluetoothReachedAnotherPC: Bool?

    /// The accessory answered as this PC, or the user said it is this PC: its name is not checked
    /// any more. `false` right after the user picked it; `nil` in records from before this was kept,
    /// whose accessory counts as known.
    public var bluetoothConfirmed: Bool?

    /// Network adapters that can wake the PC, as it last sent them; `nil` in records from before this.
    public var wakeTargets: [WakeTarget]?

    /// Name of the PC's own place in the Files app, so nothing kept there of one PC shows under another;
    /// `nil` for the PC that was paired when there could be only one.
    public var filesDomain: String?

    /// The PC's place in the Files app.
    public var filesDomainID: String {
        filesDomain ?? Self.firstFilesDomain
    }

    /// The place of the PC from before.
    public static let firstFilesDomain = "pc"

    /// Creates a record.
    public init(pcID: String, name: String, certificateSHA256: [UInt8], endpoints: [String], bluetoothIdentifier: UUID? = nil, pairedAt: Date = .now) {
        self.pcID = pcID
        self.name = name
        self.certificateSHA256 = certificateSHA256
        self.endpoints = endpoints
        self.bluetoothIdentifier = bluetoothIdentifier
        self.pairedAt = pairedAt
    }
}
