import Foundation

/// How a button of the quick actions widget ended. A widget has no dialogs, so it shows this for a
/// short time instead of the connection state.
public struct QuickActionNote: Codable, Equatable, Sendable {
    /// What happened.
    public enum Outcome: String, Codable, Sendable {
        /// The PC's clipboard is on the iPhone.
        case pasted

        /// The PC's clipboard holds no text.
        case nothingFromPC

        /// The PC did not answer.
        case notConnected

        /// Nothing is paired.
        case notPaired

        /// Something else went wrong.
        case failed
    }

    /// How long the widget shows it.
    static let lifetime: TimeInterval = 20

    private static let key = "status.quickAction"

    /// What happened.
    public let outcome: Outcome

    /// When.
    public let date: Date

    /// Creates a note.
    public init(_ outcome: Outcome, date: Date = Date()) {
        self.outcome = outcome
        self.date = date
    }

    /// The note for an error.
    /// - Parameter error: What the action threw.
    public init(_ error: any Error, date: Date = Date()) {
        let outcome: Outcome = switch error as? FenpoActionError {
        case .notConnected, .paused:
            .notConnected
        case .notPaired:
            .notPaired
        case .nothingFromPC:
            .nothingFromPC
        default:
            .failed
        }
        self.init(outcome, date: date)
    }

    /// When the widget goes back to the connection state.
    public var end: Date {
        date.addingTimeInterval(Self.lifetime)
    }

    /// Whether the widget still shows it.
    /// - Parameter now: The time; one before the note, after the clock was set back, ends it too.
    public func isCurrent(at now: Date) -> Bool {
        now >= date && now < end
    }

    /// Keeps the note for the widget.
    /// - Parameter defaults: The App Group's defaults.
    public func save(in defaults: UserDefaults? = UserDefaults(suiteName: FenpoIdentifiers.appGroup)) {
        defaults?.set(try? JSONEncoder().encode(self), forKey: Self.key)
    }

    /// The last note, current or not.
    /// - Parameter defaults: The App Group's defaults.
    public static func load(from defaults: UserDefaults? = UserDefaults(suiteName: FenpoIdentifiers.appGroup)) -> QuickActionNote? {
        defaults?.data(forKey: key).flatMap { try? JSONDecoder().decode(QuickActionNote.self, from: $0) }
    }
}
