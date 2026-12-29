import FenpoCore
import Foundation
import Testing

struct WhatsNewTests {
    func withStore(_ body: (WhatsNew) throws -> Void) throws {
        let name = "news-\(UUID().uuidString)"
        let defaults = try #require(UserDefaults(suiteName: name))
        defer {
            defaults.removePersistentDomain(forName: name)
        }
        try body(WhatsNew(defaults: defaults))
    }

    @Test
    func aNewInstallSeesOnlyLaterNews() throws {
        try withStore { news in
            #expect(!news.isDue(firstVersion: nil, currentVersion: "1.2", edition: 1))
            #expect(!news.isDue(firstVersion: "1.2", currentVersion: "1.2", edition: 1))
            #expect(!news.isDue(firstVersion: "1.2", currentVersion: "1.3", edition: 1))
            #expect(news.isDue(firstVersion: "1.2", currentVersion: "1.4", edition: 2))
        }
    }

    @Test
    func anUpdateShowsItUntilClosed() throws {
        try withStore { news in
            #expect(news.isDue(firstVersion: "1.0", currentVersion: "1.2", edition: 1))
            #expect(news.isDue(firstVersion: "1.0", currentVersion: "1.2", edition: 1))
            news.markSeen(edition: 1)
            #expect(!news.isDue(firstVersion: "1.0", currentVersion: "1.2", edition: 1))
            #expect(news.isDue(firstVersion: "1.0", currentVersion: "1.3", edition: 2))
        }
    }
}
