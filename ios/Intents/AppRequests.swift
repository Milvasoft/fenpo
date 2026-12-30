import AppIntents
import Observation

/// What an intent asks of the app's screen after it opened the app: the widget's buttons lead
/// straight to a picker or a file. Set and read in the app process only.
@MainActor
@Observable
final class AppRequests {
    /// A place in the app.
    enum Request {
        case sendPhotos
        case sendFiles
        case lastReceivedFile
        case pageOnPC
    }

    static let shared = AppRequests()

    /// Waits until the app's window is there.
    var pending: Request?

    private init() {
    }
}

/// Opens the photo picker; what is picked goes to the PC.
struct SendPhotosToPCIntent: AppIntent {
    static let title: LocalizedStringResource = "intent.sendPhotos.title"
    static let description = IntentDescription("intent.sendPhotos.description")
    static let openAppWhenRun = true

    @MainActor
    func perform() async throws -> some IntentResult {
        AppRequests.shared.pending = .sendPhotos
        return .result()
    }
}

/// Opens the file picker; what is picked goes to the PC.
struct SendFilesToPCIntent: AppIntent {
    static let title: LocalizedStringResource = "intent.sendFiles.title"
    static let description = IntentDescription("intent.sendFiles.description")
    static let openAppWhenRun = true

    @MainActor
    func perform() async throws -> some IntentResult {
        AppRequests.shared.pending = .sendFiles
        return .result()
    }
}

/// Opens the page that is open on the PC. Fenpo comes to the front for it: iOS opens an address only from there.
struct OpenPageFromPCIntent: AppIntent {
    static let title: LocalizedStringResource = "intent.pageFromPC.title"
    static let description = IntentDescription("intent.pageFromPC.description")
    static let openAppWhenRun = true

    @MainActor
    func perform() async throws -> some IntentResult {
        AppRequests.shared.pending = .pageOnPC
        return .result()
    }
}

/// Opens the file the PC sent last.
struct OpenLastReceivedIntent: AppIntent {
    static let title: LocalizedStringResource = "intent.lastReceived.title"
    static let description = IntentDescription("intent.lastReceived.description")
    static let openAppWhenRun = true

    @MainActor
    func perform() async throws -> some IntentResult {
        AppRequests.shared.pending = .lastReceivedFile
        return .result()
    }
}
