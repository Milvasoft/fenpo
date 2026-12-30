/// How a Fenpo PC nearby is listed when the user picks the PC to connect over Bluetooth. Several Fenpo PCs
/// advertise the same service, so each one shows its own name and the paired PC comes first.
public struct PCPickerEntry: Equatable, Sendable {
    /// Position of the PC in the order the PCs were found.
    public var index: Int

    /// Name to show.
    public var name: String

    /// Creates an entry.
    public init(index: Int, name: String) {
        self.index = index
        self.name = name
    }

    /// The list for the PCs found so far.
    /// - Parameters:
    ///   - bluetoothNames: Name each PC advertises, in the order they were found; `nil` for one that sends none.
    ///   - pairedName: Name of the PC whose code was scanned.
    ///   - unknownName: Name for a PC without one while another one carries the paired PC's name.
    public static func list(bluetoothNames: [String?], pairedName: String, unknownName: String) -> [PCPickerEntry] {
        let named = bluetoothNames.map { name in
            name.flatMap { $0.allSatisfy(\.isWhitespace) ? nil : $0 }
        }
        let fits = named.map { name in
            name.map { PCBluetoothName.matches(bluetoothName: $0, pairedName: pairedName) } ?? false
        }
        // Without a name to go by, a PC may be the paired one unless another says it is.
        let nameless = fits.contains(true) ? unknownName : pairedName
        var first: [PCPickerEntry] = []
        var later: [PCPickerEntry] = []
        for (index, name) in named.enumerated() {
            if fits[index] {
                first.append(PCPickerEntry(index: index, name: pairedName))
            } else {
                later.append(PCPickerEntry(index: index, name: name ?? nameless))
            }
        }
        return first + later
    }
}
