import AppIntents
import FenpoApple
import FenpoCore
import Foundation

/// A command the PC's user defined, for the picker in Shortcuts. The list is the one the active PC sent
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
        // Also those of the other PCs: a shortcut keeps its command while another PC is used, and
        // running it says so.
        PairedPCStore().list().pcs
            .flatMap { PCCommandStore().load(for: $0.pcID) }
            .filter { identifiers.contains($0.id) }
            .map(PCCommandEntity.init)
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
        if command.asksFirst {
            try await requestConfirmation(dialog: "intent.command.confirm \(command.name)")
        }
        let id = command.id
        try await IntentSupport.run("RunCommand") { try await $0.runCommand(id) }
        return .result(dialog: "intent.command.done \(command.name)")
    }
}
