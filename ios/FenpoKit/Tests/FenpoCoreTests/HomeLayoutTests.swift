import FenpoCore
import Testing

struct HomeLayoutTests {
    @Test
    func nothingStoredIsTheDefault() {
        #expect(Arrangement<HomeAction>().shown == HomeAction.allCases)
        #expect(Arrangement<HomeAction>(rawValue: "") == Arrangement())
    }

    @Test
    func whatIsStoredIsReadAgain() {
        var actions = Arrangement<HomeAction>()
        actions.move(.camera, up: true)
        actions.setShown(.sendClipboard, false)

        #expect(actions.rawValue == "-sendClipboard,pasteFromPC,camera,sendPhotos")
        #expect(actions.shown == [.pasteFromPC, .camera, .sendPhotos])
        #expect(Arrangement(rawValue: actions.rawValue) == actions)

        actions.setShown(.sendClipboard, true)
        #expect(actions.shown.first == .sendClipboard)
    }

    @Test
    func unknownAndRepeatedNamesAreLeftOut() {
        let actions = Arrangement<HomeAction>(rawValue: "camera,fax,-camera,,-,sendPhotos,pasteFromPC,sendClipboard")

        #expect(actions.shown == [.camera, .sendPhotos, .pasteFromPC, .sendClipboard])
    }

    @Test
    func aNewItemComesAfterItsNeighbour() {
        #expect(Arrangement<HomeAction>(rawValue: "camera,-sendClipboard,sendPhotos").rawValue == "camera,-sendClipboard,pasteFromPC,sendPhotos")
        #expect(Arrangement<HomeAction>(rawValue: "camera").shown == [.sendClipboard, .pasteFromPC, .sendPhotos, .camera])
        #expect(Arrangement<HomeSection>(rawValue: "-recentTransfers").rawValue == "quickActions,-recentTransfers")
    }

    @Test
    func theEndsDoNotMove() {
        var sections = Arrangement<HomeSection>()
        #expect(!sections.canMove(.quickActions, up: true))
        #expect(!sections.canMove(.recentTransfers, up: false))

        sections.move(.quickActions, up: true)
        sections.move(.recentTransfers, up: false)
        #expect(sections == Arrangement())

        sections.move(.quickActions, up: false)
        #expect(sections.shown == [.recentTransfers, .quickActions])
    }
}
