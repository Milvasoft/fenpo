import FenpoCore
import SwiftUI

/// The animated logo as a progress indicator for full-screen waits. With Reduce Motion on it is the
/// still logo. VoiceOver hears a progress view.
struct LogoWaitingView: View {
    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    @State private var start = Date.now

    private static let animation: ShapeAnimation? = {
        guard let url = Bundle.main.url(forResource: "logo-animation", withExtension: "json"), let data = try? Data(contentsOf: url) else {
            return nil
        }
        return try? ShapeAnimation(lottie: data)
    }()

    var body: some View {
        if let animation = Self.animation {
            // SwiftUI stops the timeline while the view is off screen or the app is in the background.
            TimelineView(.animation(minimumInterval: 1 / animation.frameRate, paused: reduceMotion)) { timeline in
                let playback = reduceMotion
                    ? LogoPlayback(frame: animation.lastFrame, opacity: 1)
                    : LogoPlayback.waiting(animation, elapsed: timeline.date.timeIntervalSince(start))
                Canvas { context, size in
                    context.scaleBy(x: size.width / animation.size, y: size.height / animation.size)
                    for layer in animation.layers where playback.frame >= layer.firstFrame {
                        draw(layer, at: playback.frame, in: context)
                    }
                }
                .opacity(playback.opacity)
            }
            .aspectRatio(1, contentMode: .fit)
            .accessibilityRepresentation {
                ProgressView()
            }
        } else {
            ProgressView()
        }
    }

    private func draw(_ layer: ShapeAnimation.Layer, at frame: Double, in context: GraphicsContext) {
        let outline = layer.outline(at: frame)
        var path = Path()
        path.move(to: CGPoint(outline.start))
        for curve in outline.curves {
            path.addCurve(to: CGPoint(curve.end), control1: CGPoint(curve.control1), control2: CGPoint(curve.control2))
        }
        path.closeSubpath()

        var turned = context
        turned.translateBy(x: layer.center.x, y: layer.center.y)
        turned.rotate(by: .degrees(layer.rotation(at: frame)))
        turned.translateBy(x: -layer.center.x, y: -layer.center.y)
        turned.fill(path, with: .color(Color(red: layer.color[0], green: layer.color[1], blue: layer.color[2])))
    }
}

private extension CGPoint {
    init(_ point: ShapeAnimation.Point) {
        self.init(x: point.x, y: point.y)
    }
}

#Preview("Light") {
    LogoWaitingView().frame(width: 72).preview(.light, "en")
}

#Preview("Dark") {
    LogoWaitingView().frame(width: 72).preview(.dark, "tr")
}
