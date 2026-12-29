import FenpoCore
import FenpoProtocol
import Testing

struct PCLoadTests {
    func drive(_ name: String, free: UInt64, total: UInt64) -> Fenpo_V1_PcDrive {
        var drive = Fenpo_V1_PcDrive()
        drive.name = name
        drive.free = free
        drive.total = total
        return drive
    }

    @Test
    func readsThePCsNumbers() {
        var message = Fenpo_V1_PcLoad()
        message.processorPercent = 25
        message.memoryUsed = 4
        message.memoryTotal = 16
        message.drives = [drive("C:", free: 25, total: 100)]
        message.batteryPercent = 0
        message.charging = true
        message.uptimeSeconds = 90
        let load = PCLoad(message)
        #expect(load.processor == 0.25)
        #expect(load.memory == 0.25)
        #expect(load.drives.first?.fraction == 0.75)
        #expect(load.battery == 0)
        #expect(load.isCharging)
        #expect(load.uptime == 90)
        #expect(PCLoad(Fenpo_V1_PcLoad()).battery == nil)
        #expect(PCLoad(Fenpo_V1_PcLoad()).memory == 0)
    }

    @Test
    func oddNumbersStayInTheirLimits() {
        var message = Fenpo_V1_PcLoad()
        message.processorPercent = .max
        message.memoryUsed = .max
        message.memoryTotal = .max
        message.batteryPercent = 900
        message.uptimeSeconds = .max
        message.drives = [drive("C:", free: 9, total: 0), drive("", free: 1, total: 2), drive("D:", free: .max, total: .max), drive("D:", free: 1, total: 2)]
            + (0..<100).map { drive("X\($0)", free: 1, total: 2) }
        let load = PCLoad(message)
        #expect(load.processor == 1)
        #expect(load.memory == 1)
        #expect(load.memoryUsed <= UInt64(Int64.max))
        #expect(load.battery == 100)
        #expect(load.uptime < 400_000_000)
        #expect(load.drives.first?.id == "D:")
        #expect(load.drives.first?.fraction == 0)
        #expect(load.drives.count < PCLoad.maxDrives)
    }
}
