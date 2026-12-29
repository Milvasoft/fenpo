import AppIntents
import FenpoApple
import FenpoCore
import Foundation

/// A command the PC's user defined, for the picker in Shortcuts. The list is the one the PC sent
/// last, so a shortcut can be made while the PC is away.
struct PCCommandEntity: AppEntity {
    static let typeDisplayRepresentation = TypeDisplayRepresentation(name: "intent.command.type")
    static let defaultQuery = PCCommandQuery()

    let id: String
    let name: String
    let asksFirst: Bool

    var displayRepresentation: DisplayRepresentation {
        DisplayRepresentation(title: "\(name)")
    }

    /// Creates the entity.
    /// - Parameter command: Command from the PC's list.
    init(_ command: PCCommand) {
        id = command.id
        name = command.name
        asksFirst = command.asksFirst
    }
}

/// Finds the PC's commands for Shortcuts.
struct PCCommandQuery: EntityQuery {
    func entities(for identifiers: [String]) async throws -> [PCCommandEntity] {
        Self.commands.filter { identifiers.contains($0.id) }
    }

    func suggestedEntities() async throws -> [PCCommandEntity] {
        Self.commands
    }

    private static var commands: [PCCommandEntity] {
        guard let pcID = PairedPCStore().load()?.pcID else {
            return []
        }
        return PCCommandStore().load(for: pcID).map(PCCommandEntity.init)
    }
}

/// Runs a command on the PC. Needs an unlocked iPhone, and asks first when the PC's user wants that.
struct RunPCCommandIntent: AppIntent {
    static let title: LocalizedStringResource = "intent.command.title"
    static let description = IntentDescription("intent.command.description")
    static let authenticationPolicy = IntentAuthenticationPolicy.requiresAuthentication

    @Parameter(title: "intent.command.parameter")
    var command: PCCommandEntity

    static var parameterSummary: some ParameterSummary {
        Summary("intent.command.summary \(\.$command)")
    }

    func perform() async throws -> some IntentResult & ProvidesDialog {
        let actions = try IntentSupport.actions(for: Self.self)
        if command.asksFirst {
            try await requestConfirmation(dialog: "intent.command.confirm \(command.name)")
        }
        try await actions.runCommand(command.id)
        return .result(dialog: "intent.command.done \(command.name)")
    }
}
