import FenpoCore
import FenpoProtocol
#if canImport(CoreGraphics)
import CoreGraphics
#endif
import Foundation
import Testing

struct AnnexBUnitsTests {
    func units(_ bytes: [UInt8]) -> [[UInt8]] {
        AnnexB.units(in: bytes).map { Array(bytes[$0]) }
    }

    @Test
    func findsUnitsAfterShortAndLongStartCodes() {
        #expect(units([0, 0, 0, 1, 0x67, 1, 2, 0, 0, 1, 0x68, 3, 0, 0, 0, 1, 0x65, 4]) == [[0x67, 1, 2], [0x68, 3], [0x65, 4]])
    }

    @Test
    func zerosInsideStayAndZerosBehindGo() {
        #expect(units([0, 0, 1, 0x41, 0, 0, 3, 1, 0, 0, 0, 0, 1, 0x41, 9, 0, 0]) == [[0x41, 0, 0, 3, 1], [0x41, 9]])
    }

    @Test
    func brokenDataGivesNothingOrLess() {
        #expect(units([]).isEmpty)
        #expect(units([0, 0]).isEmpty)
        #expect(units([1, 2, 3, 4, 5]).isEmpty)
        #expect(units([0, 0, 1]).isEmpty)
        #expect(units([0, 0, 1, 0, 0, 1, 0, 0, 1]).isEmpty)
        #expect(units([0, 0, 1, 7]) == [[7]])
        let many = [[UInt8]](repeating: [0, 0, 1, 7], count: 10_000).flatMap(\.self)
        #expect(AnnexB.units(in: many).count == AnnexB.maxUnits)
    }

    @Test
    func goesBackToWhatTheEncoderGave() {
        let avcc: [UInt8] = [0, 0, 0, 2, 0x65, 9, 0, 0, 0, 3, 0x41, 0, 8]
        #expect(units(AnnexB.from(avcc: avcc)) == [[0x65, 9], [0x41, 0, 8]])
    }
}

struct H264AssemblerTests {
    static let code: [UInt8] = [0, 0, 0, 1]
    static let sps: [UInt8] = [0x67, 0x42, 1, 2]
    static let pps: [UInt8] = [0x68, 0xCE, 3]

    func packet(_ units: [UInt8]..., config: Bool = false, key: Bool = false, track: Fenpo_V1_StreamTrack = .video) -> Fenpo_V1_StreamPacket {
        var packet = Fenpo_V1_StreamPacket()
        packet.track = track
        packet.codecConfig = config
        packet.keyFrame = key
        packet.data = Data(units.flatMap { Self.code + $0 })
        return packet
    }

    @Test
    func startsWithTheFirstKeyFrame() {
        var assembler = H264Assembler()
        #expect(assembler.take(packet([0x41, 1])).isEmpty)
        #expect(assembler.needsKeyFrame)
        #expect(assembler.take(packet(Self.sps, Self.pps, config: true)).isEmpty)
        #expect(assembler.take(packet([0x65, 5, 6], key: true)) == [
            .format(sps: Self.sps, pps: Self.pps),
            .picture([0, 0, 0, 3, 0x65, 5, 6], isKeyFrame: true),
        ])
        #expect(!assembler.needsKeyFrame)
        #expect(assembler.take(packet([0x41, 7])) == [.picture([0, 0, 0, 2, 0x41, 7], isKeyFrame: false)])
        // The same parameter sets before the next key frame are no new format.
        #expect(assembler.take(packet(Self.sps, Self.pps, config: true)).isEmpty)
        #expect(assembler.take(packet([0x65, 8], key: true)) == [.picture([0, 0, 0, 2, 0x65, 8], isKeyFrame: true)])
    }

    @Test
    func takesEverythingInOnePacketAndDropsDelimiters() {
        var assembler = H264Assembler()
        #expect(assembler.take(packet([0x09, 0xF0], Self.sps, Self.pps, [0x06, 1], [0x65, 1], [0x65, 2], key: true)) == [
            .format(sps: Self.sps, pps: Self.pps),
            .picture([0, 0, 0, 2, 0x65, 1, 0, 0, 0, 2, 0x65, 2], isKeyFrame: true),
        ])
    }

    @Test
    func aNewSizeIsANewFormat() {
        var assembler = H264Assembler()
        _ = assembler.take(packet(Self.sps, Self.pps, [0x65, 1], key: true))
        let other: [UInt8] = [0x67, 0x42, 9]
        #expect(assembler.take(packet(other, Self.pps, [0x65, 2], key: true)).first == .format(sps: other, pps: Self.pps))
    }

    @Test
    func afterAFaultItWaitsAgain() {
        var assembler = H264Assembler()
        _ = assembler.take(packet(Self.sps, Self.pps, [0x65, 1], key: true))
        assembler.startOver()
        #expect(assembler.needsKeyFrame)
        #expect(assembler.take(packet([0x41, 7])).isEmpty)
        // The parameter sets are known, also when the PC does not repeat them.
        #expect(assembler.take(packet([0x65, 2], key: true)).count == 2)
    }

    @Test
    func soundAndNonsenseAreIgnored() {
        var assembler = H264Assembler()
        _ = assembler.take(packet(Self.sps, Self.pps, [0x65, 1], key: true))
        #expect(assembler.take(packet([0x65, 1], track: .audio)).isEmpty)
        var broken = Fenpo_V1_StreamPacket()
        broken.track = .video
        broken.data = Data([1, 2, 3])
        #expect(assembler.take(broken).isEmpty)
        let huge = [0x67] + [UInt8](repeating: 1, count: 5_000)
        #expect(assembler.take(packet(huge, [0x65, 1], key: true)).count == 1)
    }
}

