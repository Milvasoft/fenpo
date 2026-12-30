/// What a Bluetooth error says about the pairing between iPhone and PC.
public enum BluetoothFault: Equatable, Sendable {
    /// The PC deleted the Bluetooth pairing; the iPhone still has it.
    case pairingRemoved

    /// The PC's encrypted characteristic was refused: the pairing was declined or does not fit.
    case accessRefused

    /// Anything else, for example out of range. Trying again helps.
    case other

    /// `CBErrorDomain` and `CBATTErrorDomain`, spelled out so this builds without CoreBluetooth.
    /// `BluetoothFaultConstantsTests` in FenpoAppleTests compares them, and the codes, with the framework.
    public static let connectionDomain = "CBErrorDomain"
    public static let attributeDomain = "CBATTErrorDomain"

    /// `CBError.peerRemovedPairingInformation`.
    public static let pairingRemovedCode = 14

    /// `CBATTError` insufficient authentication, authorization, encryption key size and encryption.
    public static let accessRefusedCodes: Set<Int> = [5, 8, 12, 15]

    /// Reads an error of CoreBluetooth.
    /// - Parameters:
    ///   - domain: Error domain.
    ///   - code: Error code.
    public init(domain: String, code: Int) {
        if domain == Self.connectionDomain, code == Self.pairingRemovedCode {
            self = .pairingRemoved
        } else if domain == Self.attributeDomain, Self.accessRefusedCodes.contains(code) {
            self = .accessRefused
        } else {
            self = .other
        }
    }

    /// Whether to stop trying until the user has done something. A PC that worked before gets a
    /// second chance after a refusal: iOS may have been slow to encrypt the link.
    /// - Parameters:
    ///   - inARow: Refusals without success in between, this one included.
    ///   - isKnownPC: The accessory worked before.
    public func stopsRetrying(inARow: Int, isKnownPC: Bool) -> Bool {
        switch self {
        case .pairingRemoved:
            true
        case .accessRefused:
            !isKnownPC || inARow >= 2
        case .other:
            false
        }
    }
}

/// Whether the messages from the PC can be read. When the two sides have different channel keys,
/// for example after the PC was paired again while the iPhone missed the answer, every message
/// fails and the channel only looks connected.
public struct SealedMessageHealth: Sendable {
    /// Time without a readable message after which the key counts as lost.
    public static let limit: Duration = .seconds(30)

    /// A single damaged message proves nothing.
    public static let minimumUnreadable = 2

    private var firstUnreadable: ContinuousClock.Instant?
    private var unreadable = 0

    /// Starts without any message.
    public init() {
    }

    /// A message was read: the key fits.
    public mutating func read() {
        firstUnreadable = nil
        unreadable = 0
    }

    /// A message could not be decrypted.
    /// - Parameter now: Current time.
    public mutating func failed(at now: ContinuousClock.Instant) {
        firstUnreadable = firstUnreadable ?? now
        unreadable += 1
    }

    /// Only pairing again helps.
    /// - Parameter now: Current time.
    public func isKeyLost(at now: ContinuousClock.Instant) -> Bool {
        guard let firstUnreadable, unreadable >= Self.minimumUnreadable else {
            return false
        }
        return firstUnreadable.duration(to: now) >= Self.limit
    }
}
