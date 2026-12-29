@testable import FenpoCore
import FenpoProtocol
import Foundation
import Testing

@Suite("A photo or a document for the PC")
struct CaptureRequestsTests {
    private func request(_ id: String, _ kind: Fenpo_V1_CaptureKind = .photo) -> Fenpo_V1_CaptureRequest {
        var request = Fenpo_V1_CaptureRequest()
        request.transferID = id
        request.kind = kind
        return request
    }

    /// `CaptureRequests` with what the PC is told as text; a class, so `#expect` can call what changes it.
    private final class Book {
        private var requests = CaptureRequests()
        var pending: PendingCapture? { requests.pending }

        func received(_ request: Fenpo_V1_CaptureRequest) -> [String] { told(requests.received(request)) }
        func repeated() -> [String] { told(requests.repeated()) }
        func open() -> [String] { told(requests.open()) }
        func refuse(_ id: String) -> [String] { told(requests.refuse(id)) }
        func fail(_ id: String) -> [String] { told(requests.fail(id)) }
        func taken(_ id: String) -> Bool { requests.taken(id) }
        func isSending(_ id: String) -> Bool { requests.isSending(id) }
        func sent(_ id: String) { requests.sent(id) }
        func dropped(_ id: String) { requests.dropped(id) }

        private func told(_ statuses: [Fenpo_V1_CaptureStatus]) -> [String] {
            statuses.map { "\($0.transferID) \($0.state)" }
        }
    }

    @Test("A repeated request gets its state again and asks nobody twice")
    func repeated() {
        let requests = Book()
        #expect(requests.received(request("a")) == ["a waitingForTap"])
        #expect(requests.received(request("a")) == ["a waitingForTap"])
        #expect(requests.open() == ["a open"])
        #expect(requests.open().isEmpty)
        #expect(requests.received(request("a")) == ["a open"])
        #expect(requests.repeated() == ["a open"])
        #expect(requests.refuse("a") == ["a cancelled"])
        #expect(requests.repeated().isEmpty)
        #expect(requests.pending == nil)
        #expect(requests.received(request("a")) == ["a cancelled"])
        #expect(requests.pending == nil)
        #expect(requests.refuse("a").isEmpty)
        #expect(requests.fail("a").isEmpty)
    }

    @Test("Another request takes the place of the one that waits")
    func replaced() {
        let requests = Book()
        _ = requests.received(request("a"))
        #expect(requests.received(request("b", .document)) == ["a cancelled", "b waitingForTap"])
        #expect(requests.pending?.kind == .document)
        #expect(!requests.taken("a"))
        #expect(requests.refuse("a").isEmpty)
        #expect(requests.pending?.id == "b")
    }

    @Test("Nothing is said while the file is on its way, and a file that cannot go fails")
    func sending() {
        let requests = Book()
        _ = requests.received(request("a"))
        #expect(requests.taken("a"))
        #expect(requests.isSending("a"))
        #expect(requests.received(request("a")).isEmpty)
        #expect(requests.fail("a") == ["a failed"])
        #expect(requests.received(request("a")) == ["a failed"])

        _ = requests.received(request("b"))
        #expect(requests.taken("b"))
        requests.sent("b")
        #expect(requests.fail("b").isEmpty)
        #expect(requests.received(request("b")).isEmpty)
    }

    @Test("What the PC gave up is not sent")
    func dropped() {
        let requests = Book()
        _ = requests.received(request("a"))
        requests.dropped("a")
        #expect(requests.pending == nil)
        #expect(!requests.taken("a"))
        _ = requests.received(request("b"))
        #expect(requests.taken("b"))
        requests.dropped("b")
        #expect(!requests.isSending("b"))
        // Given up before it was asked for here.
        requests.dropped("c")
        #expect(requests.received(request("c")).isEmpty)
        #expect(requests.pending == nil)
    }

    @Test("Something this version does not know fails, and an empty id is ignored")
    func unknown() {
        let requests = Book()
        #expect(requests.received(request("a", .unspecified)) == ["a failed"])
        #expect(requests.received(request("b", .UNRECOGNIZED(9))) == ["b failed"])
        #expect(requests.received(request("")).isEmpty)
        #expect(requests.pending == nil)
        #expect(Handshake.phoneCapabilities.contains(.capture))
    }

    @Test("Only the last requests are remembered")
    func remembers() {
        let requests = Book()
        for number in 0 ..< 30 {
            _ = requests.received(request("\(number)"))
            _ = requests.refuse("\(number)")
        }
        #expect(requests.received(request("29")) == ["29 cancelled"])
        #expect(requests.received(request("0")) == ["0 waitingForTap"])
    }

    @Test("Names hold no character that Windows refuses")
    func names() throws {
        let date = Date(timeIntervalSince1970: 1_798_553_112)
        #expect(CaptureFile.time(date, timeZone: try #require(TimeZone(secondsFromGMT: 0))) == "2026-12-29 14.05.12")
    }

    @Test("A page is as long as A4")
    func pages() {
        #expect(CaptureFile.pageSize(width: 2400, height: 3508) == (595.28, 841.89))
        #expect(CaptureFile.pageSize(width: 3508, height: 2480) == (841.89, 595.28))
        let receipt = CaptureFile.pageSize(width: 1000, height: 3000)
        #expect(receipt.height == 841.89)
        #expect(abs(receipt.width - 280.63) < 0.01)
        #expect(CaptureFile.pageSize(width: 0, height: 0) == (595.28, 841.89))
    }
}
