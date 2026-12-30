import FenpoProtocol
import Foundation

/// The pictures a command can have (protocol/README.md); Windows offers the same ones.
public enum PCCommandIcon: String, Codable, CaseIterable, Sendable {
    case terminal, play, stop, folder, globe, music, volume, mic, screen, lock, moon, power
    case camera, game, mail, chat, code, print, star, home, light, keyboard
}

/// The colours a command can have, by their number in the protocol.
public enum PCCommandColor: UInt32, Codable, CaseIterable, Sendable {
    case pink = 1
    case orange, green, blue, indigo, violet, slate, amber
}

/// A command the PC's user defined in Fenpo on Windows. The iPhone knows its name only; what it does
/// stays on the PC.
public struct PCCommand: Codable, Equatable, Hashable, Identifiable, Sendable {
    /// Stable while the command exists.
    public let id: String

    /// What the user called it.
    public let name: String

    /// The user wants to be asked first.
    public let asksFirst: Bool

    /// Its picture; `nil` for the plain one, also when this version does not know the PC's.
    public let icon: PCCommandIcon?

    /// Its colour; `nil` for the plain one.
    public let color: PCCommandColor?

    /// Most commands kept.
    public static let maxCount = 200

    /// Longest name kept.
    public static let maxNameLength = 200

    /// Creates a command.
    public init(id: String, name: String, asksFirst: Bool, icon: PCCommandIcon? = nil, color: PCCommandColor? = nil) {
        self.id = id
        self.name = name
        self.asksFirst = asksFirst
        self.icon = icon
        self.color = color
    }

    /// Reads what an earlier or a later version kept: a look it does not know is the plain one.
    public init(from decoder: any Decoder) throws {
        let container = try decoder.container(keyedBy: CodingKeys.self)
        id = try container.decode(String.self, forKey: .id)
        name = try container.decode(String.self, forKey: .name)
        asksFirst = try container.decode(Bool.self, forKey: .asksFirst)
        icon = try? container.decodeIfPresent(PCCommandIcon.self, forKey: .icon)
        color = try? container.decodeIfPresent(PCCommandColor.self, forKey: .color)
    }

    /// Reads the PC's list. Entries nobody could tell apart or run are left out.
    /// - Parameter list: Message from the PC.
    public static func list(from list: Fenpo_V1_PcCommandList) -> [PCCommand] {
        var ids: Set<String> = []
        return list.commands.prefix(maxCount).compactMap { command in
            let name = String(command.name.trimmingCharacters(in: .whitespacesAndNewlines).prefix(maxNameLength))
            guard !command.id.isEmpty, !name.isEmpty, ids.insert(command.id).inserted else {
                return nil
            }
            return PCCommand(id: command.id, name: name, asksFirst: command.confirm, icon: PCCommandIcon(rawValue: command.icon), color: PCCommandColor(rawValue: command.color))
        }
    }

    /// Checks the PC's answer to a command.
    /// - Parameter reply: Envelope that answers the request.
    /// - Throws: Why the command did not start.
    public static func check(_ reply: Fenpo_V1_Envelope) throws(FenpoActionError) {
        guard case .pcCommandResult(let result) = reply.body else {
            throw .commandFailed
        }
        switch result.outcome {
        case .started:
            return
        case .unknown:
            throw .commandGone
        case .locked:
            throw .pcLocked
        default:
            throw .commandFailed
        }
    }
}

/// The paired PCs' commands, kept in the App Group so Shortcuts can offer them while the PC is away.
public struct PCCommandStore: @unchecked Sendable {
    /// How the list was kept while there could be only one PC.
    private struct Single: Decodable {
        var pcID: String
        var commands: [PCCommand]
    }

    private static let key = "pcCommands"
    // UserDefaults is documented as safe to use from any thread.
    private let defaults: UserDefaults?

    /// Creates a store.
    /// - Parameter defaults: Where the list is; the App Group's defaults in the app and its extensions.
    public init(defaults: UserDefaults? = UserDefaults(suiteName: FenpoIdentifiers.appGroup)) {
        self.defaults = defaults
    }

    /// The commands of a PC.
    /// - Parameter pcID: The PC; the list of another one is not returned.
    public func load(for pcID: String) -> [PCCommand] {
        stored[pcID] ?? []
    }

    /// Replaces the list.
    /// - Parameters:
    ///   - commands: The PC's whole list.
    ///   - pcID: The PC that sent it.
    /// - Returns: Whether something changed.
    @discardableResult
    public func save(_ commands: [PCCommand], for pcID: String) -> Bool {
        guard load(for: pcID) != commands else {
            return false
        }
        var all = stored
        all[pcID] = commands
        write(all)
        return true
    }

    /// Forgets the list of a PC, with its pairing.
    /// - Parameter pcID: The PC.
    public func remove(_ pcID: String) {
        var all = stored
        all[pcID] = nil
        write(all)
    }

    private func write(_ lists: [String: [PCCommand]]) {
        defaults?.set(try? JSONEncoder().encode(lists), forKey: Self.key)
    }

    private var stored: [String: [PCCommand]] {
        guard let data = defaults?.data(forKey: Self.key) else {
            return [:]
        }
        if let single = try? JSONDecoder().decode(Single.self, from: data) {
            return [single.pcID: single.commands]
        }
        return (try? JSONDecoder().decode([String: [PCCommand]].self, from: data)) ?? [:]
    }
}
