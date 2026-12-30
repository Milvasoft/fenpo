import FenpoProtocol
import Foundation

/// The page the PC's user has open, to go on with it on the iPhone. Lives only as long as it is on
/// screen: the address is never kept or written to the log.
public struct OpenPage: Equatable, Sendable {
    /// Its address, http or https. For a video it already starts where the PC is, when the site can do that.
    public let url: URL

    /// What the user sees.
    public let title: String

    /// The browser it is open in; may be empty.
    public let app: String

    /// How far a video is, in whole seconds; `nil` for anything else.
    public let position: Int?

    /// Creates a page.
    /// - Parameters:
    ///   - url: Its address.
    ///   - title: Its title; without one the site's name stands in.
    ///   - app: The browser.
    ///   - position: How far a video is, in seconds.
    public init(url: URL, title: String, app: String = "", position: Int? = nil) {
        self.url = url
        let title = title.trimmingCharacters(in: .whitespacesAndNewlines)
        self.title = title.isEmpty ? url.host() ?? "" : title
        self.app = app
        self.position = position
    }

    /// `position` as a player shows it, e.g. "3:05" or "1:02:03".
    public var positionText: String? {
        guard let position else {
            return nil
        }
        let minutes = (position / 60) % 60
        let seconds = String(format: "%02d", position % 60)
        guard position >= 3600 else {
            return "\(minutes):\(seconds)"
        }
        return "\(position / 3600):\(String(format: "%02d", minutes)):\(seconds)"
    }
}

/// What the PC says when it is asked for the page its user has open.
public enum OpenPageAnswer: Equatable, Sendable {
    /// There is one.
    case found(OpenPage)

    /// Nothing is open that could go on here.
    case nothing

    /// The PC's user turned it off.
    case notAllowed

    /// A private window is in front.
    case isPrivate

    /// Reads the PC's answer.
    /// - Parameter reply: The Envelope that answers the request.
    /// - Throws: `FenpoActionError.unsupportedByPC` when it is something else.
    public init(_ reply: Fenpo_V1_Envelope) throws(FenpoActionError) {
        guard case .openItem(let item) = reply.body else {
            throw .unsupportedByPC
        }
        switch item.state {
        case .found:
            // Anything but a web page would open whatever app takes the address.
            guard let url = URL(string: item.url), let scheme = url.scheme?.lowercased(), ["http", "https"].contains(scheme), url.host()?.isEmpty == false else {
                self = .nothing
                return
            }
            let seconds = item.hasPositionMs ? Int(exactly: item.positionMs / 1000) : nil
            self = .found(OpenPage(url: url, title: item.title, app: item.app, position: seconds.flatMap { $0 > 0 ? $0 : nil }))
        case .notAllowed:
            self = .notAllowed
        case .private:
            self = .isPrivate
        case .nothing, .unspecified, .UNRECOGNIZED:
            self = .nothing
        }
    }
}

/// Keeps the PC from being asked for its page too often while the user goes back and forth.
public struct OpenPageAsking: Sendable {
    /// Shortest time between two questions.
    public static let pause: Duration = .seconds(5)

    private var last: ContinuousClock.Instant?

    /// Creates one that may ask at once.
    public init() {
    }

    /// Whether to ask now; if so, this counts as asked.
    /// - Parameter now: Current time.
    public mutating func mayAsk(at now: ContinuousClock.Instant) -> Bool {
        if let last, last.duration(to: now) < Self.pause {
            return false
        }
        last = now
        return true
    }

    /// Another PC, or a new connection: what was asked before says nothing.
    public mutating func startOver() {
        last = nil
    }
}