struct PcScreenSessionTests {
    func status(_ state: Fenpo_V1_PcScreenState, id: String = "", monitor: UInt32 = 1, monitors: Int = 0) -> Fenpo_V1_PcScreenStatus {
        var status = Fenpo_V1_PcScreenStatus()
        status.state = state
        status.streamID = id
        status.monitor = monitor
        status.monitors = (0..<monitors).map { index in
            var monitor = Fenpo_V1_PcMonitor()
            monitor.number = UInt32(index + 1)
            monitor.name = "Monitor \(index + 1)"
            monitor.primary = index == 0
            return monitor
        }
        return status
    }

    @Test
    func showsUntilTheUserCloses() {
        var session = PcScreenSession()
        #expect(session.pcSaid(status(.streaming, id: "a")).isEmpty)
        #expect(session.begin(isConnected: true) == [.start(0)])
        #expect(session.begin(isConnected: true).isEmpty)
        #expect(session.pcSaid(status(.streaming, id: "a", monitor: 2, monitors: 2)) == [.open("a")])
        #expect(session.monitor == 2)
        #expect(session.monitors.map(\.id) == [1, 2])
        session.opened("a")
        #expect(session.phase == .showing)
        #expect(session.end() == [.close, .stop])
        #expect(session.phase == .off)
        #expect(session.end().isEmpty)
    }

    @Test
    func thePCsUserIsAskedFirst() {
        var session = PcScreenSession()
        _ = session.begin(isConnected: true)
        #expect(session.pcSaid(status(.asking)).isEmpty)
        #expect(session.phase == .waitingForUser)
        #expect(session.begin(isConnected: true).isEmpty)
        #expect(session.pcSaid(status(.streaming, id: "a", monitors: 1)) == [.open("a")])

        session = PcScreenSession()
        _ = session.begin(isConnected: true)
        _ = session.pcSaid(status(.asking))
        #expect(session.pcSaid(status(.notAllowed)).isEmpty)
        #expect(session.phase == .ended(.notAllowed))

        // Closing takes the question back; nobody at the PC is a no.
        _ = session.begin(isConnected: true)
        _ = session.pcSaid(status(.asking))
        #expect(session.unanswered() == [.stop])
        #expect(session.phase == .ended(.notAllowed))
        _ = session.begin(isConnected: true)
        _ = session.pcSaid(status(.asking))
        #expect(session.end() == [.close, .stop])
    }

    @Test
    func aPCThatCannotBeAskedIsNotAsked() {
        var session = PcScreenSession()
        session.isOffered = false
        #expect(session.begin(isConnected: true).isEmpty)
        #expect(session.phase == .ended(.notOffered))
        session.isOffered = true
        #expect(session.begin(isConnected: true) == [.start(0)])
    }

    @Test
    func anotherMonitorReplacesThePicture() {
        var session = PcScreenSession()
        _ = session.begin(isConnected: true)
        _ = session.pcSaid(status(.streaming, id: "a", monitors: 2))
        session.opened("a")
        #expect(session.choose(1).isEmpty)
        #expect(session.choose(9).isEmpty)
        #expect(session.choose(2) == [.start(2)])
        // The PC ends the old picture on the way; that is not the end of the new one.
        #expect(session.pcSaid(status(.stopped)).isEmpty)
        #expect(session.pcSaid(status(.streaming, id: "b", monitor: 2, monitors: 2)) == [.close, .open("b")])
        #expect(session.closed("a", isFault: true).isEmpty)
        session.opened("b")
        #expect(session.phase == .showing)

        _ = session.choose(1)
        #expect(session.closed("b", isFault: false) == [.close])
        #expect(session.phase == .asking)
        #expect(session.pcSaid(status(.streaming, id: "c", monitor: 1, monitors: 2)) == [.open("c")])
    }

