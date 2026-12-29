import FenpoProtocol

/// A network adapter of the PC that Windows lets wake it (protocol/README.md, "Waking the PC").
public struct WakeTarget: Codable, Equatable, Sendable {
    /// The port wake packets go to.
    public static let port: UInt16 = 9

    /// Hardware address, 6 bytes.
    public let mac: [UInt8]

    /// The PC's last IPv4 address on this adapter. The packet goes there: sending to everyone on the
    /// network needs a right that Apple gives to few apps.
    public let address: String

    /// Reads what the PC sent.
    /// - Parameter message: Entry of `PcStatus.wake_targets`.
    /// - Returns: `nil` when it has no usable address.
    public init?(_ message: Fenpo_V1_WakeTarget) {
        guard message.mac.count == 6, message.mac.contains(where: { $0 != 0 }), Self.isIPv4(message.address) else {
            return nil
        }
        mac = Array(message.mac)
        address = message.address
    }

    /// The packet the adapter waits for: six times FF, then its address sixteen times.
    public var packet: [UInt8] {
        [UInt8](repeating: 0xFF, count: 6) + (0..<16).flatMap { _ in mac }
    }

    /// A single PC's address: four numbers, and none that means "everyone" or this device.
    private static func isIPv4(_ address: String) -> Bool {
        let parts = address.split(separator: ".", omittingEmptySubsequences: false)
        let numbers = parts.compactMap { part in
            part.count <= 3 && part.utf8.allSatisfy { (UInt8(ascii: "0")...UInt8(ascii: "9")).contains($0) } ? UInt8(part) : nil
        }
        guard parts.count == 4, numbers.count == 4 else {
            return false
        }
        return numbers[0] != 0 && numbers[0] != 127 && numbers[0] < 224
    }
}
