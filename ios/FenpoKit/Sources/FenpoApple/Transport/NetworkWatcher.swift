#if os(iOS)
import Foundation
import Network

/// Tells when the iPhone's network changed: another Wi-Fi, Wi-Fi back on, a VPN. Runs only while
/// Fenpo is in front.
@MainActor
final class NetworkWatcher {
    /// Called after a change, not for the state at the start.
    var onChange: (() -> Void)?

    /// The iPhone has a Wi-Fi network; `nil` until iOS said so.
    private(set) var hasWiFi: Bool?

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
            MainActor.assumeIsolated {
                guard let self, self.monitor != nil, self.generation == current else {
                    return
                }
                self.changed(to: state)
            }
        }
        self.monitor = monitor
        monitor.start(queue: .main)

        // The general path leaves Wi-Fi out when mobile data is the better way to the internet.
        let wifiMonitor = NWPathMonitor(requiredInterfaceType: .wifi)
        wifiMonitor.pathUpdateHandler = { [weak self] path in
            let hasWiFi = path.status == .satisfied
            MainActor.assumeIsolated {
                guard let self, self.wifiMonitor != nil, self.generation == current else {
                    return
                }
                self.hasWiFi = hasWiFi
            }
        }
        self.wifiMonitor = wifiMonitor
        wifiMonitor.start(queue: .main)
    }

    /// Stops watching.
    func stop() {
        monitor?.cancel()
        monitor = nil
        wifiMonitor?.cancel()
        wifiMonitor = nil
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