    @Test(arguments: [
        (.locked, .locked),
        (.notAllowed, .notAllowed),
        (.failed, .failed),
    ] as [(Fenpo_V1_PcScreenState, PcScreenSession.End)])
    func aRefusalHasAReasonAndCanBeTriedAgain(state: Fenpo_V1_PcScreenState, end: PcScreenSession.End) {
        var session = PcScreenSession()
        _ = session.begin(isConnected: true)
        #expect(session.pcSaid(status(state)).isEmpty)
        #expect(session.phase == .ended(end))
        #expect(session.begin(isConnected: true) == [.start(0)])
        _ = session.pcSaid(status(.streaming, id: "a", monitors: 1))
        session.opened("a")
        #expect(session.pcSaid(status(state)) == [.close])
        #expect(session.phase == .ended(end))
    }

    @Test
    func theReasonMayComeAfterTheConnectionClosed() {
        var session = PcScreenSession()
        _ = session.begin(isConnected: true)
        _ = session.pcSaid(status(.streaming, id: "a", monitors: 1))
        session.opened("a")
        #expect(session.closed("a", isFault: false) == [.close])
        #expect(session.phase == .ended(.stopped))
        _ = session.pcSaid(status(.locked))
        #expect(session.phase == .ended(.locked))
    }

    @Test
    func goesOnAfterALostConnectionAndTheBackground() {
        var session = PcScreenSession()
        #expect(session.disconnected().isEmpty)
        #expect(session.connected().isEmpty)
        #expect(session.begin(isConnected: false).isEmpty)
        #expect(session.phase == .ended(.notConnected))
        #expect(session.connected() == [.start(0)])
        _ = session.pcSaid(status(.streaming, id: "a", monitor: 2, monitors: 2))
        #expect(session.disconnected() == [.close])
        #expect(session.connected() == [.start(2)])
        _ = session.pcSaid(status(.streaming, id: "b", monitor: 2, monitors: 2))

        #expect(session.leave() == [.close, .stop])
        #expect(session.leave().isEmpty)
        #expect(session.pcSaid(status(.stopped)).isEmpty)
        #expect(session.connected().isEmpty)
        #expect(session.comeBack(isConnected: true) == [.start(2)])
        #expect(session.unanswered() == [.stop])
        #expect(session.phase == .ended(.noAnswer))
        #expect(session.comeBack(isConnected: true).isEmpty)
    }

    func size(_ width: CGFloat = 402, _ height: CGFloat = 874) throws -> ExtraScreenSize {
        try #require(ExtraScreenSize(area: CGSize(width: width, height: height), scale: 3))
    }

    func extra(_ id: String, monitor: UInt32 = 3, monitors: Int = 3) -> Fenpo_V1_PcScreenStatus {
        var status = status(.streaming, id: id, monitor: monitor, monitors: monitors)
        status.extra = true
        return status
    }

    @Test
    func aSecondScreenTurnsWithThePhone() throws {
        var session = PcScreenSession()
        let upright = try size()
        let lying = try size(874, 402)
        #expect(session.turned(to: upright).isEmpty)
        #expect(session.show(extra: upright, isConnected: true) == [.startExtra(upright)])
        #expect(session.isExtra)
        #expect(session.pcSaid(extra("a")) == [.open("a")])
        session.opened("a")
        #expect(session.isExtra)
        #expect(session.turned(to: upright).isEmpty)
        #expect(session.turned(to: lying) == [.startExtra(lying)])
        #expect(session.pcSaid(status(.stopped)).isEmpty)
        #expect(session.pcSaid(extra("b")) == [.close, .open("b")])
        session.opened("b")
        #expect(session.disconnected() == [.close])
        #expect(session.connected() == [.startExtra(lying)])
    }

    @Test
    func goesToTheSecondScreenAndBackToTheMonitorBefore() throws {
        var session = PcScreenSession()
        let size = try size()
        #expect(session.show(extra: nil, isConnected: true) == [.start(0)])
        _ = session.pcSaid(status(.streaming, id: "a", monitor: 2, monitors: 2))
        session.opened("a")
        #expect(session.show(extra: nil, isConnected: true).isEmpty)
        #expect(session.show(extra: size, isConnected: true) == [.startExtra(size)])
        _ = session.pcSaid(extra("b"))
        session.opened("b")
        // The added screen is not one of the monitors to pick.
        #expect(session.monitors.count == 2)
        #expect(session.monitor == 2)
        #expect(session.show(extra: nil, isConnected: true) == [.start(2)])
        #expect(!session.isExtra)
    }

