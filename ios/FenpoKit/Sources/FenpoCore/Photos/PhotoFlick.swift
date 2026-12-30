import FenpoProtocol
import Foundation

/// A photo's way off the screen: how the finger let go of it, where it leaves and what the PC needs to let
/// it fly in from there (protocol/README.md, "A thrown photo").
public struct PhotoFlick: Equatable, Sendable {
    /// Slower than this, in screen heights per second, the photo was only moved and goes back to its place.
    private static let slowest = 0.7
    /// What the protocol allows.
    private static let speeds = 0.5...8.0
    private static let widestAngle = 80.0
    /// Times for the way out that the eye can follow and nobody waits for.
    private static let durations = 0.14...0.6

    /// Where it crosses the top edge, 0...1 from the left.
    public let x: Double

    /// Direction in degrees from straight up, to the right positive.
    public let angle: Double

    /// Screen heights per second.
    public let speed: Double

    /// How far it goes until nothing of it is on the screen, in points; `up` is negative as on the screen.
    public let way: (right: Double, up: Double)

    /// How long that takes, in seconds.
    public let duration: Double

    /// Looks at how the finger let go.
    /// - Parameters:
    ///   - center: The photo's middle at that moment, in points from the screen's top left corner.
    ///   - velocity: The finger's speed in points per second, down positive.
    ///   - screen: The screen's size in points.
    ///   - photo: The photo's size on the screen in points.
    /// - Returns: `nil` when it was not thrown: too slow, sideways or down.
    public init?(center: (x: Double, y: Double), velocity: (x: Double, y: Double), screen: (width: Double, height: Double), photo: (width: Double, height: Double)) {
        guard screen.width > 0, screen.height > 0, velocity.y < 0 else {
            return nil
        }
        let points = (velocity.x * velocity.x + velocity.y * velocity.y).squareRoot()
        let direction = atan2(velocity.x, -velocity.y) * 180 / .pi
        guard points.isFinite, points / screen.height >= Self.slowest, abs(direction) <= Self.widestAngle else {
            return nil
        }
        angle = direction
        speed = min(max(points / screen.height, Self.speeds.lowerBound), Self.speeds.upperBound)

        let height = max(center.y, 0)
        x = min(max((center.x + height * velocity.x / -velocity.y) / screen.width, 0), 1)

        // Turned a little on its way, a photo needs as much room as its diagonal.
        let half = (photo.width * photo.width + photo.height * photo.height).squareRoot() / 2
        let untilTop = (height + half) / -velocity.y
        let sideways = velocity.x > 0 ? screen.width - center.x + half : center.x + half
        let untilSide = velocity.x == 0 ? .infinity : sideways / abs(velocity.x)
        let time = min(untilTop, untilSide)
        way = (velocity.x * time, velocity.y * time)
        duration = min(max(time, Self.durations.lowerBound), Self.durations.upperBound)
    }

    /// The way of a photo that was sent with the button: straight up, at an easy pace.
    /// - Parameters:
    ///   - center: The photo's middle.
    ///   - screen: The screen's size.
    ///   - photo: The photo's size.
    public static func straightUp(from center: (x: Double, y: Double), screen: (width: Double, height: Double), photo: (width: Double, height: Double)) -> PhotoFlick? {
        PhotoFlick(center: center, velocity: (0, -2 * screen.height), screen: screen, photo: photo)
    }

    /// The most bytes the PC takes for the small picture that flies in.
    public static let previewLimit = 60_000

    /// Longest sides to try for that picture, until one fits.
    public static let previewSides = [640, 480, 320, 200]

    /// What goes to the PC with the offer.
    /// - Parameter preview: The small picture as JPEG; one that is too large is left out.
    public func message(preview: Data) -> Fenpo_V1_PhotoThrow {
        var message = Fenpo_V1_PhotoThrow()
        message.x = Float(x)
        message.angle = Float(angle)
        message.speed = Float(speed)
        if preview.count <= Self.previewLimit {
            message.previewJpeg = preview
        }
        return message
    }

    public static func == (one: PhotoFlick, other: PhotoFlick) -> Bool {
        one.x == other.x && one.angle == other.angle && one.speed == other.speed && one.way == other.way && one.duration == other.duration
    }
}

/// The photos on the table: which one is in front, and which have left.
public struct PhotoDeck: Equatable, Sendable {
    /// Ids of all photos, newest first.
    public private(set) var all: [String] = []

    /// Which of `shown` is in front.
    public private(set) var index = 0

    private var left: Set<String> = []

    /// Creates an empty deck.
    public init() {
    }

    /// Those still there, in order.
    public var shown: [String] {
        all.filter { !left.contains($0) }
    }

    /// The one in front; `nil` when none is left.
    public var current: String? {
        let shown = shown
        return shown.indices.contains(index) ? shown[index] : nil
    }

    /// The library was read again. The photo in front stays there, and one that was sent does not come back.
    /// - Parameter ids: Newest first.
    public mutating func update(_ ids: [String]) {
        let front = index == 0 ? nil : current
        all = ids
        left.formIntersection(ids)
        index = front.flatMap { shown.firstIndex(of: $0) } ?? 0
    }

    /// Goes to the next or the previous photo, as far as there is one.
    /// - Parameter step: 1 or -1.
    public mutating func move(by step: Int) {
        index = min(max(index + step, 0), max(shown.count - 1, 0))
    }

    /// A photo was sent; the next one takes its place.
    /// - Parameter id: The photo.
    public mutating func leave(_ id: String) {
        let front = current
        left.insert(id)
        if let front, front != id, let place = shown.firstIndex(of: front) {
            index = place
        } else {
            move(by: 0)
        }
    }

    /// It did not arrive: it is back, in front.
    /// - Parameter id: The photo.
    public mutating func comeBack(_ id: String) {
        guard left.remove(id) != nil, let place = shown.firstIndex(of: id) else {
            return
        }
        index = place
    }
}
