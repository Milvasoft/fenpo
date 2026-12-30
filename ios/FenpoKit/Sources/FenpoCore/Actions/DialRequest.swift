import FenpoProtocol
import Foundation

/// A number the PC asks to call. Nothing is dialed until the user taps the notification that asks.
public struct DialRequest: Equatable, Sendable {
    /// Identifier of the notification that asks; the app delegate opens the dialer when it is tapped.
    public static let notificationID = "com.fenpo.dial"

    /// Key in the notification's user info that holds the number.
    public static let userInfoKey = "number"

    /// Digits with `+`, `*` and `#`.
    public let number: String

    /// The name the PC knows, or empty.
    public let name: String

    /// `nil` when the message holds anything but a number.
    public init?(_ message: Fenpo_V1_DialNumber) {
        self.init(number: message.number, name: message.name)
    }

    /// `nil` when `number` is anything but a number.
    public init?(number text: String, name: String = "") {
        var number = ""
        for character in text {
            switch character {
            case _ where character.isASCII && (character.isNumber || character == "*" || character == "#"):
                number.append(character)
            case "+" where number.isEmpty:
                number.append(character)
            case " ", "-", "(", ")", ".", "/", "\u{A0}":
                continue
            default:
                return nil
            }
        }
        guard number.count <= 32, number.contains(where: \.isNumber) else {
            return nil
        }
        self.number = number
        self.name = String(name.prefix(100))
    }

    /// What the dialer opens; `nil` for a service code, because iOS does not dial `*` and `#` for an app.
    public var url: URL? {
        number.contains(where: { $0 == "*" || $0 == "#" }) ? nil : URL(string: "tel:\(number)")
    }
}
