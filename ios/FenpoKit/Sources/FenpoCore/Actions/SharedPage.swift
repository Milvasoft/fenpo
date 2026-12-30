import Foundation

/// What the share extension's script (`PageInfo.js`) found on the page in Safari.
public struct SharedPage: Equatable, Sendable {
    /// The page's address.
    public let url: URL?

    /// How far its video is, in whole seconds; `nil` when there is none worth going on with.
    public let position: Int?

    /// Reads what the script handed over.
    /// - Parameter results: Its dictionary. It ran inside a web page, so nothing in it is taken for granted.
    public init(results: [String: Any]) {
        url = (results["url"] as? String).flatMap(URL.init(string:)).flatMap { url in
            ["http", "https"].contains(url.scheme?.lowercased() ?? "") ? url : nil
        }
        let time = results["position"] as? Double ?? 0
        let duration = results["duration"] as? Double ?? 0
        position = VideoAddress.isWorthGoingOn(at: time, of: duration) ? Int(time) : nil
    }
}

/// Puts the place in a video into its address, on the sites that have a way to say it.
public enum VideoAddress {
    /// Closer to the start or the end than this, the video is better seen from the start.
    private static let margin = 5.0
    /// Longer than any video; a broken number must not end up in an address.
    private static let longest = 360_000.0

    /// Whether a video is somewhere in the middle.
    /// - Parameters:
    ///   - time: How far it is, in seconds.
    ///   - duration: How long it is; 0 when unknown, as in a live stream.
    static func isWorthGoingOn(at time: Double, of duration: Double) -> Bool {
        time.isFinite && duration.isFinite && time >= margin && time < longest && duration - time >= margin
    }

    /// The address that starts the video at a time.
    /// - Parameters:
    ///   - url: The video's page.
    ///   - seconds: Where to start; `nil` changes nothing.
    /// - Returns: The same address for every other site or page.
    public static func starting(_ url: URL, at seconds: Int?) -> URL {
        guard let seconds, seconds > 0, var parts = URLComponents(url: url, resolvingAgainstBaseURL: false), let host = parts.host?.lowercased() else {
            return url
        }
        let path = parts.path.split(separator: "/")
        switch host {
        case "youtube.com", "www.youtube.com", "m.youtube.com":
            guard path == ["watch"], parts.queryItems?.contains(where: { $0.name == "v" }) == true else {
                return url
            }
        case "youtu.be":
            guard path.count == 1 else {
                return url
            }
        case "vimeo.com", "www.vimeo.com":
            // Vimeo reads the time after the #.
            guard let first = path.first, first.allSatisfy(\.isNumber) else {
                return url
            }
            parts.fragment = "t=\(seconds)s"
            return parts.url ?? url
        default:
            return url
        }
        // The other parameters stay as they are written; one that says another time goes.
        let others = (parts.percentEncodedQueryItems ?? []).filter { !["t", "start", "time_continue"].contains($0.name) }
        parts.percentEncodedQueryItems = others + [URLQueryItem(name: "t", value: "\(seconds)s")]
        return parts.url ?? url
    }
}
