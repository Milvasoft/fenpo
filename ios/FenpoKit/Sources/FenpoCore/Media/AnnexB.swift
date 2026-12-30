/// Converts H.264/HEVC access units between AVCC (length-prefixed NAL units, what VideoToolbox gives
/// and takes) and Annex-B (start-code-prefixed, what goes to and comes from the PC).
public enum AnnexB {
    /// The 4-byte start code.
    public static let startCode: [UInt8] = [0, 0, 0, 1]

    /// Most NAL units looked for in one access unit; a real one has a few.
    public static let maxUnits = 256

    /// Finds the NAL units of an access unit, after start codes of three or four bytes.
    /// - Parameter bytes: Access unit in Annex-B.
    /// - Returns: Where each unit lies, without its start code and without zeros behind it.
    public static func units(in bytes: [UInt8]) -> [Range<Int>] {
        var units: [Range<Int>] = []
        var start: Int?
        var index = 0

        func close(at end: Int) {
            guard let first = start else {
                return
            }
            var last = end
            // Zeros before a start code belong to the start code or are padding; no unit ends with one.
            while last > first, bytes[last - 1] == 0 {
                last -= 1
            }
            if last > first {
                units.append(first..<last)
            }
        }

        while index + 2 < bytes.count, units.count < maxUnits {
            if bytes[index + 2] > 1 {
                index += 3
            } else if bytes[index] == 0, bytes[index + 1] == 0, bytes[index + 2] == 1 {
                close(at: index)
                start = index + 3
                index += 3
            } else {
                index += 1
            }
        }
        if units.count < maxUnits {
            close(at: bytes.count)
        }
        return units
    }

    /// Rewrites length prefixes as start codes. Stops at a truncated unit.
    /// - Parameters:
    ///   - avcc: Access unit with big-endian length prefixes.
    ///   - lengthSize: Size of each prefix (1, 2 or 4 bytes).
    public static func from(avcc: [UInt8], lengthSize: Int = 4) -> [UInt8] {
        guard [1, 2, 4].contains(lengthSize) else {
            return []
        }
        var result: [UInt8] = []
        result.reserveCapacity(avcc.count + 16)
        var offset = 0
        while offset + lengthSize <= avcc.count {
            var length = 0
            for index in 0..<lengthSize {
                length = length << 8 | Int(avcc[offset + index])
            }
            offset += lengthSize
            guard length > 0, offset + length <= avcc.count else {
                break
            }
            result += startCode
            result += avcc[offset..<(offset + length)]
            offset += length
        }
        return result
    }
}
