#if canImport(CoreGraphics)
import CoreGraphics
#endif
import Foundation

/// How the PC's screen lies on the iPhone's: fitted, enlarged with two fingers and moved. Turns a
/// place under a finger into a place on the PC's monitor.
public struct ScreenViewport: Equatable, Sendable {
    /// Largest enlargement.
    public static let maxZoom: CGFloat = 8

    /// How far the shape of a picture made for the area may be from it: up to here it is drawn out to
    /// fill it, which nobody sees. The PC only has some sizes for the screen it adds.
    public static let fillTolerance: CGFloat = 0.08

    /// The pointer's way for a finger's.
    private static let pointerSpeed: CGFloat = 1.4

    /// Part of the area kept between the pointer and its edge.
    private static let pointerRoom: CGFloat = 0.15

    /// Size of the picture in its own pixels.
    public private(set) var picture: CGSize = .zero

    /// Size of the area it is shown in.
    public private(set) var area: CGSize = .zero

    /// Enlargement; 1 shows the whole screen.
    public private(set) var zoom: CGFloat = 1

    /// Middle of the picture, from the middle of the area.
    public private(set) var offset: CGPoint = .zero

    /// The picture was made for this area and leaves no bars.
    public private(set) var fills = false

    /// Creates an empty viewport.
    public init() {
    }

    /// The picture's size as the PC said, or the area's, changed.
    /// - Parameters:
    ///   - picture: Size of the picture; another shape starts at the whole screen again.
    ///   - area: Size of the area.
    ///   - fills: The picture was made for this area.
    public mutating func resize(picture: CGSize, area: CGSize, fills: Bool = false) {
        self.fills = fills
        if picture != self.picture {
            zoom = 1
            offset = .zero
        } else if area != self.area, self.area.width > 0, self.area.height > 0 {
            // Turned to landscape: the same place stays in the middle.
            let before = fittedSize
            self.area = area
            let after = fittedSize
            if before.width > 0, before.height > 0 {
                offset = CGPoint(x: offset.x * after.width / before.width, y: offset.y * after.height / before.height)
            }
        }
        self.picture = picture
        self.area = area
        keepInside()
    }

    /// Where the picture lies in the area.
    public var frame: CGRect {
        let size = shownSize
        return CGRect(x: (area.width - size.width) / 2 + offset.x, y: (area.height - size.height) / 2 + offset.y, width: size.width, height: size.height)
    }

    /// The place on the monitor under a finger, 0 to 1 from the top left; `nil` beside the picture.
    /// - Parameter point: Place in the area.
    public func place(at point: CGPoint) -> CGPoint? {
        let frame = frame
        guard frame.width > 0, frame.height > 0 else {
            return nil
        }
        let x = (point.x - frame.minX) / frame.width
        let y = (point.y - frame.minY) / frame.height
        // A finger next to the edge means the edge: the taskbar and the close button are there.
        let margin: CGFloat = 12
        guard point.x >= frame.minX - margin, point.x <= frame.maxX + margin, point.y >= frame.minY - margin, point.y <= frame.maxY + margin else {
            return nil
        }
        return CGPoint(x: min(max(x, 0), 1), y: min(max(y, 0), 1))
    }

    /// Enlarges or shrinks; what lies under the fingers stays there.
    /// - Parameters:
    ///   - factor: Change since the last call.
    ///   - point: Middle between the fingers, in the area.
    public mutating func pinch(by factor: CGFloat, around point: CGPoint) {
        guard factor.isFinite, factor > 0, picture.width > 0 else {
            return
        }
        let next = min(max(zoom * factor, 1), Self.maxZoom)
        let change = next / zoom
        let fromMiddle = CGPoint(x: point.x - area.width / 2, y: point.y - area.height / 2)
        offset = CGPoint(x: fromMiddle.x - (fromMiddle.x - offset.x) * change, y: fromMiddle.y - (fromMiddle.y - offset.y) * change)
        zoom = next
        keepInside()
    }

    /// Moves the enlarged picture.
    /// - Parameters:
    ///   - dx: To the right.
    ///   - dy: Down.
    public mutating func pan(dx: CGFloat, dy: CGFloat) {
        guard dx.isFinite, dy.isFinite else {
            return
        }
        offset.x += dx
        offset.y += dy
        keepInside()
    }

