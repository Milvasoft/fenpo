import FenpoCore
import FenpoProtocol
import Foundation
import Testing

struct HeldKeysTests {
    @Test func aLetterWithCtrlIsAKeyAndLetsGo() {
        var held = HeldKeys(ctrl: true)
        let typed = held.type("c")
        #expect(typed.input == .key(windows: 0x43, ctrl: true))
        #expect(typed.isKey)
        #expect(held == HeldKeys())
    }

    @Test func otherTextStaysText() {
        var held = HeldKeys(ctrl: true)
        let turkish = held.type("ş")
        #expect(turkish.input == .text("ş"))
        #expect(!turkish.isKey)

        held = HeldKeys(shift: true)
        let capital = held.type("a")
        #expect(capital.input == .text("A"))
        #expect(!capital.isKey)
    }

    @Test func heldKeysJoinTheNextKey() {
        var held = HeldKeys(shift: true)
        let first = held.release(with: .key(windows: 0x27))
        let second = held.release(with: .key(windows: 0x27))
        #expect(first == .key(windows: 0x27, shift: true))
        #expect(second == .key(windows: 0x27))
    }

    @Test func functionKeysAndShortcutsAreWindowsOwn() {
        #expect(Fenpo_V1_PcInput.function(12) == .key(windows: 0x7B))
        #expect(PcShortcut.closeWindow.input == .key(windows: 0x73, alt: true))
        #expect(PcShortcut.middleClick.input == .click(.middle))
    }
}

struct PushedPointerTests {
    private func viewport() -> ScreenViewport {
        var viewport = ScreenViewport()
        viewport.resize(picture: CGSize(width: 1600, height: 900), area: CGSize(width: 800, height: 450))
        return viewport
    }

    @Test func aLargerPictureMakesThePointerFiner() {
        var viewport = viewport()
        let whole = viewport.pushed(CGPoint(x: 0.5, y: 0.5), dx: 80, dy: 0)
        viewport.pinch(by: 2, around: CGPoint(x: 400, y: 225))
        let large = viewport.pushed(CGPoint(x: 0.5, y: 0.5), dx: 80, dy: 0)
        let edge = viewport.pushed(CGPoint(x: 0.5, y: 0.5), dx: 9000, dy: -9000)
        #expect(abs(whole.x - 0.64) < 0.001)
        #expect(abs(large.x - 0.57) < 0.001)
        #expect(edge == CGPoint(x: 1, y: 0))
    }

    @Test func theLargerPictureGoesAlong() {
        var viewport = viewport()
        viewport.show(CGPoint(x: 0, y: 1))
        #expect(viewport.offset == .zero)
        viewport.pinch(by: 2, around: CGPoint(x: 400, y: 225))
        viewport.show(CGPoint(x: 0.9, y: 0.5))
        let x = viewport.frame.minX + 0.9 * viewport.frame.width
        #expect(abs(x - 680) < 0.001)
    }
}
