import FenpoProtocol
import Foundation

/// A command the PC's user defined in Fenpo on Windows. The iPhone knows its name only; what it does
/// stays on the PC.
public struct PCCommand: Codable, Equatable, Hashable, Identifiable, Sendable {
    /// Stable while the command exists.
    public let id: String

    /// What the user called it.
    public let name: String

    /// The user wants to be asked first.
    public let asksFirst: Bool

    /// Creates a command.
    public init(id: String, name: String, asksFirst: Bool) {
        self.id = id
        self.name = name
        self.asksFirst = asksFirst
    }

    /// Reads the PC's list. Entries nobody could tell apart or run are left out.
    /// - Parameter list: Message from the PC.
    public static func list(from list: Fenpo_V1_PcCommandList) -> [PCCommand] {
        var ids: Set<String> = []
        return list.commands.compactMap { command in
            let name = command.name.trimmingCharacters(in: .whitespacesAndNewlines)
            guard !command.id.isEmpty, !name.isEmpty, ids.insert(command.id).inserted else {
                return nil
            }
            return PCCommand(id: command.id, name: name, asksFirst: command.confirm)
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

/// The paired PC's commands, kept in the App Group so Shortcuts can offer them while the PC is away.
public struct PCCommandStore: @unchecked Sendable {
    private struct Stored: Codable {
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
        guard let stored, stored.pcID == pcID else {
            return []
        }
        return stored.commands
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
        defaults?.set(try? JSONEncoder().encode(Stored(pcID: pcID, commands: commands)), forKey: Self.key)
        return true
    }

    /// Forgets the list, with the pairing.
    public func remove() {
        defaults?.removeObject(forKey: Self.key)
    }

    private var stored: Stored? {
        defaults?.data(forKey: Self.key).flatMap { try? JSONDecoder().decode(Stored.self, from: $0) }
    }
}
