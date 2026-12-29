/// Why the paired PC is not reachable, for Home: each reason has its own text and way forward.
public enum ConnectionProblem: Equatable, Sendable, CaseIterable {
    /// The user disconnected on purpose.
    case paused

    /// The iPhone has neither Wi-Fi nor Bluetooth.
    case offline

    /// The iPhone is not on Wi-Fi, and Bluetooth does not reach the PC.
    case noWiFi

    /// iOS does not let Fenpo use the local network.
    case localNetworkDenied

    /// Something else answered at the PC's address.
    case otherDevice

    /// The PC did not answer: off, asleep, on another network or without Fenpo.
    case pcUnreachable

    /// Finds the reason.
    /// - Parameters:
    ///   - links: Connection paths that are up.
    ///   - failures: What went wrong at each address in the last attempt over Wi-Fi; `nil` before the
    ///     first one ended.
    ///   - hasWiFi: The iPhone has a Wi-Fi network; `nil` while unknown.
    ///   - isBluetoothOff: Bluetooth is off or Fenpo may not use it.
    ///   - isPaused: The user disconnected on purpose.
    ///   - hasVPN: A VPN is on, which can lead to the PC without Wi-Fi.
    /// - Returns: `nil` while the PC is reachable or Fenpo is still looking for it.
    public static func find(links: ChannelLinks, failures: [AddressFailure]?, hasWiFi: Bool?, isBluetoothOff: Bool, isPaused: Bool = false, hasVPN: Bool = false) -> ConnectionProblem? {
        guard !isPaused else {
            return .paused
        }
        guard !links.wifi, !links.usb, let failures else {
            return nil
        }
        // Without this permission files and the camera never work, also when Bluetooth does.
        if failures.contains(.localNetworkDenied) {
            return .localNetworkDenied
        }
        guard !links.bluetooth else {
            // Normal: the two may be on different networks.
            return nil
        }
        if hasWiFi == false, !hasVPN {
            return isBluetoothOff ? .offline : .noWiFi
        }
        return failures.contains(.wrongCertificate) ? .otherDevice : .pcUnreachable
    }
}
