import FenpoProtocol
import Foundation

/// Something the PC's user wants the iPhone to take (protocol/README.md, "A photo or a document for the PC").
public struct PendingCapture: Equatable, Identifiable, Sendable {
    /// What to take.
    public enum Kind: Equatable, Sendable {
        case photo
        case document
    }

    /// The PC's transfer id; the file goes under it.
    public let id: String
    public let kind: Kind
    /// The camera was opened for it.
    public internal(set) var isOpen = false

    /// What the PC is told about it.
    var state: Fenpo_V1_CaptureState {
        isOpen ? .open : .waitingForTap
    }
}

/// The request that waits, and how earlier ones ended.
///
/// The PC repeats a request after each `Hello`, so a request is known by its id: one that waits gets
/// its state again, one that ended its end, and neither asks the user a second time. Every method
/// that changes something returns what the PC has to be told.
public struct CaptureRequests: Sendable {
    /// Identifier of the notification that asks.
    public static let notificationID = "com.fenpo.capture"

    /// How long a request waits for the user.
    public static let openWithin: Duration = .seconds(600)

    /// How long a file waits for Wi-Fi.
    public static let wifiWithin: Duration = .seconds(60)

    /// The request that waits for the user or whose camera is open.
    public private(set) var pending: PendingCapture?

    /// Newest last; no state for a file that is on its way or was sent, and for what the PC gave up.
    private var ended: [(id: String, state: Fenpo_V1_CaptureState?)] = []
    private static let remembered = 20

    public init() {}

    /// The PC asks, for the first time or again.
    public mutating func received(_ request: Fenpo_V1_CaptureRequest) -> [Fenpo_V1_CaptureStatus] {
        let id = request.transferID
        guard !id.isEmpty else {
            return []
        }
        if let pending, pending.id == id {
            return [status(id, pending.state)]
        }
        if let earlier = ended.first(where: { $0.id == id }) {
            return earlier.state.map { [status(id, $0)] } ?? []
        }
        let kind: PendingCapture.Kind
        switch request.kind {
        case .photo:
            kind = .photo
        case .document:
            kind = .document
        default:
            return finish(id, .failed)
        }
        let replaced = pending.map { finish($0.id, .cancelled) } ?? []
        let new = PendingCapture(id: id, kind: kind)
        pending = new
        return replaced + [status(id, new.state)]
    }

    /// The camera opens for the request that waits.
    public mutating func open() -> [Fenpo_V1_CaptureStatus] {
        guard let id = pending?.id, pending?.isOpen == false else {
            return []
        }
        pending?.isOpen = true
        return [status(id, .open)]
    }

    /// The PC came back: it may have given up meanwhile, and says so when it hears of the request.
    public func repeated() -> [Fenpo_V1_CaptureStatus] {
        pending.map { [status($0.id, $0.state)] } ?? []
    }

    /// The user does not want to take it.
    public mutating func refuse(_ id: String) -> [Fenpo_V1_CaptureStatus] {
        pending?.id == id ? finish(id, .cancelled) : []
    }

    /// There is no camera, a permission is missing, or the file could not go.
    public mutating func fail(_ id: String) -> [Fenpo_V1_CaptureStatus] {
        pending?.id == id || isSending(id) ? finish(id, .failed) : []
    }

    /// It was taken, and its file goes now.
    /// - Returns: `false` when it is not wanted any more.
    public mutating func taken(_ id: String) -> Bool {
        guard pending?.id == id else {
            return false
        }
        _ = finish(id, nil)
        sending.insert(id)
        return true
    }

    /// Whether the file of `id` is still wanted and on its way.
    public func isSending(_ id: String) -> Bool {
        sending.contains(id)
    }

    /// The file of `id` arrived, or its transfer ended in another way the PC knows.
    public mutating func sent(_ id: String) {
        sending.remove(id)
    }

    /// Fenpo uses another PC now: nothing the last one asked for is told or sent to it.
    /// - Returns: The files that were on their way.
    public mutating func forgetPC() -> [String] {
        let stopped = sending.sorted()
        sending = []
        pending = nil
        ended = []
        return stopped
    }

    /// The PC does not want it any more, or nobody opened the camera in time.
    public mutating func dropped(_ id: String) {
        _ = finish(id, nil)
    }

    private var sending: Set<String> = []

    private mutating func finish(_ id: String, _ state: Fenpo_V1_CaptureState?) -> [Fenpo_V1_CaptureStatus] {
        ended.removeAll { $0.id == id }
        ended.append((id, state))
        if ended.count > Self.remembered {
            ended.removeFirst()
        }
        sending.remove(id)
        if pending?.id == id {
            pending = nil
        }
        return state.map { [status(id, $0)] } ?? []
    }

    private func status(_ id: String, _ state: Fenpo_V1_CaptureState) -> Fenpo_V1_CaptureStatus {
        var status = Fenpo_V1_CaptureStatus()
        status.transferID = id
        status.state = state
        return status
    }
}

/// Name and page size of what goes to the PC.
public enum CaptureFile {
    /// The time in a name the PC can save, whatever calendar and digits the iPhone uses.
    public static func time(_ date: Date = .now, timeZone: TimeZone = .current) -> String {
        var calendar = Calendar(identifier: .gregorian)
        calendar.timeZone = timeZone
        let parts = calendar.dateComponents([.year, .month, .day, .hour, .minute, .second], from: date)
        func two(_ number: Int?) -> String {
            let text = "\(number ?? 0)"
            return text.count < 2 ? "0" + text : text
        }
        return "\(parts.year ?? 0)-\(two(parts.month))-\(two(parts.day)) \(two(parts.hour)).\(two(parts.minute)).\(two(parts.second))"
    }

    /// Size in points of the page for a scan of `width` × `height`: A4 for a sheet of about that
    /// shape, else as long as A4.
    public static func pageSize(width: Double, height: Double) -> (width: Double, height: Double) {
        let a4 = (short: 595.28, long: 841.89)
        let long = max(width, height)
        let short = min(width, height)
        guard short > 0 else {
            return (a4.short, a4.long)
        }
        let isA4 = abs(long / short / (a4.long / a4.short) - 1) < 0.08
        let shortSide = isA4 ? a4.short : a4.long * short / long
        return height >= width ? (shortSide, a4.long) : (a4.long, shortSide)
    }
}
