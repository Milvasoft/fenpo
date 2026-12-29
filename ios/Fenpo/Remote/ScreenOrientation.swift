import UIKit

/// Lets one screen turn with the iPhone while the rest of Fenpo stands upright; `FenpoAppDelegate`
/// tells iOS.
@MainActor
enum ScreenOrientation {
    /// The screen in front may lie on its side.
    private(set) static var isFree = false

    /// The screen that may turn opened.
    static func free() {
        isFree = true
        update()
    }

    /// It closed: Fenpo stands upright again.
    static func hold() {
        isFree = false
        update()
        turn(toLandscape: false)
    }

    /// Turns the screen without turning the iPhone, for people who lock the orientation.
    /// - Parameter isLandscape: On its side, or upright.
    static func turn(toLandscape isLandscape: Bool) {
        for scene in scenes {
            scene.requestGeometryUpdate(.iOS(interfaceOrientations: isLandscape ? .landscapeRight : .portrait))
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
