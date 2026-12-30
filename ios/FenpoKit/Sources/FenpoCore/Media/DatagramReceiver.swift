import FenpoProtocol
import SwiftProtobuf

/// Seals and opens the datagrams of one media connection.
public protocol DatagramSealing {
    /// Seals a message under the next number.
    /// - Parameter plaintext: `MediaDatagram` bytes.
    mutating func seal(_ plaintext: [UInt8]) throws -> [UInt8]

    /// Opens a datagram of the PC.
    /// - Parameter datagram: What came.
    /// - Returns: Its number and the message; `nil` when it is not one of the PC's.
    func open(_ datagram: [UInt8]) -> (number: UInt64, plaintext: [UInt8])?
}

/// The iPhone's side of pictures as datagrams: opens what comes, puts pictures together and reports. The
/// caller has the socket. Times are milliseconds from any start.
public struct DatagramReceiver<Seal: DatagramSealing> {
    private static var reportEvery: UInt64 { 50 }

    private var seal: Seal
    private var pictures = DatagramPictures()
    private var highest: UInt64 = 0
    private var received: UInt64 = 0
    private var sentMs: UInt32 = 0
    private var arrivedMs: UInt32 = 0
    private var hasNews = false
    private var isAsked = false
    private var reported: UInt64 = 0

    /// Creates a receiver.
    /// - Parameter seal: With the key the iPhone made for the connection.
    public init(seal: Seal) {
        self.seal = seal
    }

    /// Takes a datagram.
    /// - Parameters:
    ///   - datagram: What came.
    ///   - now: Time.
    /// - Returns: The pictures that can be shown now, and whether it is the PC's and the newest so far:
    ///   answers go to where that came from.
    public mutating func take(_ datagram: [UInt8], at now: UInt64) -> (packets: [Fenpo_V1_StreamPacket], isNewest: Bool) {
        guard let opened = seal.open(datagram), let message = try? Fenpo_V1_MediaDatagram(serializedBytes: opened.plaintext) else {
            return ([], false)
        }
        let isNewest = opened.number > highest
        received += 1
        hasNews = true
        if isNewest {
            highest = opened.number
            arrivedMs = UInt32(truncatingIfNeeded: now)
            sentMs = 0
        }
        switch message.body {
        case .piece(let piece):
            if isNewest {
                sentMs = piece.sentMs
            }
            return (pictures.take(piece, at: now), isNewest)
        case .probe(let probe) where isNewest:
            sentMs = probe.sentMs
            pictures.heard(probe.picture, at: now)
            isAsked = true
        default:
            break
        }
        return ([], isNewest)
    }

    /// Reports when there is a reason to; to be called every few milliseconds and after every datagram.
    /// - Parameter now: Time.
    /// - Returns: A datagram for the PC, or `nil`.
    public mutating func report(at now: UInt64) -> [UInt8]? {
        guard highest > 0 else {
            return nil
        }
        let missing = pictures.missing(at: now)
        let isDue = (isAsked || now - reported >= Self.reportEvery) && (hasNews || pictures.isKeyFrameWanted)
        guard !missing.isEmpty || isDue else {
            return nil
        }
        reported = now
        hasNews = false
        isAsked = false
        var report = Fenpo_V1_DatagramReport()
        report.sentMs = sentMs
        report.arrivedMs = arrivedMs
        report.highest = highest
        report.received = received
        report.missing = missing
        report.keyFrameWanted = pictures.isKeyFrameWanted
        var message = Fenpo_V1_MediaDatagram()
        message.report = report
        guard let bytes: [UInt8] = try? message.serializedBytes() else {
            return nil
        }
        return try? seal.seal(bytes)
    }
}

/// Joins the pictures of the media connection and of the datagrams. After a change from one to the other some
/// of the old way are still coming; what is older than the last one shown is left out.
public struct NewestFirst: Sendable {
    private var last: UInt64 = 0

    /// Creates one for a stream.
    public init() {
    }

    /// Whether a packet of either way may be shown.
    /// - Parameter packet: The packet.
    public mutating func lets(_ packet: Fenpo_V1_StreamPacket) -> Bool {
        guard packet.track != .audio else {
            return true
        }
        // Parameter sets have the time of the key frame behind them.
        if last > 0, packet.ptsUs < last || (packet.ptsUs == last && !packet.keyFrame) {
            return false
        }
        last = packet.ptsUs
        return true
    }
}
