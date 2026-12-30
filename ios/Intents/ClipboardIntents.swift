import AppIntents
import FenpoApple
import FenpoCore
import Foundation
import UIKit

// Compiled into both the app and the widget extension (controls need the intent in both). In the app
// `FenpoActionsRegistry` holds the channels; in the extension an intent opens a short Wi-Fi connection.

/// Sends text to the PC's clipboard. With "Get Clipboard" before it, a Shortcut sends the clipboard
/// without opening Fenpo (RESEARCH §5).
struct SendTextToPCIntent: AppIntent {
    static let title: LocalizedStringResource = "intent.sendText.title"
    static let description = IntentDescription("intent.sendText.description")

    @Parameter(title: "intent.sendText.parameter")
    var text: String

    func perform() async throws -> some IntentResult & ProvidesDialog {
        let text = self.text
        try await IntentSupport.run("SendText") { try await $0.sendText(text) }
        return .result(dialog: "intent.sendText.done")
    }
}

/// Sends the iPhone's clipboard: text, a link or an image. iOS only lets the foreground app read the
/// pasteboard, so this opens Fenpo; for the Control Center, the Action button and Siri. Back Tap
/// without opening Fenpo uses a shortcut with "Get Clipboard" and `SendTextToPCIntent` instead.
struct SendClipboardToPCIntent: AppIntent {
    static let title: LocalizedStringResource = "intent.sendClipboard.title"
    static let description = IntentDescription("intent.sendClipboard.description")
    static let openAppWhenRun = true
    static let authenticationPolicy = IntentAuthenticationPolicy.requiresAuthentication

    @MainActor
    func perform() async throws -> some IntentResult & ProvidesDialog {
        guard let payload = PhoneClipboard.read() else {
            throw FenpoActionError.emptyText
        }
        try await IntentSupport.run("SendClipboard") { try await $0.sendClipboard(payload) }
        PhoneClipboard.markHandled()
        return .result(dialog: "intent.sendText.done")
    }
}

/// Puts the PC's latest clipboard text on the iPhone and returns it, so a Shortcut can use it too.
struct PasteFromPCIntent: AppIntent {
    static let title: LocalizedStringResource = "intent.pasteFromPC.title"
    static let description = IntentDescription("intent.pasteFromPC.description")
    static let authenticationPolicy = IntentAuthenticationPolicy.requiresAuthentication

    @MainActor
    func perform() async throws -> some IntentResult & ReturnsValue<String> & ProvidesDialog {
        let text: String
        do {
            text = try await IntentSupport.run("PasteFromPC") { try await $0.fetchPCClipboard() }
        } catch {
            QuickActionNote(error).save()
            throw error
        }
        let pasteboard = UIPasteboard.general
        let before = pasteboard.changeCount
        pasteboard.string = text
        PhoneClipboard.markHandled()
        QuickActionNote(.pasted).save()
        // UIApplication is unavailable in the widget extension, which compiles this file too.
        IntentSupport.log.info("Paste from PC wrote \(text.count) characters, changeCount \(before) -> \(pasteboard.changeCount)")
        return .result(value: text, dialog: "intent.pasteFromPC.done")
    }
}

/// Locks the PC's Windows session.
struct LockPCIntent: AppIntent {
    static let title: LocalizedStringResource = "intent.lockPC.title"
    static let description = IntentDescription("intent.lockPC.description")

    func perform() async throws -> some IntentResult & ProvidesDialog {
        try await IntentSupport.run("LockPC") { try await $0.lockPC() }
        return .result(dialog: "intent.lockPC.done")
    }
}

/// Wakes the PC from sleep, over Wi-Fi.
struct WakePCIntent: AppIntent {
    static let title: LocalizedStringResource = "intent.wakePC.title"
    static let description = IntentDescription("intent.wakePC.description")

    func perform() async throws -> some IntentResult & ProvidesDialog {
        try await IntentSupport.run("WakePC") { try await $0.wakePC() }
        return .result(dialog: "intent.wakePC.done")
    }
}

/// Shared helpers of the intents.
enum IntentSupport {
    static let log = FenpoLog("Intents")

    /// Asks something of the PC: through the app's channels in the app, over a short Wi-Fi connection
    /// in the widget extension. Logs which process the intent ran in, an open question for device tests.
    /// - Parameters:
    ///   - name: The intent, for the log.
    ///   - work: What to ask.
    static func run<T: Sendable>(_ name: String, _ work: @Sendable (any FenpoActions) async throws -> T) async throws -> T {
        let isExtension = Bundle.main.bundlePath.hasSuffix(".appex")
        log.info("\(name) runs in the \(isExtension ? "widget extension" : "app") process")
        if isExtension, FenpoActionsRegistry.shared.current == nil {
            return try await LiveFenpoActions.once(work)
        }
        return try await work(try FenpoActionsRegistry.shared.require())
    }
}

extension FenpoActionError: @retroactive CustomLocalizedStringResourceConvertible {
    /// User-facing message: what happened and how to fix it.
    public var localizedStringResource: LocalizedStringResource {
        switch self {
        case .notPaired:
            "action.error.notPaired"
        case .notConnected:
            "action.error.notConnected"
        case .tooLargeForBluetooth:
            "action.error.tooLarge"
        case .emptyText:
            "action.error.emptyText"
        case .nothingFromPC:
            "action.error.nothingFromPC"
        case .unavailableHere:
            "action.error.unavailableHere"
        case .unsupportedByPC:
            "action.error.unsupportedByPC"
        case .declinedByPC:
            "action.error.declinedByPC"
        case .transferFailed:
            "action.error.transferFailed"
        case .cancelled:
            "action.error.cancelled"
        case .paused:
            "action.error.paused"
        case .wakeNotSetUp:
            "action.error.wakeNotSetUp"
        case .commandGone:
            "action.error.commandGone"
        case .commandFailed:
            "action.error.commandFailed"
        case .pcLocked:
            "action.error.pcLocked"
        case .sharingOff:
            "action.error.sharingOff"
        case .pcChanged:
            "action.error.pcChanged"
        }
    }
}

/// Opens a link on the PC ("Open on PC"). In Shortcuts, "Show in Share Sheet" puts it in the share menu.
struct OpenOnPCIntent: AppIntent {
    static let title: LocalizedStringResource = "intent.openOnPC.title"
    static let description = IntentDescription("intent.openOnPC.description")

    @Parameter(title: "intent.openOnPC.parameter")
    var url: URL

    func perform() async throws -> some IntentResult & ProvidesDialog {
        let link = url
        try await IntentSupport.run("OpenOnPC") { try await $0.openOnPC(link) }
        return .result(dialog: "intent.openOnPC.done")
    }
}
