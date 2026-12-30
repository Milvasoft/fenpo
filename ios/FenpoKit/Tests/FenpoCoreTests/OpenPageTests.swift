import FenpoCore
import FenpoProtocol
import Foundation
import Testing

struct OpenPageTests {
    func answer(_ change: (inout Fenpo_V1_OpenItem) -> Void) throws -> OpenPageAnswer {
        var item = Fenpo_V1_OpenItem()
        item.state = .found
        item.url = "https://www.example.com/a?b=c"
        change(&item)
        var reply = Fenpo_V1_Envelope()
        reply.openItem = item
        return try OpenPageAnswer(reply)
    }

    @Test
    func readsAPage() throws {
        let page = try answer {
            $0.title = " A page \n"
            $0.app = "Browser"
            $0.positionMs = 185_900
        }
        #expect(page == .found(OpenPage(url: URL(string: "https://www.example.com/a?b=c")!, title: "A page", app: "Browser", position: 185)))
    }

    @Test
    func theSiteStandsInForAMissingTitle() throws {
        guard case .found(let page) = try answer({ $0.title = "  " }) else {
            Issue.record("No page")
            return
        }
        #expect(page.title == "www.example.com")
        #expect(page.position == nil)
        #expect(page.positionText == nil)
    }

    @Test(arguments: ["file:///C:/a.html", "tel:112", "javascript:alert(1)", "example.com", "", "https://"])
    func opensNothingButWebPages(url: String) throws {
        #expect(try answer { $0.url = url } == .nothing)
    }

    @Test
    func saysWhyThereIsNone() throws {
        #expect(try answer { $0.state = .nothing } == .nothing)
        #expect(try answer { $0.state = .notAllowed } == .notAllowed)
        #expect(try answer { $0.state = .private } == .isPrivate)
        #expect(try answer { $0.state = .UNRECOGNIZED(9) } == .nothing)
        #expect(throws: FenpoActionError.unsupportedByPC) {
            var reply = Fenpo_V1_Envelope()
            reply.error = Fenpo_V1_Error()
            _ = try OpenPageAnswer(reply)
        }
    }

    @Test
    func writesThePositionLikeAPlayer() {
        func text(_ position: Int) -> String? {
            OpenPage(url: URL(string: "https://example.com")!, title: "a", position: position).positionText
        }
        #expect([5, 185, 3_600, 37_325].map(text) == ["0:05", "3:05", "1:00:00", "10:22:05"])
    }

    @Test
    func asksAtMostEveryFiveSeconds() {
        let start = ContinuousClock.now
        var asking = OpenPageAsking()
        let asked = [0, 1, 4, 5, 9, 10].map { asking.mayAsk(at: start + .seconds($0)) }
        #expect(asked == [true, false, false, true, false, true])
        asking.startOver()
        let again = asking.mayAsk(at: start + .seconds(11))
        #expect(again)
    }

    @Test
    func onlyThePCHasToOfferIt() throws {
        let local = Handshake.makeHello(deviceID: "phone", deviceName: "iPhone", appVersion: "1.0")
        #expect(!local.capabilities.contains(.openItem))
        var remote = Fenpo_V1_Hello()
        remote.deviceID = "pc"
        remote.protocolVersions = [1]
        remote.capabilities = [.openItem]
        #expect(OfferedFeatures.find(in: try Handshake.negotiate(local: local, remote: remote), hasWiFi: false) == [.openPage])
    }
}

struct VideoAddressTests {
    func starting(_ url: String, at seconds: Int?) -> String {
        VideoAddress.starting(URL(string: url)!, at: seconds).absoluteString
    }

    @Test
    func putsTheTimeWhereTheSiteReadsIt() {
        #expect(starting("https://www.youtube.com/watch?v=abc", at: 95) == "https://www.youtube.com/watch?v=abc&t=95s")
        #expect(starting("https://m.youtube.com/watch?v=abc&t=3s&list=x%2By#a", at: 95) == "https://m.youtube.com/watch?v=abc&list=x%2By&t=95s#a")
        #expect(starting("https://youtu.be/abc?si=1", at: 95) == "https://youtu.be/abc?si=1&t=95s")
        #expect(starting("https://vimeo.com/12345", at: 95) == "https://vimeo.com/12345#t=95s")
        #expect(starting("https://vimeo.com/12345/ab12?share=copy", at: 95) == "https://vimeo.com/12345/ab12?share=copy#t=95s")
    }

    @Test(arguments: [
        "https://www.youtube.com/", "https://www.youtube.com/shorts/abc", "https://www.youtube.com/watch", "https://vimeo.com/channels/staff",
        "https://example.com/watch?v=abc", "https://youtube.com.example.com/watch?v=abc", "https://example.com/a?b=c%20d#e",
    ])
    func leavesEveryOtherAddressAlone(url: String) {
        #expect(starting(url, at: 95) == url)
    }

    @Test
    func withoutATimeNothingChanges() {
        #expect(starting("https://youtu.be/abc?t=10", at: nil) == "https://youtu.be/abc?t=10")
        #expect(starting("https://youtu.be/abc", at: 0) == "https://youtu.be/abc")
    }

    @Test
    func readsWhatTheScriptFound() {
        let page = SharedPage(results: ["url": "https://youtu.be/abc", "position": 95.7, "duration": 600.0])
        #expect(page.url?.absoluteString == "https://youtu.be/abc")
        #expect(page.position == 95)
    }

    @Test
    func aVideoAtItsStartOrEndIsSeenFromTheStart() {
        func position(_ time: Double, _ duration: Double) -> Int? {
            SharedPage(results: ["url": "https://youtu.be/abc", "position": time, "duration": duration]).position
        }
        #expect(position(4, 600) == nil)
        #expect(position(597, 600) == nil)
        #expect(position(.nan, 600) == nil)
        #expect(position(100, .infinity) == nil)
        #expect(position(400_000, 900_000) == nil)
        #expect(position(5, 600) == 5)
    }

    @Test
    func takesNothingForGranted() {
        #expect(SharedPage(results: [:]).url == nil)
        #expect(SharedPage(results: ["url": "javascript:alert(1)", "position": "95"]) == SharedPage(results: [:]))
    }
}
