@testable import FenpoCore
import Foundation
import Testing

struct ShapeAnimationTests {
    let logo: ShapeAnimation

    init() throws {
        // The file the app ships.
        let ios = URL(fileURLWithPath: #filePath)
            .deletingLastPathComponent().deletingLastPathComponent().deletingLastPathComponent().deletingLastPathComponent()
        logo = try ShapeAnimation(lottie: Data(contentsOf: ios.appendingPathComponent("Fenpo/Resources/logo-animation.json")))
    }

    @Test
    func readsTheLogoFromBackToFront() {
        #expect(logo.size == 512)
        #expect(logo.frameRate == 60)
        #expect(logo.lastFrame == 117)
        #expect(logo.layers.map { Int(($0.color[0] * 255).rounded()) } == [0xE8, 0xFF, 0x1B, 0x1B, 0x1B, 0x1B, 0x1B])
    }

    @Test
    func endsOnTheLogo() {
        // design/logo/svg/1-cekirdek.svg at 8x: shell from 24 to 488, seeds a fifth of a turn apart.
        let shell = logo.layers[0].outline(at: logo.lastFrame).curves.map(\.end.x)
        #expect(shell.min() == 24)
        #expect(shell.max() == 488)
        let turns = logo.layers.dropFirst(2).map { $0.rotation(at: logo.lastFrame).truncatingRemainder(dividingBy: 360) }
        #expect(turns == [0, 72, 144, 216, 288])
    }

    @Test
    func easesBetweenKeyframes() {
        let seed = logo.layers[6]
        #expect(abs(seed.rotation(at: 73) - 255.506) < 0.001)
        #expect(seed.rotation(at: 74) > 255.506 && seed.rotation(at: 74) < 259.816)
    }

    @Test
    func refusesWhatItCannotDraw() {
        let stroke = #"{"w":1,"fr":60,"ip":0,"op":2,"layers":[{"ty":4,"ip":0,"ks":{"p":{"k":[0,0]},"r":{"a":0,"k":0}},"shapes":[{"it":[{"ty":"st"}]}]}]}"#
        #expect(throws: ShapeAnimationError.self) { try ShapeAnimation(lottie: Data(stroke.utf8)) }
    }

    @Test
    func waitingStartsLateRestsFadesAndRepeats() {
        func at(_ seconds: Double) -> LogoPlayback {
            .waiting(logo, elapsed: LogoPlayback.waitDelay + seconds)
        }
        #expect(LogoPlayback.waiting(logo, elapsed: 0.2).opacity == 0)
        #expect(abs(at(0.5).frame - 30) < 0.001)
        #expect(at(2.5) == LogoPlayback(frame: 117, opacity: 1))
        #expect(abs(at(1.95 + 0.7 + 0.15).opacity - 0.5) < 0.001)
        #expect(abs(at(2.95 + 0.5).frame - 30) < 0.001)
    }
}
