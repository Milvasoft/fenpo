import FenpoCore
import Testing

struct CameraPictureTests {
    func picture(limit: Int = 2160) -> CameraPicture {
        var picture = CameraPicture()
        picture.cameraLimit = limit
        return picture
    }

    @Test
    func startsWithWhatThePCAsksFor() {
        func height(lines: UInt32, width: UInt32) -> Int {
            var picture = picture()
            picture.start(lines: lines, width: width)
            return picture.height
        }
        #expect(height(lines: 0, width: 0) == 1080)
        #expect(height(lines: 0, width: 1280) == 720)
        #expect(height(lines: 0, width: 1920) == 1080)
        #expect(height(lines: 0, width: 3840) == 2160)
        #expect(height(lines: 2160, width: 1920) == 2160)
        #expect(height(lines: 1080, width: 3840) == 1080)
    }

    @Test
    func widthFitsTheHeight() {
        var picture = picture()
        #expect(picture.width == 1920)
        picture.ask(for: 2160)
        #expect(picture.width == 3840)
        picture.ask(for: 720)
        #expect(picture.width == 1280)
    }

    @Test
    func aCameraWithout4KSends1080AndTheOtherOne4KAgain() {
        var picture = picture()
        picture.ask(for: 2160)
        picture.cameraLimit = 1080
        #expect(picture.height == 1080)
        #expect(picture.problem == .camera)
        picture.cameraLimit = 2160
        #expect(picture.height == 2160)
        #expect(picture.problem == nil)
    }

    @Test
    func heatEnds4KUntilSomeoneAsksAgain() {
        var picture = picture()
        picture.ask(for: 2160)
        picture.isHot = true
        #expect(picture.height == 1080)
        #expect(picture.problem == .heat)
        picture.isHot = false
        #expect(picture.height == 1080)
        picture.ask(for: 2160)
        #expect(picture.height == 2160)
        #expect(picture.problem == nil)
    }

    @Test
    func aHotIPhoneRefuses4K() {
        var picture = picture()
        picture.isHot = true
        #expect(picture.problem == nil)
        picture.ask(for: 2160)
        #expect(picture.height == 1080)
        #expect(picture.problem == .heat)
        picture.ask(for: 1080)
        #expect(picture.problem == nil)
    }

    @Test
    func anEncoderThatFailedIsNotTriedAgain() {
        var picture = picture()
        picture.ask(for: 2160)
        picture.encoderFailed()
        #expect(picture.height == 1080)
        #expect(picture.limit == 1080)
        picture.ask(for: 2160)
        #expect(picture.height == 1080)
        #expect(picture.problem == .encoder)
    }
}

struct CameraRateTests {
    @Test
    func aimsAtTheRateOfTheSize() {
        #expect(CameraRate(height: 2160).kbps == 25_000)
        #expect(CameraRate(height: 1080).kbps == 6_000)
        #expect(CameraRate(height: 720).kbps == 3_500)
        #expect(CameraRate(height: 1080, asked: 12_000, askedHeight: 1080).kbps == 8_000)
        #expect(CameraRate(height: 1080, asked: 4_000, askedHeight: 1080).kbps == 4_000)
        // Asked for 4K, but 1080 is sent.
        #expect(CameraRate(height: 1080, asked: 25_000, askedHeight: 2160).kbps == 6_000)
    }

    @Test
    func goesDownToTheFloorWhenTheConnectionIsBehind() {
        var rate = CameraRate(height: 2160)
        let isLower = rate.look(dropped: 4)
        #expect(isLower)
        #expect(rate.kbps == 18_750)
        for dropped in 2...10 {
            _ = rate.look(dropped: dropped * 10)
        }
        #expect(rate.kbps == 10_000)
    }

    @Test
    func singleFramesDoNotMatter() {
        var rate = CameraRate(height: 2160)
        let changes = [1, 3, 6, 6].map { rate.look(dropped: $0) }
        #expect(changes == [false, false, false, false])
    }

    @Test
    func comesBackSlowly() {
        var rate = CameraRate(height: 2160)
        _ = rate.look(dropped: 20)
        let changes = (0..<5).map { _ in rate.look(dropped: 20) }
        #expect(changes == [false, false, false, false, true])
        #expect(rate.kbps == 23_437)
        for _ in 0..<10 {
            _ = rate.look(dropped: 20)
        }
        #expect(rate.kbps == 25_000)
    }

    @Test
    func aNewConnectionCountsFromZero() {
        var rate = CameraRate(height: 1080)
        _ = rate.look(dropped: 100)
        let isLower = rate.look(dropped: 1)
        #expect(!isLower)
    }

    @Test
    func aHotIPhoneSendsHalf() {
        var rate = CameraRate(height: 1080)
        rate.setHot(true)
        #expect(rate.kbps == 3_000)
        for _ in 0..<10 {
            _ = rate.look(dropped: 0)
        }
        #expect(rate.kbps == 3_000)
        rate.setHot(false)
        #expect(rate.kbps == 6_000)
    }
}
