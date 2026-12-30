import AppIntents
import FenpoApple
import FenpoCore
import SwiftUI
import WidgetKit

/// Timeline entry of the quick actions: the PC's status, or how the last button ended.
struct QuickActionsEntry: TimelineEntry {
    let date: Date
    let status: SharedStatus
    let note: QuickActionNote?
}

/// Shows a button's result for a short time and then the status again.
struct QuickActionsProvider: TimelineProvider {
    func placeholder(in context: Context) -> QuickActionsEntry {
        QuickActionsEntry(date: .now, status: .sample, note: nil)
    }

    func getSnapshot(in context: Context, completion: @escaping (QuickActionsEntry) -> Void) {
        let status = context.isPreview ? SharedStatus.sample : SharedStatusStore().load()
        completion(QuickActionsEntry(date: .now, status: status, note: nil))
    }

    func getTimeline(in context: Context, completion: @escaping (Timeline<QuickActionsEntry>) -> Void) {
        let now = Date.now
        let status = SharedStatusStore().load()
        var entries = [QuickActionsEntry(date: now, status: status, note: nil)]
        if let note = QuickActionNote.load(), note.isCurrent(at: now) {
            entries = [
                QuickActionsEntry(date: now, status: status, note: note),
                QuickActionsEntry(date: note.end, status: status, note: nil),
            ]
        }
        completion(Timeline(entries: entries, policy: .never))
    }
}

/// Clipboard and files in one tap from the Home Screen. "Paste from PC" works without opening Fenpo;
/// iOS lets only an open app read the clipboard or show a picker, so the others open it there.
struct QuickActionsWidget: Widget {
    var body: some WidgetConfiguration {
        StaticConfiguration(kind: "com.fenpo.quickActions", provider: QuickActionsProvider()) { entry in
            QuickActionsView(entry: entry)
                .containerBackground(.card, for: .widget)
        }
        .configurationDisplayName("widget.quick.name")
        .description("widget.quick.description")
        .supportedFamilies([.systemSmall, .systemMedium])
    }
}

struct QuickActionsView: View {
    let entry: QuickActionsEntry

    @Environment(\.widgetFamily) private var family

    var body: some View {
        VStack(alignment: .leading, spacing: 10) {
            header
            if family == .systemSmall {
                Grid(horizontalSpacing: 8, verticalSpacing: 8) {
                    GridRow {
                        sendClipboard
                        paste
                    }
                    GridRow {
                        sendPhotos
                        sendFiles
                    }
                }
            } else {
                HStack(alignment: .top, spacing: 8) {
                    sendClipboard
                    paste
                    sendPhotos
                    sendFiles
                    lastReceived
                }
            }
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading)
    }

    private var header: some View {
        VStack(alignment: .leading, spacing: 1) {
            if let pcName = entry.status.pcName {
                Text(verbatim: pcName)
                    .font(.subheadline.weight(.semibold))
                    .foregroundStyle(.textPrimary)
                    .lineLimit(1)
                    .widgetAccentable()
                if let note = entry.note {
                    Text(Self.text(for: note.outcome))
                        .font(.caption)
                        .foregroundStyle(.textPrimary)
                        .lineLimit(1)
                        .minimumScaleFactor(0.7)
                } else {
                    Text(entry.status.isConnected ? "widget.status.connected" : "widget.status.disconnected")
                        .font(.caption)
                        .foregroundStyle(.textSecondary)
                }
            } else {
                Text("widget.status.notPaired")
                    .font(.subheadline.weight(.semibold))
                    .foregroundStyle(.textPrimary)
                Text("widget.quick.pairFirst")
                    .font(.caption)
                    .foregroundStyle(.textSecondary)
                    .lineLimit(1)
                    .minimumScaleFactor(0.7)
            }
        }
        .accessibilityElement(children: .combine)
    }

    private static func text(for outcome: QuickActionNote.Outcome) -> LocalizedStringKey {
        switch outcome {
        case .pasted:
            "widget.quick.pasted"
        case .nothingFromPC:
            "widget.quick.nothingFromPC"
        case .notConnected:
            "widget.quick.notConnected"
        case .notPaired:
            "widget.status.notPaired"
        case .failed:
            "widget.quick.failed"
        }
    }

    private var sendClipboard: some View {
        Button(intent: SendClipboardToPCIntent()) {
            QuickActionLabel(title: "widget.quick.sendClipboard", systemImage: "doc.on.clipboard", isCompact: family == .systemSmall)
        }
        .buttonStyle(.plain)
    }

    private var paste: some View {
        Button(intent: PasteFromPCIntent()) {
            QuickActionLabel(title: "widget.quick.paste", systemImage: "arrow.down.doc", isCompact: family == .systemSmall)
        }
        .buttonStyle(.plain)
    }

    private var sendPhotos: some View {
        Button(intent: SendPhotosToPCIntent()) {
            QuickActionLabel(title: "widget.quick.sendPhotos", systemImage: "photo", isCompact: family == .systemSmall)
        }
        .buttonStyle(.plain)
    }

    private var sendFiles: some View {
        Button(intent: SendFilesToPCIntent()) {
            QuickActionLabel(title: "widget.quick.sendFiles", systemImage: "doc.badge.arrow.up", isCompact: family == .systemSmall)
        }
        .buttonStyle(.plain)
    }

    private var lastReceived: some View {
        Button(intent: OpenLastReceivedIntent()) {
            QuickActionLabel(title: "widget.quick.lastReceived", systemImage: "tray.and.arrow.down", isCompact: family == .systemSmall)
        }
        .buttonStyle(.plain)
    }
}

/// A button's picture, with its name below where there is room.
private struct QuickActionLabel: View {
    let title: LocalizedStringKey
    let systemImage: String
    let isCompact: Bool

    var body: some View {
        VStack(spacing: 5) {
            Image(systemName: systemImage)
                .font(.system(size: 18, weight: .semibold))
                .foregroundStyle(.accent)
                .frame(maxWidth: .infinity, minHeight: 32, maxHeight: .infinity)
                .background(Color.bloom.opacity(0.14), in: .rect(cornerRadius: 12, style: .continuous))
                .widgetAccentable()
            if !isCompact {
                Text(title)
                    .font(.caption2)
                    .foregroundStyle(.textPrimary)
                    .multilineTextAlignment(.center)
                    .lineLimit(2, reservesSpace: true)
                    .minimumScaleFactor(0.8)
            }
        }
        .contentShape(.rect)
        .accessibilityElement(children: .ignore)
        .accessibilityLabel(Text(title))
    }
}

#Preview("Medium", as: .systemMedium) {
    QuickActionsWidget()
} timeline: {
    QuickActionsEntry(date: .now, status: .sample, note: nil)
    QuickActionsEntry(date: .now, status: .sample, note: QuickActionNote(.pasted))
    QuickActionsEntry(date: .now, status: .unpaired, note: nil)
}

#Preview("Small", as: .systemSmall) {
    QuickActionsWidget()
} timeline: {
    QuickActionsEntry(date: .now, status: .sample, note: QuickActionNote(.notConnected))
}
