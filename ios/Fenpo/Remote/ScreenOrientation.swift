import FenpoCore
import UIKit

/// Lets one screen turn with the iPhone, or keeps it on its side, while the rest of Fenpo stands
/// upright; `FenpoAppDelegate` tells iOS.
@MainActor
enum ScreenOrientation {
    /// How the screen in front may lie.
    private(set) static var allowed: UIInterfaceOrientationMask = .portrait

    /// The screen that may turn opened.
    static func free() {
        allowed = .allButUpsideDown
        update()
    }

    /// The screen that always lies on its side opened.
    static func lie() {
        allowed = .landscape
        update()
        turn(to: .landscape)
    }

    /// It closed: Fenpo stands upright again.
    static func hold() {
        allowed = .portrait
        update()
        turn(toLandscape: false)
    }

    /// Turns the screen without turning the iPhone, for people who lock the orientation.
    /// - Parameter isLandscape: On its side, or upright.
    static func turn(toLandscape isLandscape: Bool) {
        turn(to: isLandscape ? .landscapeRight : .portrait)
    }

    private static func turn(to orientations: UIInterfaceOrientationMask) {
        for scene in scenes {
            scene.requestGeometryUpdate(.iOS(interfaceOrientations: orientations))
        }
    }

    /// The iPhone's screen as it is held now, for a second screen of the PC.
    static var extraScreenSize: ExtraScreenSize? {
        scenes.compactMap { $0.keyWindow }.first.flatMap {
            ExtraScreenSize(area: $0.bounds.size, scale: $0.traitCollection.displayScale)
        }
    }

    private static var scenes: [UIWindowScene] {
        UIApplication.shared.connectedScenes.compactMap { $0 as? UIWindowScene }
    }

    private static func update() {
        for scene in scenes {
            var controller = scene.keyWindow?.rootViewController
            while let current = controller {
                current.setNeedsUpdateOfSupportedInterfaceOrientations()
                controller = current.presentedViewController
            }
        }
    }
}
