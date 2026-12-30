import FenpoCore
import FenpoProtocol
#if canImport(CoreGraphics)
import CoreGraphics
#endif
import Foundation
import Testing

struct PadStateTests {
    @Test
    func buttonsHaveTheBitsOfTheProtocol() {
        #expect(PadButtons.a.rawValue == 1)
        #expect(PadButtons.guide.rawValue == 16_384)
        #expect(PadButtons.all.rawValue == 0x7FFF)
        #expect(PadState(buttons: PadButtons(rawValue: .max)).buttons == .all)
    }

    @Test
    func sticksStayInTheCircle() {
        let far = PadStick(x: 3, y: 4)
        #expect(abs(far.x - 0.6) < 0.001 && abs(far.y - 0.8) < 0.001)
        #expect(PadStick(x: .nan, y: 1) == .middle)
        #expect(PadStick(x: .infinity, y: 0) == .middle)
        #expect(PadStick(x: -1, y: 0).x == -1)
    }

    @Test
    func deadZoneStartsAtZeroAndEndsAtOne() {
        #expect(PadStick(x: 0.05, y: -0.05).withoutDeadZone == .middle)
        #expect(PadStick(x: 0.11, y: 0).withoutDeadZone.x < 0.02)
        #expect(PadStick(x: 0.11, y: 0).withoutDeadZone.x > 0)
        #expect(abs(PadStick(x: 0, y: -1).withoutDeadZone.y + 1) < 0.001)
    }

    @Test
    func triggersAreLimited() {
        let state = PadState(leftTrigger: 7, rightTrigger: -1)
        #expect(state.leftTrigger == 1)
        #expect(state.rightTrigger == 0)
        #expect(PadState(leftTrigger: .nan).leftTrigger == 0)
    }

    @Test
    func joinsTwoControllers() {
        let screen = PadState(buttons: .a, left: PadStick(x: 0.2, y: 0), rightTrigger: 1)
        let real = PadState(buttons: .b, left: PadStick(x: 0, y: 0.9), leftTrigger: 0.5)
        let both = screen.joined(with: real)
        #expect(both.buttons == [.a, .b])
        #expect(both.left == PadStick(x: 0, y: 0.9))
        #expect(both.leftTrigger == 0.5)
        #expect(both.rightTrigger == 1)
    }

    @Test
    func knowsWhenSomethingGoesDown() {
        #expect(PadState(buttons: .a).pressesMore(than: PadState()))
        #expect(PadState(leftTrigger: 1).pressesMore(than: PadState()))
        #expect(!PadState().pressesMore(than: PadState(buttons: .a)))
        #expect(!PadState(left: PadStick(x: 1, y: 0)).pressesMore(than: PadState()))
        #expect(PadState(buttons: .b).pressesMore(than: PadState(buttons: .a)))
    }

    @Test
    func messageHoldsTheWholeState() {
        let message = PadState(buttons: [.start, .up], left: PadStick(x: 0.5, y: -0.5), leftTrigger: 1).message
        #expect(message.buttons == 128 | 1_024)
        #expect(message.leftX == 0.5)
        #expect(message.leftY == -0.5)
        #expect(message.rightX == 0)
        #expect(message.leftTrigger == 1)
    }
}

struct PadPacerTests {
    let start = ContinuousClock.now

    @Test
    func sendsNothingWhileNothingHappens() {
        var pacer = PadPacer()
        #expect(pacer.next(at: start) == nil)
        pacer.set(PadState())
        #expect(pacer.next(at: start + .seconds(9)) == nil)
    }

    @Test
    func newestStateWinsWithinTheLimit() {
        var pacer = PadPacer()
        pacer.set(PadState(left: PadStick(x: 0.1, y: 0)))
        #expect(pacer.next(at: start)?.left.x == 0.1)
        pacer.set(PadState(left: PadStick(x: 0.2, y: 0)))
        #expect(pacer.next(at: start + .milliseconds(2)) == nil)
        #expect(pacer.pause(at: start + .milliseconds(2)) == PadPacer.interval - .milliseconds(2))
        pacer.set(PadState(left: PadStick(x: 0.3, y: 0)))
        #expect(pacer.next(at: start + .milliseconds(9))?.left.x == 0.3)
        #expect(pacer.pause(at: start + .milliseconds(9)) == nil)
    }

