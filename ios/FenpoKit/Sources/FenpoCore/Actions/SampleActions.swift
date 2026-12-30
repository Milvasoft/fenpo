import Foundation

/// Actions that succeed with sample data, for previews and screenshot scenes.
public struct SampleActions: FenpoActions {
    /// Creates sample actions.
    public init() {
    }

    public func sendText(_ text: String) async throws {
        guard !text.isEmpty else {
            throw FenpoActionError.emptyText
        }
    }

    public func sendClipboard(_ payload: ClipboardPayload) async throws {
        guard !payload.isEmpty else {
            throw FenpoActionError.emptyText
        }
    }

    public func fetchPCClipboard() async throws -> String {
        SampleSession.pairedSnapshot().pcClipboardPreview ?? ""
    }

    public func lockPC() async throws {
    }

    public func openOnPC(_ url: URL) async throws {
    }

    public func pageOnPC() async throws -> OpenPageAnswer {
        .found(SampleSession.page)
    }

    public func sendFiles(_ files: [OutgoingFile]) async throws {
    }

    public func throwPhoto(_ file: OutgoingFile, flick: PhotoFlick, preview: Data) async throws {
    }

    public func reportFocus(_ isActive: Bool) async throws {
    }

    public func reportStorage() async {
    }

    public func presenter(_ command: PresenterCommand) async throws {
    }

    public func wakePC() async throws {
    }

    public func runCommand(_ id: String) async throws {
    }

    public func testConnection() async throws -> ChannelLinks {
        ChannelLinks(bluetooth: true, wifi: true, usb: false)
    }

    public func pcMedia(_ command: PCMediaCommand) async throws {
    }
}
