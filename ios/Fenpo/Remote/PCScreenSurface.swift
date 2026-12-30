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

    /// The finger pushes the PC's pointer, as on a touchpad, instead of touching the picture.
    let pushesPointer: Bool

    /// The pointer follows a finger; places are 0...1 of the monitor.
    let onPoint: (CGPoint) -> Void
    let onClick: (CGPoint) -> Void
    let onRightClick: (CGPoint) -> Void
    /// The left button goes down at a place for a drag, or up again.
    let onPress: (CGPoint) -> Void
    let onRelease: () -> Void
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
        let twoFingerTap = UITapGestureRecognizer(target: coordinator, action: #selector(Coordinator.twoFingerTap(_:)))
        twoFingerTap.numberOfTouchesRequired = 2
        for recognizer in [drag, two, pinch, tap, twoFingerTap, hold] as [UIGestureRecognizer] {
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
        /// Where the pointer is, as far as this iPhone put it there.
        private var pointer = CGPoint(x: 0.5, y: 0.5)
        private var held: (start: CGPoint, last: CGPoint)?
        private var isDragging = false

        /// A held finger that goes farther than this drags, in points.
        private static let dragStart: CGFloat = 10

        init(surface: PCScreenSurface) {
            self.surface = surface
        }

        @objc func tap(_ recognizer: UITapGestureRecognizer) {
            guard let view = recognizer.view as? PictureView else {
                return
            }
            if surface.pushesPointer {
                surface.onClick(pointer)
                return
            }
            let point = taps.place(for: recognizer.location(in: view), at: CACurrentMediaTime())
            if let place = view.viewport.place(at: point) {
                surface.onClick(place)
            }
        }

        @objc func twoFingerTap(_ recognizer: UITapGestureRecognizer) {
            if surface.pushesPointer {
                surface.onRightClick(pointer)
            }
        }

        /// A held finger: moved it drags; lifted it clicks right, unless it pushes the pointer.
        @objc func hold(_ recognizer: UILongPressGestureRecognizer) {
            guard let view = recognizer.view as? PictureView else {
                return
            }
            let point = recognizer.location(in: view)
            switch recognizer.state {
            case .began:
                guard surface.pushesPointer || view.viewport.place(at: point) != nil else {
                    return
                }
                UIImpactFeedbackGenerator(style: .medium).impactOccurred()
                held = (point, point)
                if surface.pushesPointer {
                    press(at: pointer)
                }
            case .changed:
                guard let held else {
                    return
                }
                self.held?.last = point
                if surface.pushesPointer {
                    push(view, dx: point.x - held.last.x, dy: point.y - held.last.y)
                    return
                }
                if !isDragging, hypot(point.x - held.start.x, point.y - held.start.y) > Self.dragStart, let start = view.viewport.place(at: held.start) {
                    press(at: start)
                }
                if isDragging, let place = view.viewport.place(at: point) {
                    surface.onPoint(place)
                }
            case .ended, .cancelled, .failed:
                if isDragging {
                    isDragging = false
                    surface.onRelease()
                } else if recognizer.state == .ended, let held, let place = view.viewport.place(at: held.start) {
                    surface.onRightClick(place)
                }
                held = nil
            default:
                break
            }
        }

        private func press(at place: CGPoint) {
            isDragging = true
            surface.onPress(place)
        }

        /// Pushes the pointer; the enlarged picture goes along.
        private func push(_ view: PictureView, dx: CGFloat, dy: CGFloat) {
            pointer = view.viewport.pushed(pointer, dx: dx, dy: dy)
            view.viewport.show(pointer)
            surface.onPoint(pointer)
        }

        /// One finger moves the enlarged picture; over the whole screen the pointer follows it.
        @objc func drag(_ recognizer: UIPanGestureRecognizer) {
            guard let view = recognizer.view as? PictureView else {
                return
            }
            let moved = recognizer.translation(in: view)
            recognizer.setTranslation(.zero, in: view)
            if surface.pushesPointer {
                push(view, dx: moved.x, dy: moved.y)
            } else if view.viewport.zoom > 1 {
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
                if let place = surface.pushesPointer ? pointer : view.viewport.place(at: recognizer.location(in: view)) {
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
