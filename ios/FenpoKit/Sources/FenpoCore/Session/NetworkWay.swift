/// How the data channel reaches the PC. The app's own words for it stay short: they stand on the connection pill.
public enum NetworkWay: String, Equatable, Sendable, CaseIterable {
    /// The network both are in.
    case wifi

    /// The user's own VPN (Tailscale, WireGuard...), also from outside the home.
    case vpn

    /// The iPhone's Personal Hotspot, over Wi-Fi or the USB cable.
    case hotspot

    /// Finds the way of an open connection.
    /// - Parameters:
    ///   - local: The iPhone's address on it, e.g. "192.168.1.7"; `nil` when iOS does not say.
    ///   - remote: The PC's address.
    ///   - interface: Name of the network interface, e.g. "en0"; `nil` when iOS does not say.
    ///   - usesWiFi: iOS counts it as Wi-Fi.
    ///   - usesOther: iOS counts it as neither Wi-Fi nor mobile data nor a cable, like every tunnel.
    public static func find(local: String?, remote: String?, interface: String?, usesWiFi: Bool, usesOther: Bool) -> NetworkWay {
        // Every iPhone uses this network for its hotspot and is the first in it; as a guest in
        // another phone's hotspot it is not.
        if isInHotspotNetwork(remote), local == hotspotHost || (local == nil && !usesWiFi) {
            return .hotspot
        }
        if let interface, tunnelNames.contains(where: interface.hasPrefix) {
            return .vpn
        }
        return usesOther && !usesWiFi ? .vpn : .wifi
    }

    private static let hotspotHost = "172.20.10.1"
    private static let tunnelNames = ["utun", "ipsec", "ppp", "tun", "tap"]

    /// 172.20.10.0/28
    private static func isInHotspotNetwork(_ address: String?) -> Bool {
        guard let parts = address?.split(separator: ".", omittingEmptySubsequences: false), parts.count == 4, parts[0] == "172", parts[1] == "20", parts[2] == "10", let last = UInt8(parts[3]) else {
            return false
        }
        return last < 16
    }
}