    @Test
    func neverMoreThan120ASecond() {
        var pacer = PadPacer()
        var count = 0
        for step in 0..<1_000 {
            pacer.set(PadState(left: PadStick(x: Float(step) / 1_000, y: 0)))
            if pacer.next(at: start + .milliseconds(step)) != nil {
                count += 1
            }
        }
        #expect(count > 100 && count <= 120)
    }

    @Test
    func aQuickPressIsNotLost() {
        var pacer = PadPacer()
        pacer.set(PadState(buttons: .a))
        _ = pacer.next(at: start)
        pacer.set(PadState(buttons: [.a, .b], rightTrigger: 1))
        pacer.set(PadState(buttons: .a))
        let pressed = pacer.next(at: start + .milliseconds(10))
        #expect(pressed?.buttons == [.a, .b])
        #expect(pressed?.rightTrigger == 1)
        #expect(pacer.next(at: start + .milliseconds(20)) == PadState(buttons: .a))
    }

    @Test
    func repeatsWhileHeldAndEndsWithEverythingLetGo() {
        var pacer = PadPacer()
        pacer.set(PadState(buttons: .a))
        #expect(pacer.next(at: start) != nil)
        #expect(pacer.next(at: start + .milliseconds(700)) == nil)
        #expect(pacer.next(at: start + .milliseconds(900)) == PadState(buttons: .a))
        pacer.set(PadState())
        #expect(pacer.next(at: start + .seconds(1)) == PadState())
        #expect(pacer.next(at: start + .seconds(5)) == nil)
    }

    @Test
    func aNewControllerHearsWhatIsHeld() {
        var pacer = PadPacer()
        pacer.set(PadState(buttons: .x))
        _ = pacer.next(at: start)
        pacer.startOver()
        #expect(pacer.next(at: start) == PadState(buttons: .x))
        pacer.set(PadState())
        pacer.startOver()
        #expect(pacer.next(at: start) == nil)
    }
}

struct PadShakeTests {
    func shake(_ strong: Float, _ weak: Float) -> PadShake? {
        var message = Fenpo_V1_PadRumble()
        message.strong = strong
        message.weak = weak
        return PadShake(message)
    }

    @Test
    func limitsWhatThePCSays() {
        #expect(shake(0, 0) == nil)
        #expect(shake(.nan, -4) == nil)
        #expect(shake(90, 0)?.intensity == 1)
        #expect(shake(90, 0)?.sharpness == 0)
        #expect(shake(0, 1)?.sharpness == 1)
        #expect(shake(0.5, 0.5)?.sharpness == 0.5)
    }
}

struct PadLayoutTests {
    /// Safe areas of an iPhone SE, 13 mini, 16 Pro and 16 Pro Max on their side, and of the window an iPad gives.
    static let areas = [
        CGRect(x: 0, y: 0, width: 667, height: 375),
        CGRect(x: 50, y: 0, width: 712, height: 354),
        CGRect(x: 62, y: 0, width: 750, height: 381),
        CGRect(x: 62, y: 0, width: 832, height: 419),
        CGRect(x: 0, y: 0, width: 1_194, height: 810),
    ]

    @Test(arguments: areas)
    func everythingLiesInTheAreaAndNothingOnAnother(area: CGRect) {
        let layout = PadLayout(area: area)
        let parts = PadLayout.Part.allCases
        for part in parts {
            let frame = layout.frame(of: part)
            #expect(area.insetBy(dx: -0.5, dy: -0.5).contains(frame), "\(part)")
            #expect(min(frame.width, frame.height) >= 40, "\(part)")
            for other in parts where other != part {
                if part.isFace, other.isFace {
                    let to = layout.frame(of: other)
                    #expect(hypot(frame.midX - to.midX, frame.midY - to.midY) >= frame.width, "\(part) \(other)")
                } else {
                    #expect(!frame.intersects(layout.frame(of: other)), "\(part) \(other)")
                }
            }
            #expect(layout.part(at: CGPoint(x: frame.midX, y: frame.midY)) == part)
        }
        for middle in [layout.leftStick, layout.rightStick] {
            #expect(layout.part(at: middle) == nil)
            #expect(area.contains(CGRect(x: middle.x - layout.stickRadius, y: middle.y - layout.stickRadius, width: 2 * layout.stickRadius, height: 2 * layout.stickRadius)))
        }
        #expect(layout.isLeft(layout.leftStick))
        #expect(!layout.isLeft(layout.rightStick))
        #expect(layout.statusWidth > 150)
    }

