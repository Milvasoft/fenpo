/// A part of the home screen the user can move. The PC's card and what waits for the user always come first.
public enum HomeSection: String, Arrangeable {
    case quickActions
    case recentTransfers

    /// Key of the stored `Arrangement`.
    public static let storageKey = "home.sections"
}

/// The quick actions on the home screen.
public enum HomeAction: String, Arrangeable {
    case sendClipboard
    case pasteFromPC
    case sendPhotos
    case camera

    /// Key of the stored `Arrangement`.
    public static let storageKey = "home.actions"

    /// The feature it needs.
    public var feature: Feature {
        switch self {
        case .sendClipboard, .pasteFromPC:
            .clipboard
        case .sendPhotos:
            .fileTransfer
        case .camera:
            .camera
        }
    }
}

/// Something the user can put in an order. The order of the cases is the default one.
public protocol Arrangeable: RawRepresentable<String>, CaseIterable, Hashable, Sendable {}

/// The user's order of a list, and what they hid. It holds every item once; its raw value is what is stored: the
/// names in order, a hidden one with a minus in front.
public struct Arrangement<Item: Arrangeable>: RawRepresentable, Hashable, Sendable {
    /// One item; a hidden one keeps its place.
    public struct Entry: Hashable, Sendable {
        /// The item.
        public let item: Item

        /// Whether it shows.
        public var isShown: Bool
    }

    private static var hiddenMark: Character { "-" }

    /// Every item in the user's order.
    public private(set) var entries: [Entry]

    /// The default order with everything shown.
    public init() {
        entries = Item.allCases.map { Entry(item: $0, isShown: true) }
    }

    /// Reads a stored order. What this version does not know and what is there twice is left out; an item that is
    /// missing comes after the one it follows by default, shown.
    /// - Parameter rawValue: Value read from storage.
    public init(rawValue: String) {
        var entries: [Entry] = []
        for text in rawValue.split(separator: ",") {
            let isShown = text.first != Self.hiddenMark
            guard let item = Item(rawValue: String(isShown ? text : text.dropFirst())), !entries.contains(where: { $0.item == item }) else {
                continue
            }
            entries.append(Entry(item: item, isShown: isShown))
        }
        var previous: Item?
        for item in Item.allCases {
            if !entries.contains(where: { $0.item == item }) {
                let place = entries.firstIndex { $0.item == previous }.map { $0 + 1 } ?? 0
                entries.insert(Entry(item: item, isShown: true), at: place)
            }
            previous = item
        }
        self.entries = entries
    }

    /// The stored form.
    public var rawValue: String {
        entries.map { ($0.isShown ? "" : String(Self.hiddenMark)) + $0.item.rawValue }.joined(separator: ",")
    }

    /// The items to show, in the user's order.
    public var shown: [Item] {
        entries.filter(\.isShown).map(\.item)
    }

    /// Whether an item can go one place up or down.
    public func canMove(_ item: Item, up: Bool) -> Bool {
        (up ? entries.first : entries.last)?.item != item
    }

    /// Moves an item one place; nothing happens at the end of the list.
    public mutating func move(_ item: Item, up: Bool) {
        guard canMove(item, up: up), let from = entries.firstIndex(where: { $0.item == item }) else {
            return
        }
        entries.swapAt(from, up ? from - 1 : from + 1)
    }

    /// Shows or hides an item where it is.
    public mutating func setShown(_ item: Item, _ isShown: Bool) {
        for index in entries.indices where entries[index].item == item {
            entries[index].isShown = isShown
        }
    }
}
