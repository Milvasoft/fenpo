import AVFoundation
import FenpoCore
import SwiftUI
import UIKit

/// The PC's picture and the touches on it. UIKit, since the picture has to follow two fingers at once
/// and SwiftUI gestures cannot tell one finger from two.
struct PCScreenSurface: UIViewRepresentable {
    /// Shows the picture; `nil` in previews.
    let layer: AVSampleBufferDisplayLayer?

    /// Size of the picture in its own pixels.
    let pictureSize: CGSize

    /// The picture was made for this iPhone's screen and fills it.
    let fills: Bool

    /// The pointer follows a finger; places are 0...1 of the monitor.
    let onPoint: (CGPoint) -> Void
    let onClick: (CGPoint) -> Void
    let onRightClick: (CGPoint) -> Void
    /// Two fingers moved over a place, in points.
    let onScroll: (CGPoint, CGFloat, CGFloat) -> Void

    func makeCoordinator() -> Coordinator {
        Coordinator(surface: self)
    }

    func makeUIView(context: Context) -> PictureView {
        let view = PictureView(picture: layer)
        let coordinator = context.coordinator
        let drag = UIPanGestureRecognizer(target: coordinator, action: #selector(Coordinator.drag(_:)))
        drag.maximumNumberOfTouches = 1
        let two = UIPanGestureRecognizer(target: coordinator, action: #selector(Coordinator.twoFingers(_:)))
        two.minimumNumberOfTouches = 2
        two.maximumNumberOfTouches = 2
        let pinch = UIPinchGestureRecognizer(target: coordinator, action: #selector(Coordinator.pinch(_:)))
        let tap = UITapGestureRecognizer(target: coordinator, action: #selector(Coordinator.tap(_:)))
        let hold = UILongPressGestureRecognizer(target: coordinator, action: #selector(Coordinator.hold(_:)))
        hold.minimumPressDuration = 0.45
        for recognizer in [drag, two, pinch, tap, hold] as [UIGestureRecognizer] {
            recognizer.delegate = coordinator
            view.addGestureRecognizer(recognizer)
        }
        return view
    }

    func updateUIView(_ view: PictureView, context: Context) {
        context.coordinator.surface = self
        view.show(size: pictureSize, fills: fills)
    }

    /// Keeps the picture where the viewport says.
    final class PictureView: UIView {
        var viewport = ScreenViewport() {
            didSet {
                if viewport != oldValue {
                    place()
                }
            }
        }

        private let picture: AVSampleBufferDisplayLayer?
        private var size = CGSize.zero
        private var fills = false

        init(picture: AVSampleBufferDisplayLayer?) {
            self.picture = picture
            super.init(frame: .zero)
            backgroundColor = .black
            clipsToBounds = true
            isMultipleTouchEnabled = true
            isAccessibilityElement = true
            accessibilityTraits = .allowsDirectInteraction
            accessibilityLabel = String(localized: "pcScreen.title")
            if let picture {
                layer.addSublayer(picture)
            }
        }

        @available(*, unavailable)
        required init?(coder: NSCoder) {
            fatalError("init(coder:) is not used")
        }

        func show(size: CGSize, fills: Bool) {
            self.size = size
            self.fills = fills
            viewport.resize(picture: size, area: bounds.size, fills: fills)
        }

        override func layoutSubviews() {
            super.layoutSubviews()
            viewport.resize(picture: size, area: bounds.size, fills: fills)
        }

        private func place() {
            CATransaction.begin()
            CATransaction.setDisableActions(true)
            picture?.frame = viewport.frame
            CATransaction.commit()
        }
    }

    @MainActor
    final class Coordinator: NSObject, UIGestureRecognizerDelegate {
        var surface: PCScreenSurface
        private var taps = TapPlaces()
        private var fingers = TwoFingerGesture()
        private var way: CGPoint = .zero
        private var scale: CGFloat = 1

        init(surface: PCScreenSurface) {
            self.surface = surface
        }

        @objc func tap(_ recognizer: UITapGestureRecognizer) {
            guard let view = recognizer.view as? PictureView else {
                return
            }
            let point = taps.place(for: recognizer.location(in: view), at: CACurrentMediaTime())
            if let place = view.viewport.place(at: point) {
                surface.onClick(place)
            }
        }

        @objc func hold(_ recognizer: UILongPressGestureRecognizer) {
            guard recognizer.state == .began, let view = recognizer.view as? PictureView, let place = view.viewport.place(at: recognizer.location(in: view)) else {
                return
            }
            UIImpactFeedbackGenerator(style: .medium).impactOccurred()
            surface.onRightClick(place)
        }

        /// One finger moves the enlarged picture; over the whole screen the pointer follows it.
        @objc func drag(_ recognizer: UIPanGestureRecognizer) {
            guard let view = recognizer.view as? PictureView else {
                return
            }
            let moved = recognizer.translation(in: view)
            recognizer.setTranslation(.zero, in: view)
            if view.viewport.zoom > 1 {
                view.viewport.pan(dx: moved.x, dy: moved.y)
            } else if let place = view.viewport.place(at: recognizer.location(in: view)) {
                surface.onPoint(place)
            }
        }

        @objc func twoFingers(_ recognizer: UIPanGestureRecognizer) {
            guard let view = recognizer.view as? PictureView else {
                return
            }
            if recognizer.state == .began, scale == 1 {
                fingers = TwoFingerGesture()
                way = .zero
            }
            let moved = recognizer.translation(in: view)
            recognizer.setTranslation(.zero, in: view)
            way = CGPoint(x: way.x + moved.x, y: way.y + moved.y)
            fingers.moved(scale: scale, way: hypot(way.x, way.y))
            switch fingers.kind {
            case .undecided:
                break
            case .zoom:
                view.viewport.pan(dx: moved.x, dy: moved.y)
            case .scroll:
                if let place = view.viewport.place(at: recognizer.location(in: view)) {
                    surface.onScroll(place, moved.x, moved.y)
                }
            }
            if [.ended, .cancelled, .failed].contains(recognizer.state) {
                way = .zero
            }
        }

        @objc func pinch(_ recognizer: UIPinchGestureRecognizer) {
            guard let view = recognizer.view as? PictureView else {
                return
            }
            if recognizer.state == .began, way == .zero {
                fingers = TwoFingerGesture()
            }
            let factor = recognizer.scale
            recognizer.scale = 1
            scale *= factor
            fingers.moved(scale: scale, way: hypot(way.x, way.y))
            // With one finger lifted the middle jumps to the other one.
            if fingers.kind == .zoom, recognizer.numberOfTouches == 2 {
                view.viewport.pinch(by: factor, around: recognizer.location(in: view))
            }
            if [.ended, .cancelled, .failed].contains(recognizer.state) {
                scale = 1
            }
        }

        /// Only the two gestures of two fingers run together; which one counts, `fingers` decides.
        func gestureRecognizer(_ gestureRecognizer: UIGestureRecognizer, shouldRecognizeSimultaneouslyWith other: UIGestureRecognizer) -> Bool {
            isOfTwoFingers(gestureRecognizer) && isOfTwoFingers(other)
        }

        private func isOfTwoFingers(_ recognizer: UIGestureRecognizer) -> Bool {
            recognizer is UIPinchGestureRecognizer || (recognizer as? UIPanGestureRecognizer)?.minimumNumberOfTouches == 2
        }
    }
}
