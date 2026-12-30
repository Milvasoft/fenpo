import FenpoProtocol
import Foundation

/// Puts pictures that come as datagrams together again, in their order, and says what is missing
/// (protocol/README.md, "Pictures as datagrams"). Times are milliseconds from any start.
public struct DatagramPictures {
    /// Most pieces of a picture.
    public static let mostPieces: UInt32 = 4_096

    private static let mostWaiting: UInt32 = 64
    private static let mostMissing = 200
    /// Datagrams overtake each other a little; that is not a loss yet.
    private static let overtakes: UInt64 = 4
    private static let askAgain: UInt64 = 20
    private static let asksAtLeastEvery: UInt64 = 50
    private static let givesUp: UInt64 = 250

    private var waiting: [UInt32: Partial] = [:]
    private var next: UInt32 = 0
    private var newest: UInt32 = 0

    /// Nothing can be shown before a key frame comes.
    public private(set) var isKeyFrameWanted = false

    /// Creates one for a connection.
    public init() {
    }

    /// Takes a piece.
    /// - Parameters:
    ///   - piece: Piece.
    ///   - now: Time.
    /// - Returns: What can be shown now, in the form of the media connection.
    public mutating func take(_ piece: Fenpo_V1_DatagramPiece, at now: UInt64) -> [Fenpo_V1_StreamPacket] {
        guard piece.picture >= max(next, 1), piece.count > 0, piece.count <= Self.mostPieces, piece.index < piece.count, !piece.data.isEmpty else {
            return []
        }
        // The first picture is a key frame. When another one comes first, that is on its way.
        next = max(next, 1)
        expect(piece.picture, at: now)
        guard waiting[piece.picture]?.add(piece) == true else {
            return []
        }
        return ready()
    }

    /// The PC said which picture was its last.
    /// - Parameters:
    ///   - picture: Its number, 0 for none.
    ///   - now: Time.
    public mutating func heard(_ picture: UInt32, at now: UInt64) {
        guard picture > 0 else {
            return
        }
        next = max(next, 1)
        expect(picture, at: now)
    }

    /// Says what has to be sent again. What was asked for is asked for again only after a while.
    /// - Parameter now: Time.
    /// - Returns: The missing pieces; empty when nothing is, or a key frame is wanted instead.
    public mutating func missing(at now: UInt64) -> [Fenpo_V1_DatagramMissing] {
        if let first = waiting[next], now - first.since > (newest > next ? Self.givesUp : Self.givesUp * 2) {
            isKeyFrameWanted = true
        }
        var missing: [Fenpo_V1_DatagramMissing] = []
        var pieces = 0
        for number in waiting.keys.sorted() where pieces < Self.mostMissing {
            // While a key frame is wanted only such a one is worth completing.
            guard let partial = waiting[number], !isKeyFrameWanted || partial.isKeyFrame,
                  waiting[number]?.asks(at: now, isNewest: number == newest) == true else {
                continue
            }
            var gaps = Fenpo_V1_DatagramMissing()
            gaps.picture = number
            gaps.index = Array(partial.gaps.prefix(Self.mostMissing - pieces))
            pieces += max(1, gaps.index.count)
            missing.append(gaps)
        }
        return missing
    }

    private mutating func expect(_ picture: UInt32, at now: UInt64) {
        guard picture > newest else {
            return
        }
        // So far behind that asking for all of it makes no sense.
        if picture - next >= Self.mostWaiting {
            waiting.removeAll()
            next = picture
            isKeyFrameWanted = true
        }
        for number in max(newest + 1, next)...picture {
            waiting[number] = Partial(since: now)
        }
        newest = picture
    }

    private mutating func ready() -> [Fenpo_V1_StreamPacket] {
        // A whole key frame makes everything before it needless.
        let key = waiting.filter { $0.value.isWhole && $0.value.isKeyFrame && (isKeyFrameWanted || $0.key > next) }.keys.max()
        if let key {
            waiting = waiting.filter { $0.key >= key }
            next = key
            isKeyFrameWanted = false
        }
        var ready: [Fenpo_V1_StreamPacket] = []
        while !isKeyFrameWanted, let partial = waiting[next], partial.isWhole {
            waiting[next] = nil
            next &+= 1
            ready += partial.packets
        }
        return ready
    }

    private struct Partial {
        let since: UInt64
        private var pieces: [Fenpo_V1_DatagramPiece?] = []
        private var have = 0
        private var asked: UInt64?
        private var wait = DatagramPictures.askAgain
        private(set) var isKeyFrame = false

        init(since: UInt64) {
            self.since = since
        }

        var isWhole: Bool {
            !pieces.isEmpty && have == pieces.count
        }

        var gaps: [UInt32] {
            pieces.indices.filter { pieces[$0] == nil }.map { UInt32($0) }
        }

        mutating func add(_ piece: Fenpo_V1_DatagramPiece) -> Bool {
            if pieces.isEmpty {
                pieces = Array(repeating: nil, count: Int(piece.count))
            }
            guard Int(piece.count) == pieces.count, pieces[Int(piece.index)] == nil else {
                return false
            }
            pieces[Int(piece.index)] = piece
            isKeyFrame = isKeyFrame || piece.keyFrame
            have += 1
            return true
        }

        /// The newest picture may still be on its way: a large one takes a moment.
        mutating func asks(at now: UInt64, isNewest: Bool) -> Bool {
            let isDue = if let asked {
                now - asked >= wait
            } else {
                now - since >= (isNewest ? DatagramPictures.askAgain : DatagramPictures.overtakes)
            }
            guard !isWhole, isDue else {
                return false
            }
            if asked != nil {
                wait = min(wait * 13 / 10, DatagramPictures.asksAtLeastEvery)
            }
            asked = now
            return true
        }

        var packets: [Fenpo_V1_StreamPacket] {
            guard let first = pieces.first ?? nil else {
                return []
            }
            var data = Data()
            for piece in pieces {
                data.append(piece?.data ?? Data())
            }
            var picture = Fenpo_V1_StreamPacket()
            picture.track = .video
            picture.ptsUs = first.ptsUs
            var config = picture
            let length = first.keyFrame ? min(Int(first.configLength), data.count) : 0
            picture.keyFrame = first.keyFrame
            picture.data = Data(data.dropFirst(length))
            guard length > 0 else {
                return [picture]
            }
            config.codecConfig = true
            config.data = Data(data.prefix(length))
            return [config, picture]
        }
    }
}
