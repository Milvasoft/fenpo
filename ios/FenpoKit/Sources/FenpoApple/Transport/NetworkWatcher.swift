#if os(iOS)
import Foundation
import Network

/// Tells when the iPhone's network changed: another Wi-Fi, Wi-Fi back on, a VPN. Tells it
/// only while Fenpo is in front; whether there is Wi-Fi stays right in the background too.
@MainActor
final class NetworkWatcher {
    /// Called after a change, not for the state at the start.
    var onChange: (() -> Void)?

    /// Called when the iPhone got a Wi-Fi network, also in the background.
    var onWiFi: (() -> Void)?

    /// The iPhone has a Wi-Fi network; `nil` until iOS said so.
    private(set) var hasWiFi: Bool?

    /// The way out leads through a VPN; known only while Fenpo is in front.
    private(set) var hasVPN = false

    private var monitor: NWPathMonitor?
    private var wifiMonitor: NWPathMonitor?
    private var last: String?
    /// Tells a late callback of a stopped monitor from one of the current.
    private var generation = 0

    /// Starts watching; safe to call again.
    func start() {
        guard monitor == nil else {
            return
        }
        let monitor = NWPathMonitor()
        last = nil
        generation += 1
        let current = generation
        monitor.pathUpdateHandler = { [weak self] path in
            let interfaces = path.availableInterfaces.map(\.name).joined(separator: ",")
            let gateways = path.gateways.map { String(describing: $0) }.joined(separator: ",")
            let state = "\(path.status) \(interfaces) \(gateways)"
            let hasVPN = path.status == .satisfied && path.usesInterfaceType(.other)
            MainActor.assumeIsolated {
                guard let self, self.monitor != nil, self.generation == current else {
                    return
                }
                self.hasVPN = hasVPN
                self.changed(to: state)
            }
        }
        self.monitor = monitor
        monitor.start(queue: .main)

        watchWiFi()
    }

    /// Goes on in the background: a photo backup that starts there needs to know it.
    private func watchWiFi() {
        guard wifiMonitor == nil else {
            return
        }
        // The general path leaves Wi-Fi out when mobile data is the better way to the internet.
        let wifiMonitor = NWPathMonitor(requiredInterfaceType: .wifi)
        wifiMonitor.pathUpdateHandler = { [weak self] path in
            let hasWiFi = path.status == .satisfied
            MainActor.assumeIsolated {
                guard let self, self.hasWiFi != hasWiFi else {
                    return
                }
                self.hasWiFi = hasWiFi
                if hasWiFi {
                    self.onWiFi?()
                }
            }
        }
        self.wifiMonitor = wifiMonitor
        wifiMonitor.start(queue: .main)
    }

    /// Stops watching.
    func stop() {
        monitor?.cancel()
        monitor = nil
    }

    private func changed(to state: String) {
        defer {
            last = state
        }
        if let last, last != state {
            FenpoLog("WiFi").info("Network changed: \(state)")
            onChange?()
        }
    }
}
#endif
