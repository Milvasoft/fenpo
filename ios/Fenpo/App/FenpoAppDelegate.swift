import FenpoApple
import UIKit
import UserNotifications

/// Logs why and how the app was launched; device test S4 reads this to see BLE relaunches.
final class FenpoAppDelegate: NSObject, UIApplicationDelegate, UNUserNotificationCenterDelegate {
    private let log = FenpoLog("App")

    func application(_ application: UIApplication, didFinishLaunchingWithOptions launchOptions: [UIApplication.LaunchOptionsKey: Any]? = nil) -> Bool {
        let centrals = launchOptions?[.bluetoothCentrals] as? [String] ?? []
        let reason = centrals.isEmpty ? "user or system" : "Bluetooth restoration \(centrals)"
        log.info("Launch \(LocalDevice.appVersion), reason: \(reason), app \(application.applicationState.logName), protected data \(application.isProtectedDataAvailable ? "available" : "locked")")
        UNUserNotificationCenter.current().delegate = self
        FenpoApp.services?.launched(protectedDataAvailable: application.isProtectedDataAvailable)
        return true
    }

    /// Also the first unlock after a restart, when iOS may have started Fenpo for Bluetooth before.
    func applicationProtectedDataDidBecomeAvailable(_ application: UIApplication) {
        FenpoApp.services?.protectedDataBecameAvailable()
    }

    /// Notifications show while Fenpo is open too: the PC's notifications, files that arrived, the hotspot hint.
    nonisolated func userNotificationCenter(_ center: UNUserNotificationCenter, willPresent notification: UNNotification) async -> UNNotificationPresentationOptions {
        [.banner, .list, .sound]
    }

    /// Tapping "Your PC wants to open a link" is the user's yes. Only http and https links open.
    nonisolated func userNotificationCenter(_ center: UNUserNotificationCenter, didReceive response: UNNotificationResponse) async {
        let request = response.notification.request
        guard request.identifier == PCLink.notificationID,
              let text = request.content.userInfo[PCLink.userInfoKey] as? String,
              let url = PCLink.webURL(text) else {
            return
        }
        await MainActor.run { UIApplication.shared.open(url) }
    }

    func applicationWillTerminate(_ application: UIApplication) {
        log.info("Will terminate")
    }
}
