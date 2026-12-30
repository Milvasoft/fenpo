import FenpoCore
import Testing

struct PhotoSearchTests {
    let start = ContinuousClock.now

    @Test(arguments: [
        ("IMG_0042.HEIC", "img_00", true),
        ("IMG_0042.HEIC", ".heic", true),
        ("IMG_0042.HEIC", "43", false),
        ("Ekran Görüntüsü.PNG", "görüntüsü", true),
        ("", "a", false),
        ("a", "", true),
    ])
    func names(name: String, query: String, matches: Bool) {
        #expect(PhotoSearch.matches(name, query: query) == matches)
    }

    /// The names a search takes, in order, all at one moment.
    func taken(_ names: [String], by search: inout PhotoSearch) -> [String] {
        var taken: [String] = []
        for name in names where search.goesOn(at: start) {
            if search.takes(name) {
                taken.append(name)
            }
        }
        return taken
    }

    @Test
    func aFullPageKnowsWhetherThereIsMore() {
        var search = PhotoSearch(query: "img", limit: 2, now: start)
        #expect(taken(["IMG_1", "MOV_1", "IMG_2", "MOV_2"], by: &search) == ["IMG_1", "IMG_2"])
        #expect(!search.hasMore)
        #expect(taken(["IMG_3", "IMG_4"], by: &search).isEmpty)
        #expect(search.hasMore)
        #expect(search.count == 2)
    }

    /// The PC gives up after 15 seconds: something found is sent before, the rest is the next page.
    @Test
    func aSlowSearchAnswersInTime() {
        var search = PhotoSearch(query: "img", limit: 100, now: start)
        let goesOnWithoutMatch = search.goesOn(at: start + .seconds(8))
        #expect(goesOnWithoutMatch)
        #expect(taken(["IMG_1"], by: &search) == ["IMG_1"])
        let goesOnWithMatch = search.goesOn(at: start + .seconds(8))
        #expect(!goesOnWithMatch)
        #expect(search.hasMore)
    }

    @Test
    func anEmptyPageNeverPromisesMore() {
        var search = PhotoSearch(query: "img", limit: 100, now: start)
        #expect(taken(["MOV_1"], by: &search).isEmpty)
        let goesOn = search.goesOn(at: start + .seconds(11))
        #expect(!goesOn)
        #expect(!search.hasMore)
        #expect(PhotoSearch.limitWithoutMatch < .seconds(15))
    }
}