    @Test
    func thumbsReachEverythingOnATablet() {
        let area = CGRect(x: 0, y: 0, width: 1_194, height: 810)
        let layout = PadLayout(area: area)
        #expect(layout.scale <= 1.35)
        #expect(layout.frame(of: .cross).maxX < 400)
        #expect(layout.rightStick.x > area.maxX - 400)
    }

    @Test
    func anEmptyAreaDoesNoHarm() {
        let layout = PadLayout(area: .zero)
        #expect(layout.scale == 0)
        #expect(layout.statusWidth == 0)
        var touches = PadTouches(layout: layout)
        touches.began(1, at: CGPoint(x: 5, y: 5), time: 0)
        touches.moved(1, to: CGPoint(x: 50, y: 5))
        #expect(!touches.state.isHeld)
    }

    @Test
    func crossHasEightDirections() {
        let layout = PadLayout(area: Self.areas[0])
        let cross = layout.frame(of: .cross)
        func directions(_ x: CGFloat, _ y: CGFloat) -> PadButtons {
            layout.directions(at: CGPoint(x: cross.midX + x, y: cross.midY + y))
        }
        #expect(directions(0, 0) == [])
        #expect(directions(40, 0) == .right)
        #expect(directions(-40, 5) == .left)
        #expect(directions(0, -40) == .up)
        #expect(directions(30, 30) == [.right, .down])
        #expect(directions(-200, -200) == [.left, .up])
    }
}

struct PadTouchesTests {
    let layout = PadLayout(area: PadLayoutTests.areas[0])

    func middle(of part: PadLayout.Part) -> CGPoint {
        let frame = layout.frame(of: part)
        return CGPoint(x: frame.midX, y: frame.midY)
    }

    @Test
    func manyFingersAtOnce() {
        var touches = PadTouches(layout: layout)
        touches.began(1, at: CGPoint(x: 100, y: 190), time: 0)
        touches.moved(1, to: CGPoint(x: 100, y: 0))
        touches.began(2, at: middle(of: .a), time: 0)
        touches.began(3, at: middle(of: .rightTrigger), time: 0)
        touches.began(4, at: middle(of: .leftShoulder), time: 0)
        #expect(touches.state.buttons == [.a, .leftShoulder])
        #expect(touches.state.rightTrigger == 1)
        #expect(abs(touches.state.left.y - 1) < 0.001)
        #expect(touches.leftStick?.middle == CGPoint(x: 100, y: 190))
        #expect(touches.leftStick.map { abs($0.knob.y - 190 + layout.stickRadius) < 0.001 } == true)
        for finger in 1...4 {
            touches.ended(finger, time: 1)
        }
        #expect(touches.state == PadState())
        #expect(touches.leftStick == nil)
    }

    @Test
    func aStickStartsWhereTheFingerLands() {
        var touches = PadTouches(layout: layout)
        let point = CGPoint(x: 400, y: 330)
        touches.began(1, at: point, time: 0)
        #expect(touches.state.right == .middle)
        touches.moved(1, to: CGPoint(x: 400 - layout.stickRadius / 2, y: 330))
        #expect(touches.state.right.x < -0.4 && touches.state.right.x > -0.5)
        #expect(touches.state.right.y == 0)
        // A second finger in the same half does not take the stick away.
        touches.began(2, at: CGPoint(x: 420, y: 340), time: 0)
        #expect(touches.rightStick?.middle == point)
        touches.ended(2, time: 0)
        #expect(touches.rightStick?.middle == point)
    }

    @Test
    func aThumbPressesTwoButtonsAndSlidesOver() {
        var touches = PadTouches(layout: layout)
        let a = middle(of: .a)
        let b = middle(of: .b)
        touches.began(1, at: CGPoint(x: (a.x + b.x) / 2, y: (a.y + b.y) / 2), time: 0)
        #expect(touches.state.buttons == [.a, .b])
        touches.moved(1, to: b)
        #expect(touches.state.buttons == .b)
        touches.moved(1, to: CGPoint(x: 10, y: 10))
        #expect(touches.state.buttons == .b)
        touches.ended(1, time: 0)
        #expect(touches.state.buttons == [])
    }

    @Test
    func aTapAndATouchPressTheStick() {
        var touches = PadTouches(layout: layout)
        let point = CGPoint(x: 100, y: 200)
        touches.began(1, at: point, time: 0)
        #expect(touches.state.buttons == [])
        touches.ended(1, time: 0.1)
        touches.began(2, at: point, time: 0.25)
        #expect(touches.state.buttons == .leftStick)
        touches.ended(2, time: 2)
        touches.began(3, at: point, time: 2.1)
        #expect(touches.state.buttons == [])
    }

