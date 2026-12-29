import FenpoCore
import Foundation

extension PairingFailureReason {
    /// What happened, in a few words.
    var title: LocalizedStringResource {
        switch self {
        case .notFenpoCode:
            "pairing.failure.notFenpoCode.title"
        case .newerCode:
            "pairing.failure.newerCode.title"
        case .noWiFi:
            "pairing.failure.noWiFi.title"
        case .localNetworkDenied:
            "pairing.failure.localNetwork.title"
        case .pcUnreachable:
            "pairing.failure.unreachable.title"
        case .wrongCertificate:
            "pairing.failure.certificate.title"
        case .codeExpired:
            "pairing.failure.codeExpired.title"
        case .refused:
            "pairing.failure.refused.title"
        case .noAnswer:
            "pairing.failure.noAnswer.title"
        case .otherKey:
            "pairing.failure.otherKey.title"
        case .versionMismatch:
            "pairing.failure.version.title"
        case .connectionLost:
            "pairing.failure.connectionLost.title"
        case .bluetoothOff:
            "pairing.failure.bluetoothOff.title"
        case .bluetoothDenied:
            "pairing.failure.bluetoothDenied.title"
        case .pcNotOnBluetooth:
            "pairing.failure.bluetoothNotFound.title"
        case .otherPC:
            "pairing.failure.otherPC.title"
        case .bluetoothPairingLost:
            "pairing.failure.bluetoothLost.title"
        case .notificationsOff:
            "pairing.failure.notifications.title"
        case .general:
            "pairing.failure.general.title"
        }
    }

    /// What the user can do about it.
    var message: LocalizedStringResource {
        switch self {
        case .notFenpoCode:
            "pairing.failure.notFenpoCode.message"
        case .newerCode:
            "pairing.failure.newerCode.message"
        case .noWiFi:
            "pairing.failure.noWiFi.message"
        case .localNetworkDenied:
            "pairing.failure.localNetwork.message"
        case .pcUnreachable:
            "pairing.failure.unreachable.message"
        case .wrongCertificate:
            "pairing.failure.certificate.message"
        case .codeExpired:
            "pairing.failure.codeExpired.message"
        case .refused:
            "pairing.failure.refused.message"
        case .noAnswer:
            "pairing.failure.noAnswer.message"
        case .otherKey:
            "pairing.failure.otherKey.message"
        case .versionMismatch:
            "pairing.failure.version.message"
        case .connectionLost:
            "pairing.failure.connectionLost.message"
        case .bluetoothOff:
            "pairing.failure.bluetoothOff.message"
        case .bluetoothDenied:
            "pairing.failure.bluetoothDenied.message"
        case .pcNotOnBluetooth:
            "pairing.failure.bluetoothNotFound.message"
        case .otherPC:
            "pairing.failure.otherPC.message"
        case .bluetoothPairingLost:
            "pairing.failure.bluetoothLost.message"
        case .notificationsOff:
            "pairing.failure.notifications.message"
        case .general:
            "pairing.failure.general.message"
        }
    }

    /// Title and message together, for VoiceOver.
    var announcement: String {
        String(localized: title) + ". " + String(localized: message)
    }
}
