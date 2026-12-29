import FenpoCore
import FenpoProtocol
import Foundation
import Testing

struct PCCommandTests {
    func command(_ id: String, _ name: String, confirm: Bool = false) -> Fenpo_V1_PcCommand {
        var command = Fenpo_V1_PcCommand()
        command.id = id
        command.name = name
        command.confirm = confirm
        return command
    }

    @Test
    func readsTheListInThePCsOrder() {
        var list = Fenpo_V1_PcCommandList()
        list.commands = [command("b", " Backup \n"), command("a", "Shut down", confirm: true), command("", "x"), command("c", "  "), command("b", "Twice")]
        #expect(PCCommand.list(from: list) == [
            PCCommand(id: "b", name: "Backup", asksFirst: false),
            PCCommand(id: "a", name: "Shut down", asksFirst: true),
        ])
    }

    @Test(arguments: [
        (.started, nil),
        (.unknown, .commandGone),
        (.failed, .commandFailed),
        (.locked, .pcLocked),
        (.unspecified, .commandFailed),
        (.UNRECOGNIZED(9), .commandFailed),
    ] as [(Fenpo_V1_PcCommandOutcome, FenpoActionError?)])
    func outcomes(outcome: Fenpo_V1_PcCommandOutcome, error: FenpoActionError?) {
        var result = Fenpo_V1_PcCommandResult()
        result.outcome = outcome
        var reply = Fenpo_V1_Envelope()
        reply.body = .pcCommandResult(result)
        #expect(thrown(by: reply) == error)
    }

    @Test
    func anErrorInsteadOfAResultIsAFailure() {
        var reply = Fenpo_V1_Envelope()
        reply.body = .error(Fenpo_V1_Error())
        #expect(thrown(by: reply) == .commandFailed)
    }

    func thrown(by reply: Fenpo_V1_Envelope) -> FenpoActionError? {
        do {
            try PCCommand.check(reply)
            return nil
        } catch {
            return error
        }
    }

    @Test
    func theListBelongsToOnePC() throws {
        let name = "commands-\(UUID().uuidString)"
        let defaults = try #require(UserDefaults(suiteName: name))
        defer {
            defaults.removePersistentDomain(forName: name)
        }
        let store = PCCommandStore(defaults: defaults)
        let commands = [PCCommand(id: "a", name: "Backup", asksFirst: false)]
        #expect(store.load(for: "pc").isEmpty)
        #expect(store.save(commands, for: "pc"))
        #expect(!store.save(commands, for: "pc"))
        #expect(PCCommandStore(defaults: defaults).load(for: "pc") == commands)
        #expect(store.load(for: "other").isEmpty)
        #expect(store.save([], for: "pc"))
        #expect(store.load(for: "pc").isEmpty)
    }
}
