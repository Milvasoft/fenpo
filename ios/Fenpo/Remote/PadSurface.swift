import FenpoCore
import SwiftUI
import UIKit

/// Takes the fingers on the game controller. UIKit, since every finger counts for itself here and
/// SwiftUI gestures end one another.
struct PadSurface: UIViewRepresentable {
    /// Where everything lies.
    let layout: PadLayout

    /// Where the layout begins on this view, which also covers the edges.
    let origin: CGPoint

    /// A button that goes down is felt.
    let isFelt: Bool

    /// The fingers changed something.
    let onChange: (PadTouches) -> Void

    func makeUIView(context: Context) -> TouchView {
        TouchView(surface: self)
    }

    func updateUIView(_ view: TouchView, context: Context) {
        view.surface = self
    }

    final class TouchView: UIView {
        var surface: PadSurface {
            didSet {
                guard surface.layout != touches.layout else {
                    return
                }
                touches.change(to: surface.layout)
                // SwiftUI is in the middle of an update here.
                Task { @MainActor [weak self] in
                    guard let self else {
                        return
                    }
                    surface.onChange(touches)
                }
            }
        }

        private var touches: PadTouches
        private let feedback = UIImpactFeedbackGenerator(style: .light)

        init(surface: PadSurface) {
            self.surface = surface
            touches = PadTouches(layout: surface.layout)
            super.init(frame: .zero)
            backgroundColor = .clear
            isMultipleTouchEnabled = true
            isAccessibilityElement = true
            accessibilityTraits = .allowsDirectInteraction
            accessibilityLabel = String(localized: "pad.title")
        }

        @available(*, unavailable)
        required init?(coder: NSCoder) {
            fatalError("init(coder:) is not used")
        }

        override func touchesBegan(_ fingers: Set<UITouch>, with event: UIEvent?) {
            change { touches in
                for finger in fingers {
                    touches.began(id(of: finger), at: place(of: finger), time: finger.timestamp)
                }
            }
        }

        override func touchesMoved(_ fingers: Set<UITouch>, with event: UIEvent?) {
            change { touches in
                for finger in fingers {
                    touches.moved(id(of: finger), to: place(of: finger))
                }
            }
        }

        override func touchesEnded(_ fingers: Set<UITouch>, with event: UIEvent?) {
            lift(fingers)
        }

        override func touchesCancelled(_ fingers: Set<UITouch>, with event: UIEvent?) {
            lift(fingers)
        }

        private func lift(_ fingers: Set<UITouch>) {
            change { touches in
                for finger in fingers {
                    touches.ended(id(of: finger), time: finger.timestamp)
                }
            }
        }

        private func change(_ edit: (inout PadTouches) -> Void) {
            var next = touches
            edit(&next)
            let isPress = next.state.pressesMore(than: touches.state)
            touches = next
            if isPress, surface.isFelt {
                feedback.impactOccurred()
                feedback.prepare()
            }
            surface.onChange(next)
        }

        /// A touch is the same object until its finger is lifted.
        private func id(of finger: UITouch) -> Int {
            Int(bitPattern: ObjectIdentifier(finger))
        }

        private func place(of finger: UITouch) -> CGPoint {
            let point = finger.location(in: self)
            return CGPoint(x: point.x - surface.origin.x, y: point.y - surface.origin.y)
        }
    }
}