    /// Where the pointer goes when a finger pushes it: finer the larger the picture is.
    /// - Parameters:
    ///   - place: Where it is, 0 to 1 from the top left of the monitor.
    ///   - dx: The finger's way to the right, in points.
    ///   - dy: Down.
    public func pushed(_ place: CGPoint, dx: CGFloat, dy: CGFloat) -> CGPoint {
        let size = shownSize
        guard size.width > 0, size.height > 0, dx.isFinite, dy.isFinite else {
            return place
        }
        return CGPoint(
            x: min(max(place.x + dx * Self.pointerSpeed / size.width, 0), 1),
            y: min(max(place.y + dy * Self.pointerSpeed / size.height, 0), 1)
        )
    }

    /// Moves the enlarged picture just as far as needed for a place to be seen with some room around it.
    /// - Parameter place: 0 to 1 from the top left of the monitor.
    public mutating func show(_ place: CGPoint) {
        let frame = frame
        let x = frame.minX + place.x * frame.width
        let y = frame.minY + place.y * frame.height
        let roomX = area.width * Self.pointerRoom
        let roomY = area.height * Self.pointerRoom
        pan(dx: min(max(x, roomX), area.width - roomX) - x, dy: min(max(y, roomY), area.height - roomY) - y)
    }

    /// Shows the whole screen, or enlarges a place when it is shown already.
    /// - Parameter point: Place in the area.
    public mutating func toggleZoom(at point: CGPoint) {
        pinch(by: zoom > 1 ? 1 / zoom : 2.5, around: point)
    }

    private var fittedSize: CGSize {
        guard picture.width > 0, picture.height > 0, area.width > 0, area.height > 0 else {
            return .zero
        }
        if fills, abs(log((area.width / area.height) / (picture.width / picture.height))) <= Self.fillTolerance {
            return area
        }
        let scale = min(area.width / picture.width, area.height / picture.height)
        return CGSize(width: picture.width * scale, height: picture.height * scale)
    }

    private var shownSize: CGSize {
        let fitted = fittedSize
        return CGSize(width: fitted.width * zoom, height: fitted.height * zoom)
    }

    /// No edge of the picture comes further in than needed: a side that fits stays in the middle.
    private mutating func keepInside() {
        let size = shownSize
        let roomX = max(0, (size.width - area.width) / 2)
        let roomY = max(0, (size.height - area.height) / 2)
        offset = CGPoint(x: min(max(offset.x, -roomX), roomX), y: min(max(offset.y, -roomY), roomY))
    }
}

/// Tells two fingers that scroll the PC from two fingers that enlarge the picture. What they do first
/// counts until they are lifted.
public struct TwoFingerGesture: Equatable, Sendable {
    /// What the fingers do.
    public enum Kind: Equatable, Sendable {
        case undecided
        case scroll
        case zoom
    }

    /// Way after which fingers that keep their distance scroll, in points.
    public static let scrollStart: CGFloat = 14

    /// Change of the distance between the fingers after which they enlarge or shrink.
    public static let zoomStart: CGFloat = 0.06

    /// What the fingers do now.
    public private(set) var kind = Kind.undecided

    /// Creates it for fingers that just touched.
    public init() {
    }

    /// The fingers moved.
    /// - Parameters:
    ///   - scale: Their distance compared with the beginning, 1 for the same.
    ///   - way: How far their middle went, in points.
    public mutating func moved(scale: CGFloat, way: CGFloat) {
        guard kind == .undecided else {
            return
        }
        if abs(scale - 1) >= Self.zoomStart {
            kind = .zoom
        } else if way >= Self.scrollStart {
            kind = .scroll
        }
    }
}

/// Where taps land on the PC. Windows takes two clicks for a double click only at the same place, and
/// a finger never hits the same place twice.
public struct TapPlaces: Sendable {
    /// Longest pause between the two taps, in seconds.
    public static let pause: TimeInterval = 0.45

    /// Longest way between them, in points.
    public static let distance: CGFloat = 28

    private var last: (time: TimeInterval, point: CGPoint)?

    /// Creates it without a tap.
    public init() {
    }

    /// The place to click.
    /// - Parameters:
    ///   - point: Place of the tap.
    ///   - time: Its time, on any clock that only goes forward.
    /// - Returns: `point`, or the place of the tap before when both are one double tap.
    public mutating func place(for point: CGPoint, at time: TimeInterval) -> CGPoint {
        if let last, time - last.time <= Self.pause, abs(point.x - last.point.x) <= Self.distance, abs(point.y - last.point.y) <= Self.distance {
            self.last = nil
            return last.point
        }
        last = (time, point)
        return point
    }
}
