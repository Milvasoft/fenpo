import FenpoCore
import Testing

struct AnnexBTests {
    @Test
    func rewritesLengthPrefixesAsStartCodes() {
        let avcc: [UInt8] = [0, 0, 0, 2, 0x65, 0xAA, 0, 0, 0, 3, 0x41, 0xBB, 0xCC]
        #expect(AnnexB.from(avcc: avcc) == [0, 0, 0, 1, 0x65, 0xAA, 0, 0, 0, 1, 0x41, 0xBB, 0xCC])
    }

    @Test
    func supportsShortPrefixesAndStopsAtTruncation() {
        #expect(AnnexB.from(avcc: [0, 1, 0x67], lengthSize: 2) == [0, 0, 0, 1, 0x67])
        #expect(AnnexB.from(avcc: [0, 0, 0, 9, 0x65]) == [])
        #expect(AnnexB.from(avcc: [1, 2, 3], lengthSize: 3) == [])
    }
}

struct MediaPacketQueueTests {
    typealias Queue = MediaPacketQueue<String>

    func video(_ name: String, key: Bool = false, config: Bool = false) -> Queue.Entry {
        Queue.Entry(packet: name, isVideo: true, isKeyFrame: key, isCodecConfig: config)
    }

    func audio(_ name: String) -> Queue.Entry {
        Queue.Entry(packet: name, isVideo: false, isKeyFrame: false, isCodecConfig: false)
    }

    @Test
    func keepsOrderWhenTheConnectionKeepsUp() {
        var queue = Queue()
        for entry in [video("c", key: true, config: true), video("k", key: true), video("p1"), audio("a1")] {
            queue.push(entry)
        }
        var out: [String] = []
        while let next = queue.pop() {
            out.append(next)
        }
        #expect(out == ["c", "k", "p1", "a1"])
    }

    @Test
    func aKeyFrameReplacesWaitingVideoButKeepsAudioAndConfig() {
        var queue = Queue()
        queue.push(video("p1"))
        queue.push(audio("a1"))
        queue.push(video("p2"))
        queue.push(video("c", key: true, config: true))
        queue.push(video("k", key: true))
        var out: [String] = []
        while let next = queue.pop() {
            out.append(next)
        }
        #expect(out == ["a1", "c", "k"])
        #expect(queue.droppedVideoFrames == 2)
    }

    @Test
    func dropsTheOldestOrdinaryFramesBeyondTheLimit() {
        var queue = Queue(maxVideoFrames: 2)
        queue.push(video("k", key: true))
        for index in 1...4 {
            queue.push(video("p\(index)"))
        }
        var out: [String] = []
        while let next = queue.pop() {
            out.append(next)
        }
        #expect(out == ["k", "p3", "p4"])
        #expect(queue.droppedVideoFrames == 2)
    }

    @Test
    func aConnectionThatTakesOverStartsWithAKeyFrame() {
        var queue = Queue(startsWithKeyFrame: true)
        for entry in [video("p1"), audio("a1"), video("c", key: true, config: true), video("p2"), video("k", key: true), video("p3")] {
            queue.push(entry)
        }
        var out: [String] = []
        while let next = queue.pop() {
            out.append(next)
        }
        #expect(out == ["a1", "c", "k", "p3"])
        // The connection is not behind, it only begins.
        #expect(queue.droppedVideoFrames == 0)
    }
}

struct FrameCropTests {
    @Test
    func portraitLosesTopAndBottom() {
        let crop = FrameCrop.centered(width: 1080, height: 1920, targetWidth: 1920, targetHeight: 1080)
        #expect(crop.x == 0)
        #expect(crop.width == 1080)
        #expect(abs(crop.height - 607.5) < 0.001)
        #expect(abs(crop.y - 656.25) < 0.001)
    }

    @Test
    func matchingLandscapeIsKept() {
        #expect(FrameCrop.centered(width: 1920, height: 1080, targetWidth: 1920, targetHeight: 1080) == .init(x: 0, y: 0, width: 1920, height: 1080))
    }

    @Test
    func widerFrameLosesItsSides() {
        let crop = FrameCrop.centered(width: 2000, height: 1000, targetWidth: 1600, targetHeight: 1000)
        #expect(crop == .init(x: 200, y: 0, width: 1600, height: 1000))
    }
}

struct FramePacerTests {
    /// Frames accepted in one second of a source.
    func accepted(times: [Double], fps: Double = 30) -> Int {
        var pacer = FramePacer(fps: fps)
        return times.filter { pacer.accept($0) }.count
    }

    @Test
    func halvesSixtyToThirty() {
        let times = (0..<60).map { Double($0) / 60 }
        #expect(accepted(times: times) == 30)
    }

    @Test
    func keepsThirtyFromAJitteryFortyFive() {
        // 45 frames a second, each up to 4 ms off.
        let times = (0..<45).map { Double($0) / 45 + ($0.isMultiple(of: 2) ? 0.004 : -0.004) }
        let count = accepted(times: times)
        #expect(count >= 29 && count <= 31)
    }

    @Test
    func passesASlowerSourceWhole() {
        let times = (0..<20).map { Double($0) / 20 }
        #expect(accepted(times: times) == 20)
    }

    @Test
    func picksUpAfterAPause() {
        var pacer = FramePacer(fps: 30)
        let results = [0, 5, 5.01, 5.034].map { pacer.accept($0) }
        #expect(results == [true, true, false, true])
    }
}
