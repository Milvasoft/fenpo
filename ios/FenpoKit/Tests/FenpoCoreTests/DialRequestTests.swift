@testable import FenpoCore
import FenpoProtocol
import Foundation
import Testing

@Suite("Calling a number from the PC")
struct DialRequestTests {
    @Test("Numbers are cleaned", arguments: [
        ("+90 (555) 000-00-02", "+905550000002"),
        ("112", "112"),
        ("0212.000/0000", "02120000000"),
        ("*100#", "*100#"),
    ])
    func cleans(text: String, number: String) {
        #expect(DialRequest(number: text)?.number == number)
    }

    @Test("Anything else is refused", arguments: ["", "+", "Ayşe", "555+1", "555,,1", "555;ext=1", "٥٥٥", "5\u{FE0F}\u{20E3}", String(repeating: "1", count: 33)])
    func refuses(text: String) {
        #expect(DialRequest(number: text) == nil)
    }

    @Test("A service code has no link, because iOS does not dial it")
    func serviceCode() {
        #expect(DialRequest(number: "*100#")?.url == nil)
        #expect(DialRequest(number: "+905550000002")?.url?.absoluteString == "tel:+905550000002")
    }

    @Test("The message keeps the PC's name for the number")
    func message() {
        var message = Fenpo_V1_DialNumber()
        message.number = "0555 000 00 02"
        message.name = "Ayşe"
        let request = DialRequest(message)
        #expect(request?.number == "05550000002")
        #expect(request?.name == "Ayşe")
        #expect(Handshake.phoneCapabilities.contains(.dial))
    }
}
