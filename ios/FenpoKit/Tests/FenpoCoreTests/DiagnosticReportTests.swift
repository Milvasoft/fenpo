import FenpoCore
import Foundation
import Testing

struct LogRedactorTests {
    func redacted(_ text: String, names: [String] = []) -> String {
        var redactor = LogRedactor(names: names)
        return redactor.redact(text)
    }

    @Test(arguments: [
        ("TLS ready to 192.168.1.20:47110", "TLS ready to <address 1>:47110"),
        ("No TLS to fe80::1ff:fe23:4567:890a%en0", "No TLS to <address 1>"),
        ("Woke aa:bb:cc:dd:ee:0f", "Woke <hardware address 1>"),
        ("id 5F0C2B1E-8A8B-4C2E-9D7E-0123456789AB gone", "id <id 1> gone"),
        ("Opened https://example.com/a?b=c now", "Opened <link 1> now"),
        ("Asked someone@example.com", "Asked <e-mail 1>"),
        ("Call from +90 (532) 123 45 67", "Call from <number 1>"),
        ("Call from 05321234567", "Call from <number 1>"),
        ("sha 0123456789abcdef0123456789abcdef", "sha <key 1>"),
        ("token qL3v9Zk2mN8xT5rB7wY1cD4f==", "token <key 1>"),
        ("Copy failed: /private/var/mobile/My Secret Plan.pdf", "Copy failed: <file>"),
        ("Error Domain=X Code=4 UserInfo={NSFilePath=/a/b, name=Private.pdf}", "Error Domain=X Code=4 <details>"),
    ])
    func takesOutWhatIsPersonal(text: String, expected: String) {
        #expect(redacted(text) == expected)
    }

    @Test(arguments: [
        "BLE state ready",
        "Sent clipboard text, 24 characters over Wi-Fi",
        "Transfer finished: 3 file(s), 10485760 bytes",
        "Launch 1.2.0, reason: bluetooth, app background",
        "Connection failed: URLSessionTaskMetricsResourceFetchType",
        "Received pcStatus #1735432960 over Wi-Fi at 12:30",
    ])
    func keepsWhatHelps(text: String) {
        #expect(redacted(text).replacingOccurrences(of: "<number 1>", with: "1735432960") == text)
    }

    @Test
    func takesOutNames() {
        let text = "Found Fenpo on Ayşe’s PC (2), then AYŞE’S PC and Ayşe"
        #expect(redacted(text, names: ["Ayşe", " Ayşe’s PC ", ""]) == "Found Fenpo on <name 1> (2), then <name 1> and <name 2>")
        // A short name does not cut words into pieces.
        #expect(redacted("The PC sent a PCStatus", names: ["PC"]) == "The <name 1> sent a PCStatus")
    }

    @Test
    func takesOutWhatSystemErrorsSay() {
        let error = #"Sending failed: Error Domain=NSCocoaErrorDomain Code=260 "The file “Contract.pdf” couldn’t be opened." UserInfo={NSFilePath=/x}"#
        let result = redacted(error)
        #expect(result.contains("NSCocoaErrorDomain Code=260"))
        #expect(!result.contains("Contract"))
        #expect(!redacted("“Sözleşme.pdf” dosyası açılamadı").contains("Sözleşme"))
    }

    @Test
    func takesOutMarkedNames() {
        let text = "Found \(LogRedactor.mark("Old » PC")) and \(LogRedactor.mark("Office")), Office, \(LogRedactor.mark(nil))"
        #expect(redacted(text, names: ["Office"]) == "Found <name 1> and <name 2>, <name 2>, <name 3>")
    }

    @Test
    func theSameValueKeepsItsNumber() {
        var redactor = LogRedactor(names: [])
        let lines = ["10.0.0.1 then 10.0.0.2", "10.0.0.2 again"].map { redactor.redact($0) }
        #expect(lines == ["<address 1> then <address 2>", "<address 2> again"])
    }

    @Test
    func timeAndAreaStay() {
        var redactor = LogRedactor(names: ["Office"])
        let line = redactor.redact(line: "2026-12-29T04:22:40.123Z INFO [WiFi] TLS ready to Office")
        #expect(line == "2026-12-29T04:22:40.123Z INFO [WiFi] TLS ready to <name 1>")
    }
}

struct DiagnosticReportTests {
    @Test
    func hasFactsAndTheLastLines() {
        let report = DiagnosticReport(
            sections: [DiagnosticReport.Section(title: "App", facts: [DiagnosticReport.Fact("Version", "1.2.0"), DiagnosticReport.Fact("PC", "Office")])],
            names: ["Office"]
        )
        let log = (1...5).map { "2026-12-29T04:22:4\($0).000Z INFO [BLE] line \($0) of Office" }.joined(separator: "\n")
        let text = report.text(log: log, lineLimit: 2, date: Date(timeIntervalSince1970: 0))
        #expect(text == """
        Fenpo report · 1970-01-01T00:00:00Z

        App
          Version: 1.2.0
          PC: <name 1>

        Log
        2026-12-29T04:22:44.000Z INFO [BLE] line 4 of <name 1>
        2026-12-29T04:22:45.000Z INFO [BLE] line 5 of <name 1>

        """)
    }
}
