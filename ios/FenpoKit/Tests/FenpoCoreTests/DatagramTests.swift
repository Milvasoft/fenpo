import FenpoCore
import FenpoProtocol
import Foundation
import Testing

/// Numbers in front of the bytes, no secret.
private struct OpenSeal: DatagramSealing {
    var last: UInt8 = 0

    mutating func seal(_ plaintext: [UInt8]) throws -> [UInt8] {
        last += 1
        return [last] + plaintext
    }

    func open(_ datagram: [UInt8]) -> (number: UInt64, plaintext: [UInt8])? {
        datagram.first.map { (UInt64($0), Array(datagram.dropFirst())) }
    }
}

struct DatagramPicturesTests {
    func pieces(_ picture: UInt32, size: Int, key: Bool = false, config: UInt32 = 0) -> [Fenpo_V1_DatagramPiece] {
        let data = Data((0..<size).map { UInt8(truncatingIfNeeded: $0 &* 7 &+ Int(picture)) })
        let starts = Array(stride(from: 0, to: size, by: 1_100))
        return starts.enumerated().map { index, start in
            var piece = Fenpo_V1_DatagramPiece()
            piece.picture = picture
            piece.index = UInt32(index)
            piece.count = UInt32(starts.count)
            piece.ptsUs = UInt64(picture) * 1_000
            piece.keyFrame = key
            piece.configLength = config
            piece.data = data[start..<min(start + 1_100, size)]
            return piece
        }
    }

    func take(_ some: [Fenpo_V1_DatagramPiece], into pictures: inout DatagramPictures, at now: UInt64 = 0) -> [UInt64] {
        some.flatMap { pictures.take($0, at: now) }.filter { !$0.codecConfig }.map { $0.ptsUs / 1_000 }
    }

    @Test
    func aKeyFrameComesWithItsParameterSets() {
        var pictures = DatagramPictures()
        let shown = pieces(1, size: 5_000, key: true, config: 30).reversed().flatMap { pictures.take($0, at: 0) }
        #expect(shown.map(\.data.count) == [30, 4_970])
        #expect(shown.first?.codecConfig == true)
        #expect(shown.last?.keyFrame == true)
        #expect(shown.reduce(Data()) { $0 + $1.data } == pieces(1, size: 5_000).reduce(Data()) { $0 + $1.data })
    }

    @Test
    func whatIsMissingIsAskedForAndThenShownInOrder() {
        var pictures = DatagramPictures()
        #expect(take(pieces(1, size: 3_000, key: true), into: &pictures) == [1])
        let second = pieces(2, size: 5_000)
        #expect(take([second[0], second[3], second[4]], into: &pictures).isEmpty)
        #expect(take(pieces(3, size: 100), into: &pictures).isEmpty)
        #expect(pictures.missing(at: 1).isEmpty)
        let missing = pictures.missing(at: 5)
        #expect(missing.map(\.picture) == [2])
        #expect(missing.map(\.index) == [[1, 2]])
        #expect(pictures.missing(at: 10).isEmpty)
        #expect(pictures.missing(at: 30).count == 1)
        #expect(take([second[2], second[2], second[1]], into: &pictures, at: 31) == [2, 3])
        #expect(!pictures.isKeyFrameWanted)
    }

    @Test
    func aLostLastPictureIsNoticed() {
        var pictures = DatagramPictures()
        _ = take(pieces(1, size: 100, key: true), into: &pictures)
        pictures.heard(2, at: 10)
        #expect(pictures.missing(at: 30).map(\.picture) == [2])
        #expect(pictures.missing(at: 31).isEmpty)
    }

    @Test
    func givesUpAndGoesOnWithAKeyFrame() {
        var pictures = DatagramPictures()
        _ = take(pieces(1, size: 100, key: true), into: &pictures)
        _ = take(pieces(3, size: 100), into: &pictures)
        _ = pictures.missing(at: 300)
        #expect(pictures.isKeyFrameWanted)
        #expect(take(pieces(4, size: 100), into: &pictures).isEmpty)
        #expect(take(pieces(5, size: 3_000, key: true) + pieces(2, size: 100) + pieces(6, size: 100), into: &pictures) == [5, 6])
        #expect(!pictures.isKeyFrameWanted)
    }

    @Test
    func nonsenseIsLeftOut() {
        var pictures = DatagramPictures()
        for change in [{ $0.picture = 0 }, { $0.index = 3 }, { $0.count = 0 }, { $0.count = 1_000_000 }, { $0.data = Data() }] as [(inout Fenpo_V1_DatagramPiece) -> Void] {
            var piece = pieces(1, size: 100)[0]
            change(&piece)
            #expect(pictures.take(piece, at: 0).isEmpty)
        }
        pictures.heard(.max, at: 0)
        #expect(pictures.isKeyFrameWanted)
        #expect(take(pieces(.max, size: 100, key: true), into: &pictures).count == 1)
    }

    @Test
    func aProbeIsAnsweredAtOnceAndNothingWithoutOne() throws {
        var receiver = DatagramReceiver(seal: OpenSeal())
        #expect(receiver.report(at: 100) == nil)
        var message = Fenpo_V1_MediaDatagram()
        message.probe.sentMs = 7
        var pc = OpenSeal()
        let datagram = try pc.seal(message.serializedBytes())
        #expect(receiver.take(datagram, at: 500).isNewest)
        #expect(!receiver.take(datagram, at: 501).isNewest)
        let answer = receiver.report(at: 501)
        let bytes = try #require(answer)
        let report = try Fenpo_V1_MediaDatagram(serializedBytes: Array(bytes.dropFirst())).report
        #expect(report.sentMs == 7)
        #expect(report.arrivedMs == 500)
        #expect(report.highest == 1)
        #expect(report.received == 2)
        #expect(receiver.report(at: 900) == nil)
        #expect(!receiver.take([], at: 901).isNewest)
        #expect(!receiver.take([9, 1, 2, 3], at: 901).isNewest)
    }

    @Test
    func picturesOfTheOldWayComeTooLate() {
        var newest = NewestFirst()
        func lets(_ time: UInt64, config: Bool = false, key: Bool = false, track: Fenpo_V1_StreamTrack = .video) -> Bool {
            var packet = Fenpo_V1_StreamPacket()
            packet.track = track
            packet.ptsUs = time
            packet.codecConfig = config
            packet.keyFrame = key
            return newest.lets(packet)
        }
        #expect(lets(1, config: true))
        #expect(lets(1, key: true))
        #expect(lets(2))
        #expect(lets(5, config: true))
        #expect(lets(5, key: true))
        #expect(!lets(3))
        #expect(!lets(5))
        #expect(lets(6))
        #expect(lets(1, track: .audio))
    }
}
