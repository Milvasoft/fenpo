import FenpoCore
import Testing

struct PCPickerEntryTests {
    private func list(_ names: [String?]) -> [PCPickerEntry] {
        PCPickerEntry.list(bluetoothNames: names, pairedName: "BUGRAKOSEN", unknownName: "Fenpo")
    }

    @Test
    func everyPCShowsItsOwnNameAndThePairedOneComesFirst() {
        #expect(list(["Senakosen", "Bugrakosen"]) == [
            PCPickerEntry(index: 1, name: "BUGRAKOSEN"),
            PCPickerEntry(index: 0, name: "Senakosen"),
        ])
    }

    @Test
    func anotherPCNeverShowsThePairedName() {
        #expect(list(["Senakosen"]) == [PCPickerEntry(index: 0, name: "Senakosen")])
    }

    @Test(arguments: [nil, "", "  "] as [String?])
    func aPCWithoutANameMayBeThePairedOne(name: String?) {
        #expect(list([name]) == [PCPickerEntry(index: 0, name: "BUGRAKOSEN")])
    }

    @Test
    func aPCWithoutANameIsNotThePairedOneWhenAnotherIs() {
        #expect(list([nil, "BUGRAKOSEN"]) == [
            PCPickerEntry(index: 1, name: "BUGRAKOSEN"),
            PCPickerEntry(index: 0, name: "Fenpo"),
        ])
    }

    @Test
    func nothingFoundListsNothing() {
        #expect(list([]).isEmpty)
    }
}
