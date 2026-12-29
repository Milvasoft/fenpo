import FenpoProtocol

/// Why a pairing step did not finish, as the user is told. Each reason has its own text and its own
/// way forward in the app; every error on the way there is turned into one here.
public enum PairingFailureReason: Error, Equatable, Hashable, Sendable, CaseIterable {
    /// The scanned code is not a Fenpo pairing code, or it is damaged.
    case notFenpoCode

    /// The code has a newer format: Fenpo on the iPhone is the old side.
    case newerCode

    /// No address answered and the iPhone is not on Wi-Fi.
    case noWiFi

    /// iOS does not let Fenpo use the local network.
    case localNetworkDenied

    /// No address of the PC answered.
    case pcUnreachable

    /// Something answered at the PC's address, but with another certificate.
    case wrongCertificate

    /// The code was already used or is too old.
    case codeExpired

    /// The PC said no.
    case refused

    /// Nobody answered the question on the PC.
    case noAnswer

    /// The PC knows this iPhone with another key: its user has to remove the iPhone there first.
    case otherKey

    /// The PC and the iPhone speak different protocol versions.
    case versionMismatch

    /// The connection ended after the request was sent.
    case connectionLost

    /// Bluetooth is off on the iPhone.
    case bluetoothOff

    /// Fenpo may not use Bluetooth.
    case bluetoothDenied

    /// No PC was picked, or the picked one did not connect.
    case pcNotOnBluetooth

    /// The picked PC has another Bluetooth name; the user has to say whether it is the right one.
    case otherPC

    /// The Bluetooth pairing was refused or exists on one side only.
    case bluetoothPairingLost

    /// The PC did not get access to the iPhone's notifications.
    case notificationsOff

    /// Anything else.
    case general

    /// The highest `PairingFailure` this build tells apart, announced as `PairingRequest.highest_failure`.
    /// The PC sends a newer one as `REJECTED_BY_USER`.
    public static let highestFailure = UInt32(Fenpo_V1_PairingFailure.otherKey.rawValue)

    /// Reason for the PC's answer. A value this build does not know is `general`, which leads to
    /// scanning a new code. With a new value, `highestFailure` has to grow too.
    /// - Parameter failure: `PairingResult.failure`.
    public init(_ failure: Fenpo_V1_PairingFailure) {
        switch failure {
        case .tokenExpired, .tokenInvalid:
            self = .codeExpired
        case .rejectedByUser:
            self = .refused
        case .protocolMismatch:
            self = .versionMismatch
        case .noAnswer:
            self = .noAnswer
        case .otherKey:
            self = .otherKey
        case .unspecified, .UNRECOGNIZED:
            self = .general
        }
    }

    /// Reason for a code the scanner cannot use.
    /// - Parameter error: What `PairingQRCode` found.
    public init(_ error: PairingQRCode.ParseError) {
        switch error {
        case .unsupportedVersion:
            self = .newerCode
        case .notPairingLink, .missingField, .invalidAddress, .invalidFingerprint, .invalidToken:
            self = .notFenpoCode
        }
    }

    /// Reason when none of the PC's addresses led to a connection.
    /// - Parameters:
    ///   - addresses: What went wrong at each address.
    ///   - hasWiFi: The iPhone has a Wi-Fi network.
    public init(addresses: [AddressFailure], hasWiFi: Bool) {
        if addresses.contains(.wrongCertificate) {
            self = .wrongCertificate
        } else if addresses.contains(.localNetworkDenied) {
            self = .localNetworkDenied
        } else {
            self = hasWiFi ? .pcUnreachable : .noWiFi
        }
    }

    /// Reason for any error a pairing step throws.
    /// - Parameter error: The error.
    public init(error: any Error) {
        if let reason = error as? PairingFailureReason {
            self = reason
        } else if let code = error as? PairingQRCode.ParseError {
            self.init(code)
        } else {
            self = .general
        }
    }

    /// Whether the scanned code can be used once more. The PC uses a code up with the first request it
    /// gets, whatever the answer, so only failures before the request leave it usable.
    public var keepsCode: Bool {
        switch self {
        case .noWiFi, .localNetworkDenied, .pcUnreachable:
            true
        default:
            false
        }
    }

    /// The fix is a switch in Fenpo's page of the iPhone's Settings.
    public var needsSettings: Bool {
        self == .localNetworkDenied || self == .bluetoothDenied
    }
}

/// Why one address of the PC did not work.
public enum AddressFailure: Error, Equatable, Sendable {
    /// Nothing answered in time.
    case unreachable

    /// iOS held the connection back for the local network permission.
    case localNetworkDenied

    /// The device there has another certificate than the paired PC.
    case wrongCertificate
}
