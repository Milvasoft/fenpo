import Foundation

/// The logo animation: a Lottie file made only of filled shape layers whose outline and rotation move.
/// It reads exactly what that file uses, so Fenpo needs no Lottie package; anything else in a file is
/// refused instead of drawn wrong.
public struct ShapeAnimation: Sendable {
    /// Size of the square drawing area.
    public let size: Double
    public let frameRate: Double
    public let frameCount: Double
    /// Layers from back to front.
    public let layers: [Layer]

    /// The finished logo.
    public var lastFrame: Double { frameCount - 1 }

    public init(lottie data: Data) throws {
        let file = try JSONDecoder().decode(LottieFile.self, from: data)
        size = file.w
        frameRate = file.fr
        frameCount = file.op - file.ip
        // Lottie lists the front layer first.
        layers = try file.layers.reversed().map(Layer.init)
    }

    public struct Point: Equatable, Sendable {
        public var x: Double
        public var y: Double
    }

    /// One cubic curve of an outline.
    public struct Curve: Equatable, Sendable {
        public let control1: Point
        public let control2: Point
        public let end: Point
    }

    /// One closed, filled outline.
    public struct Layer: Sendable {
        /// The frame the layer appears in.
        public let firstFrame: Double
        /// Red, green and blue from 0 to 1. Brand colours, the same in both themes.
        public let color: [Double]
        /// The point the layer turns around.
        public let center: Point

        private let outline: KeyframeTrack
        private let rotation: KeyframeTrack

        init(_ layer: LottieFile.Layer) throws {
            guard layer.ty == 4, layer.parent == nil, layer.shapes.count == 1 else {
                throw ShapeAnimationError.unsupported
            }
            var shape: LottieFile.Property<LottieFile.Outline>?
            var fill: [Double]?
            for item in layer.shapes[0].it {
                switch item {
                case .outline(let value) where shape == nil: shape = value
                case .fill(let value) where fill == nil: fill = value
                case .transform: break
                default: throw ShapeAnimationError.unsupported
                }
            }
            guard let shape, let fill else {
                throw ShapeAnimationError.unsupported
            }
            firstFrame = layer.ip
            color = Array(fill.prefix(3))
            center = Point(x: layer.ks.p.k[0], y: layer.ks.p.k[1])
            outline = KeyframeTrack(shape) { $0.numbers }
            rotation = KeyframeTrack(layer.ks.r) { [$0.value] }
        }

        /// Rotation in degrees, clockwise.
        public func rotation(at frame: Double) -> Double {
            rotation.values(at: frame)[0]
        }

        /// The outline as a start point and one cubic curve per corner.
        public func outline(at frame: Double) -> (start: Point, curves: [Curve]) {
            let values = outline.values(at: frame)
            let corners = values.count / 6
            // Per corner: vertex, incoming tangent, outgoing tangent (both relative to the vertex).
            func point(_ corner: Int, plus offset: Int? = nil) -> Point {
                let base = corner * 6
                guard let offset else {
                    return Point(x: values[base], y: values[base + 1])
                }
                return Point(x: values[base] + values[base + offset], y: values[base + 1] + values[base + offset + 1])
            }
            let curves = (0 ..< corners).map { corner in
                let next = (corner + 1) % corners
                return Curve(control1: point(corner, plus: 4), control2: point(next, plus: 2), end: point(next))
            }
            return (point(0), curves)
        }
    }
}

public enum ShapeAnimationError: Error {
    /// The file uses something this reader does not draw.
    case unsupported
}

/// Which frame of the logo to show while something is awaited: it plays, rests on the logo for a
/// moment, fades out and starts again, because the file begins empty and a plain loop would cut from
/// the logo to nothing.
public struct LogoPlayback: Equatable, Sendable {
    public let frame: Double
    public let opacity: Double

    public init(frame: Double, opacity: Double) {
        self.frame = frame
        self.opacity = opacity
    }

    /// A wait shorter than this shows no logo, so it does not flash.
    public static let waitDelay = 0.25
    /// How long the finished logo rests between two rounds.
    public static let rest = 0.7
    /// How long the logo takes to fade before the next round.
    public static let fade = 0.3

    /// What to show `elapsed` seconds after the wait began.
    public static func waiting(_ animation: ShapeAnimation, elapsed: Double) -> LogoPlayback {
        guard elapsed >= waitDelay else {
            return LogoPlayback(frame: 0, opacity: 0)
        }
        let play = animation.lastFrame / animation.frameRate
        let time = (elapsed - waitDelay).truncatingRemainder(dividingBy: play + rest + fade)
        if time < play {
            return LogoPlayback(frame: time * animation.frameRate, opacity: 1)
        }
        return LogoPlayback(frame: animation.lastFrame, opacity: min(1, 1 - (time - play - rest) / fade))
    }
}