    @Test
    func withoutASecondScreenTheNormalViewIsLeft() throws {
        var session = PcScreenSession()
        let size = try size()
        _ = session.show(extra: size, isConnected: true)
        #expect(session.pcSaid(status(.failed)).isEmpty)
        #expect(session.phase == .ended(.noExtraScreen))
        #expect(session.isExtra)
        #expect(session.turned(to: try self.size(874, 402)).isEmpty)
        #expect(session.phase == .ended(.noExtraScreen))
        #expect(session.show(extra: nil, isConnected: true) == [.start(0)])
        _ = session.pcSaid(status(.failed))
        #expect(session.phase == .ended(.failed))
        #expect(session.show(extra: size, isConnected: false).isEmpty)
        #expect(session.phase == .ended(.notConnected))
        #expect(session.connected() == [.startExtra(size)])
    }

    @Test
    func aPCThatSendsItsOwnScreenInsteadIsShownAsThat() throws {
        var session = PcScreenSession()
        let size = try size()
        _ = session.show(extra: size, isConnected: true)
        _ = session.pcSaid(status(.streaming, id: "a", monitors: 1))
        #expect(!session.isExtra)
        // Asking for it again is possible.
        #expect(session.show(extra: size, isConnected: true) == [.startExtra(size)])
    }

    @Test
    func theSecondScreenHasThePhonesShape() throws {
        let pro = try size()
        #expect(pro.height == 1_920)
        #expect(pro.width == 884)
        let se = try #require(ExtraScreenSize(area: CGSize(width: 667, height: 375), scale: 2))
        #expect(se.width == 1_334)
        #expect(se.height == 750)
        let thin = try #require(ExtraScreenSize(area: CGSize(width: 10_000, height: 1), scale: 3))
        #expect(thin.width == 1_920)
        #expect(thin.height == 320)
        #expect(ExtraScreenSize(area: .zero, scale: 3) == nil)
        #expect(ExtraScreenSize(area: CGSize(width: CGFloat.nan, height: 5), scale: 3) == nil)
        #expect(ExtraScreenSize(area: CGSize(width: 5, height: 5), scale: .infinity) == nil)
    }

    @Test
    func thePCsListIsCheckedAndLimited() {
        var monitors = status(.streaming, monitors: 100).monitors
        #expect(PCMonitor.list(from: monitors).count == PCMonitor.maxCount)
        monitors[0].number = 0
        monitors[1].name = String(repeating: "x", count: 900)
        monitors[2].number = 2
        let list = PCMonitor.list(from: monitors)
        #expect(list.first?.id == 2)
        #expect(list.first?.name.count == PCName.maxLength)
        #expect(list.filter { $0.id == 2 }.count == 1)
    }
}

struct ScreenViewportTests {
    func viewport(area: CGSize = CGSize(width: 400, height: 800)) -> ScreenViewport {
        var viewport = ScreenViewport()
        viewport.resize(picture: CGSize(width: 1920, height: 1080), area: area)
        return viewport
    }

    @Test
    func theWholeScreenFitsInTheMiddle() {
        let viewport = viewport()
        #expect(viewport.frame == CGRect(x: 0, y: 287.5, width: 400, height: 225))
        #expect(viewport.place(at: CGPoint(x: 200, y: 400)) == CGPoint(x: 0.5, y: 0.5))
        #expect(viewport.place(at: CGPoint(x: 0, y: 287.5)) == .zero)
        // Next to the edge means the edge, further away nothing.
        #expect(viewport.place(at: CGPoint(x: 100, y: 520)) == CGPoint(x: 0.25, y: 1))
        #expect(viewport.place(at: CGPoint(x: 100, y: 600)) == nil)
    }

    @Test
    func whatIsUnderTheFingersStaysThere() throws {
        var viewport = viewport()
        let fingers = CGPoint(x: 100, y: 400)
        let before = try #require(viewport.place(at: fingers))
        viewport.pinch(by: 4, around: fingers)
        let after = try #require(viewport.place(at: fingers))
        #expect(viewport.zoom == 4)
        #expect(abs(before.x - after.x) < 0.001)
        #expect(abs(before.y - after.y) < 0.001)
    }

