import FenpoCore
import FenpoProtocol
import Foundation
import Testing

struct PhotoFlickTests {
    func flick(_ vx: Double, _ vy: Double, from center: (x: Double, y: Double) = (200, 400)) -> PhotoFlick? {
        PhotoFlick(center: center, velocity: (vx, vy), screen: (400, 800), photo: (300, 400))
    }

    @Test
    func straightUpLeavesInTheMiddle() throws {
        let flick = try #require(flick(0, -1_600))
        #expect(flick.x == 0.5)
        #expect(flick.angle == 0)
        #expect(flick.speed == 2)
        // 400 to the edge and half the diagonal of 500 more.
        #expect(flick.way == (0, -650))
        #expect(abs(flick.duration - 650.0 / 1_600) < 0.000_1)
    }

    @Test
    func aSlantedThrowKeepsItsDirection() throws {
        let right = try #require(flick(400, -1_600))
        #expect(abs(right.angle - 14.036) < 0.001)
        #expect(right.x == 0.75)
        #expect(right.way.right > 0 && right.way.up < 0)
        let left = try #require(flick(-400, -1_600))
        #expect(abs(left.angle + 14.036) < 0.001)
        #expect(left.x == 0.25)
    }

    @Test
    func whatIsNoThrowSpringsBack() {
        #expect(flick(0, -500) == nil)
        #expect(flick(0, 3_000) == nil)
        #expect(flick(3_000, -100) == nil)
        #expect(flick(0, 0) == nil)
        #expect(flick(0, -.infinity) == nil)
    }

    @Test
    func staysInsideWhatTheProtocolAllows() throws {
        let fast = try #require(flick(0, -40_000))
        #expect(fast.speed == 8)
        #expect(fast.duration == 0.14)
        let flat = try #require(flick(-3_000, -600))
        #expect(flat.x == 0)
        #expect(flat.angle >= -80)
        #expect((0.14...0.6).contains(flat.duration))
        // Let go above the edge: it leaves where it is.
        let above = try #require(flick(400, -1_600, from: (300, -20)))
        #expect(above.x == 0.75)
    }

    @Test
    func theButtonThrowsStraightUp() throws {
        let flick = try #require(PhotoFlick.straightUp(from: (200, 400), screen: (400, 800), photo: (300, 400)))
        #expect(flick.angle == 0)
        #expect(flick.speed == 2)
    }

    @Test
    func theOfferSaysHowItWasThrown() throws {
        let flick = try #require(flick(400, -1_600))
        let file = OutgoingFile(name: "IMG_1.HEIC", size: 10, mimeType: "image/heic", url: URL(fileURLWithPath: "/tmp/a"))
        let offer = TransferPlan.offer(transferID: "t1", files: [file], thrown: flick.message(preview: Data([1, 2])))
        #expect(offer.hasThrown)
        #expect(offer.thrown.x == 0.75)
        #expect(offer.thrown.speed == Float(flick.speed))
        #expect(offer.thrown.previewJpeg == Data([1, 2]))
        #expect(!TransferPlan.offer(transferID: "t1", files: [file]).hasThrown)
        #expect(flick.message(preview: Data(count: PhotoFlick.previewLimit + 1)).previewJpeg.isEmpty)
    }
}

struct PhotoDeckTests {
    func deck(_ ids: [String] = ["a", "b", "c"]) -> PhotoDeck {
        var deck = PhotoDeck()
        deck.update(ids)
        return deck
    }

    @Test
    func movesNoFurtherThanItsEnds() {
        var deck = deck()
        deck.move(by: -1)
        #expect(deck.current == "a")
        for _ in 0..<5 {
            deck.move(by: 1)
        }
        #expect(deck.current == "c")
        #expect(PhotoDeck().current == nil)
    }

    @Test
    func theNextOneTakesThePlace() {
        var deck = deck()
        deck.leave("a")
        #expect(deck.current == "b")
        deck.move(by: 1)
        deck.leave("c")
        #expect(deck.current == "b")
        deck.leave("b")
        #expect(deck.current == nil)
        #expect(deck.shown.isEmpty)
    }

    @Test
    func whatDidNotArriveIsBackInFront() {
        var deck = deck()
        deck.leave("a")
        deck.leave("b")
        deck.comeBack("a")
        #expect(deck.current == "a")
        #expect(deck.shown == ["a", "c"])
        deck.comeBack("a")
        deck.comeBack("x")
        #expect(deck.shown == ["a", "c"])
    }

    @Test
    func aNewPhotoComesFirstUnlessTheUserLooksAtAnother() {
        var atStart = deck()
        atStart.update(["n", "a", "b", "c"])
        #expect(atStart.current == "n")

        var looking = deck()
        looking.move(by: 1)
        looking.leave("a")
        looking.update(["n", "a", "b", "c"])
        #expect(looking.shown == ["n", "b", "c"])
        #expect(looking.current == "n")
        looking.move(by: 1)
        looking.update(["m", "n", "a", "b", "c"])
        #expect(looking.current == "b")
    }
}
