import FenpoProtocol

/// How busy the PC is, as it last said.
public struct PCLoad: Equatable, Sendable {
    /// A drive of the PC.
    public struct Drive: Equatable, Sendable, Identifiable {
        /// Its name, such as "C:".
        public let id: String

        /// Free bytes.
        public let free: UInt64

        /// All bytes.
        public let total: UInt64

        /// How full it is, 0 to 1.
        public var fraction: Double {
            1 - Double(free) / Double(total)
        }
    }

    /// Most drives shown.
    public static let maxDrives = 8

    /// From here on a value is worth a look, 0 to 1.
    public static let high = 0.9

    /// Longest time shown: ten years.
    private static let maxUptime: UInt64 = 10 * 366 * 86_400

    /// How busy the processor is, 0 to 1.
    public let processor: Double

    /// Bytes of memory in use.
    public let memoryUsed: UInt64

    /// All bytes of memory; 0 when the PC does not know.
    public let memoryTotal: UInt64

    /// The PC's drives.
    public let drives: [Drive]

    /// Charge of the battery in percent; `nil` for a PC without one.
    public let battery: Int?

    /// The battery is charging.
    public let isCharging: Bool

    /// Seconds since Windows started.
    public let uptime: Int

    /// How full the memory is, 0 to 1.
    public var memory: Double {
        memoryTotal == 0 ? 0 : Double(memoryUsed) / Double(memoryTotal)
    }

    /// Creates a load.
    public init(processor: Double, memoryUsed: UInt64, memoryTotal: UInt64, drives: [Drive], battery: Int?, isCharging: Bool, uptime: Int) {
        self.processor = processor
        self.memoryUsed = memoryUsed
        self.memoryTotal = memoryTotal
        self.drives = drives
        self.battery = battery
        self.isCharging = isCharging
        self.uptime = uptime
    }

    /// Reads the PC's message; what makes no sense is brought into its limits or left out.
    /// - Parameter message: From the PC.
    public init(_ message: Fenpo_V1_PcLoad) {
        var names: Set<String> = []
        self.init(
            processor: Double(min(message.processorPercent, 100)) / 100,
            memoryUsed: min(message.memoryUsed, Self.bytes(message.memoryTotal)),
            memoryTotal: Self.bytes(message.memoryTotal),
            drives: message.drives.prefix(Self.maxDrives).compactMap { drive in
                guard drive.total > 0, let name = PCName.usable(drive.name), names.insert(name).inserted else {
                    return nil
                }
                let total = Self.bytes(drive.total)
                return Drive(id: name, free: min(drive.free, total), total: total)
            },
            battery: message.hasBatteryPercent ? Int(min(message.batteryPercent, 100)) : nil,
            isCharging: message.charging,
            uptime: Int(min(message.uptimeSeconds, Self.maxUptime))
        )
    }

    /// At most what a signed number holds, for the texts.
    private static func bytes(_ value: UInt64) -> UInt64 {
        min(value, UInt64(Int64.max))
    }
}