    @Test
    func neverLeavesTheAreaAndNeverShrinksBelowTheWhole() {
        var viewport = viewport()
        viewport.pan(dx: 500, dy: 500)
        #expect(viewport.offset == .zero)
        viewport.pinch(by: 100, around: CGPoint(x: 200, y: 400))
        #expect(viewport.zoom == ScreenViewport.maxZoom)
        viewport.pan(dx: 100_000, dy: -100_000)
        #expect(viewport.frame.minX == 0)
        #expect(abs(viewport.frame.maxY - 800) < 0.001)
        viewport.pinch(by: 0.0001, around: .zero)
        #expect(viewport.zoom == 1)
        #expect(viewport.offset == .zero)
        viewport.pinch(by: .nan, around: .zero)
        viewport.pan(dx: .infinity, dy: 0)
        #expect(viewport.zoom == 1)
        #expect(viewport.offset == .zero)
    }

    @Test
    func aPictureMadeForTheAreaLeavesNoBars() {
        var viewport = ScreenViewport()
        let area = CGSize(width: 874, height: 402)
        // 2.17 to 1 is wanted, the PC has 2.22 to 1.
        viewport.resize(picture: CGSize(width: 1_600, height: 720), area: area, fills: true)
        #expect(viewport.frame == CGRect(origin: .zero, size: area))
        #expect(viewport.place(at: CGPoint(x: 437, y: 201)) == CGPoint(x: 0.5, y: 0.5))
        // Another shape, as while the iPhone turns or with the keyboard, is not drawn out.
        viewport.resize(picture: CGSize(width: 1_600, height: 720), area: CGSize(width: 402, height: 874), fills: true)
        #expect(abs(viewport.frame.width - 402) < 0.001)
        #expect(viewport.frame.height < 200)
        viewport.resize(picture: CGSize(width: 1_600, height: 720), area: area)
        #expect(viewport.frame.height < 402)
    }

    @Test
    func turningKeepsTheEnlargement() {
        var viewport = viewport()
        viewport.pinch(by: 3, around: CGPoint(x: 200, y: 400))
        viewport.resize(picture: CGSize(width: 1920, height: 1080), area: CGSize(width: 800, height: 400))
        #expect(viewport.zoom == 3)
        viewport.resize(picture: CGSize(width: 1080, height: 1920), area: CGSize(width: 800, height: 400))
        #expect(viewport.zoom == 1)
        viewport.toggleZoom(at: CGPoint(x: 400, y: 200))
        #expect(viewport.zoom == 2.5)
        viewport.toggleZoom(at: CGPoint(x: 400, y: 200))
        #expect(viewport.zoom == 1)
    }

    @Test
    func nothingToShowHasNoPlaces() {
        #expect(ScreenViewport().place(at: .zero) == nil)
    }

    @Test
    func twoQuickTapsAreADoubleClickAtOnePlace() {
        var taps = TapPlaces()
        let first = CGPoint(x: 10, y: 10)
        let near = CGPoint(x: 20, y: 4)
        #expect(taps.place(for: first, at: 1) == first)
        #expect(taps.place(for: near, at: 1.3) == first)
        // A third one begins anew.
        #expect(taps.place(for: near, at: 1.5) == near)
        #expect(taps.place(for: first, at: 9) == first)
        #expect(taps.place(for: CGPoint(x: 100, y: 10), at: 9.1) == CGPoint(x: 100, y: 10))
    }

    @Test
    func twoFingersScrollOrEnlargeButNotBoth() {
        var fingers = TwoFingerGesture()
        fingers.moved(scale: 1.02, way: 5)
        #expect(fingers.kind == .undecided)
        fingers.moved(scale: 1.03, way: 15)
        #expect(fingers.kind == .scroll)
        fingers.moved(scale: 2, way: 90)
        #expect(fingers.kind == .scroll)

        fingers = TwoFingerGesture()
        fingers.moved(scale: 0.9, way: 40)
        #expect(fingers.kind == .zoom)
    }

    @Test
    func onlyTheLastPlaceOfAFrameLeavesAndBeforeTheClick() {
        var coalescer = PcInputCoalescer()
        coalescer.point(x: 0.1, y: 0.1)
        coalescer.point(x: 0.2, y: 0.3)
        coalescer.scroll(dx: 0, dy: 1)
        #expect(coalescer.then(.click()) == [.point(x: 0.2, y: 0.3), .scroll(dx: 0, dy: 1), .click()])
        #expect(coalescer.flush().isEmpty)
    }

    @Test
    func aPointStaysOnTheMonitor() {
        #expect(Fenpo_V1_PcInput.point(x: 1.5, y: -1).point.x == 1)
        #expect(Fenpo_V1_PcInput.point(x: 0.5, y: -1).point.y == 0)
        #expect(Fenpo_V1_PcInput.point(x: .nan, y: 0.25).point.x == 0)
    }
}