    @Test
    func aPushIsNoTap() {
        var touches = PadTouches(layout: layout)
        let point = CGPoint(x: 100, y: 200)
        touches.began(1, at: point, time: 0)
        touches.moved(1, to: CGPoint(x: 150, y: 200))
        touches.ended(1, time: 0.1)
        touches.began(2, at: point, time: 0.2)
        #expect(touches.state.buttons == [])
    }

    @Test
    func anotherSizeLetsGo() {
        var touches = PadTouches(layout: layout)
        touches.began(1, at: middle(of: .y), time: 0)
        touches.change(to: layout)
        #expect(touches.state.buttons == .y)
        touches.change(to: PadLayout(area: PadLayoutTests.areas[1]))
        #expect(!touches.state.isHeld)
    }
}

struct PadSessionTests {
    func status(_ result: Fenpo_V1_PadResult, _ mode: Fenpo_V1_PadMode = .controller, isMissing: Bool = false, number: UInt32 = 0) -> Fenpo_V1_PadStatus {
        var status = Fenpo_V1_PadStatus()
        status.result = result
        status.mode = mode
        status.controllerMissing = isMissing
        status.number = number
        return status
    }

    func opened() -> PadSession {
        var session = PadSession()
        _ = session.begin(isConnected: true)
        session.pcSaid(status(.open))
        return session
    }

    @Test
    func opensAndCloses() {
        var session = PadSession()
        #expect(session.begin(isConnected: true) == [.open])
        #expect(session.begin(isConnected: true).isEmpty)
        #expect(!session.isOpen)
        session.pcSaid(status(.open, number: 2))
        #expect(session.phase == .open(.init(isController: true, player: 2)))
        #expect(session.end() == [.close])
        #expect(session.phase == .off)
        #expect(session.end().isEmpty)
    }

    @Test
    func keysAndAMissingController() {
        var session = PadSession()
        _ = session.begin(isConnected: true)
        session.pcSaid(status(.open, .keys, isMissing: true, number: 3))
        #expect(session.phase == .open(.init(isController: false, isControllerMissing: true)))
        // The driver was installed meanwhile: the PC says so and it goes on.
        session.pcSaid(status(.open, .controller, isMissing: true, number: 9))
        #expect(session.phase == .open(.init(isController: true)))
        session.pcSaid(status(.open, .UNRECOGNIZED(7)))
        #expect(session.phase == .open(.init(isController: false)))
    }

    @Test(arguments: [(Fenpo_V1_PadResult.notAllowed, PadSession.End.notAllowed), (.failed, .failed), (.closed, .closed)])
    func thePCEndsIt(result: Fenpo_V1_PadResult, end: PadSession.End) {
        var session = opened()
        session.pcSaid(status(result))
        #expect(session.phase == .ended(end))
        #expect(session.begin(isConnected: true) == [.open])
    }

    @Test
    func aLateCloseAndNonsenseChangeNothing() {
        var session = PadSession()
        session.pcSaid(status(.open))
        #expect(session.phase == .off)
        _ = session.begin(isConnected: true)
        session.pcSaid(status(.closed))
        session.pcSaid(status(.UNRECOGNIZED(12)))
        #expect(session.phase == .asking)
    }

    @Test
    func noAnswer() {
        var session = PadSession()
        _ = session.begin(isConnected: true)
        #expect(session.unanswered() == [.close])
        #expect(session.phase == .ended(.noAnswer))
        #expect(session.unanswered().isEmpty)
    }

    @Test
    func opensAgainWithTheConnection() {
        var session = opened()
        session.disconnected()
        #expect(session.phase == .ended(.notConnected))
        #expect(session.connected() == [.open])
        session.pcSaid(status(.notAllowed))
        #expect(session.connected().isEmpty)
        var closed = PadSession()
        closed.disconnected()
        #expect(closed.phase == .off)
        #expect(closed.connected().isEmpty)
    }

    @Test
    func closesInTheBackgroundAndComesBack() {
        var session = opened()
        #expect(session.leave() == [.close])
        #expect(session.leave().isEmpty)
        #expect(session.connected().isEmpty)
        session.pcSaid(status(.open))
        #expect(!session.isOpen)
        #expect(session.comeBack(isConnected: false).isEmpty)
        #expect(session.phase == .ended(.notConnected))
        #expect(session.connected() == [.open])
        #expect(session.comeBack(isConnected: true).isEmpty)
    }
}
