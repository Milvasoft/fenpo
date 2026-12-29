import FenpoApple
import FenpoCore
import SwiftUI

/// Makes the diagnostic report, shows all of it and lets the user share it. Fenpo sends it nowhere.
struct DiagnosticReportView: View {
    @Environment(AppModel.self) private var model
    @State private var text: String?
    @State private var file: URL?

    var body: some View {
        ScrollView {
            VStack(spacing: 0) {
                VStack(alignment: .leading, spacing: 10) {
                    Text("report.message")
                        .foregroundStyle(.textPrimary)
                    Text("report.privacy")
                        .foregroundStyle(.textSecondary)
                }
                .font(.subheadline)
                .fixedSize(horizontal: false, vertical: true)
                .frame(maxWidth: .infinity, alignment: .leading)
                .padding(16)
                .fenpoCard()
                .padding(.top, 8)

                if let file {
                    ShareLink(item: file) {
                        Label("report.share", systemImage: "square.and.arrow.up")
                    }
                    .buttonStyle(PrimaryPillButtonStyle())
                    .padding(.top, 16)
                }

                SectionCaption(title: "report.section.content")
                Group {
                    if let text {
                        // Lazy: a long log would take seconds as one text.
                        LazyVStack(alignment: .leading, spacing: 2) {
                            ForEach(Array(text.split(separator: "\n", omittingEmptySubsequences: false).enumerated()), id: \.offset) { _, line in
                                Text(verbatim: line.isEmpty ? " " : String(line))
                            }
                        }
                        .font(.caption2.monospaced())
                        .foregroundStyle(.textSecondary)
                    } else {
                        ProgressView()
                            .frame(maxWidth: .infinity)
                    }
                }
                .padding(16)
                .fenpoCard()
            }
            .padding(.horizontal, 16)
            .padding(.bottom, 24)
        }
        .fenpoScreenBackground()
        .navigationTitle("settings.report")
        .navigationBarTitleDisplayMode(.inline)
        .task {
            let report = await model.diagnosticReport()
            let (text, file) = await Self.write(report)
            self.text = text
            self.file = file
        }
    }

    /// Reads and cleans the log, which takes a moment, outside the main thread.
    /// - Parameter report: The facts and the names to take out.
    /// - Returns: The text, and a temporary file with it to share.
    private nonisolated static func write(_ report: DiagnosticReport) async -> (String, URL?) {
        let text = report.text(log: FenpoLog.file.read())
        let url = FileManager.default.temporaryDirectory.appendingPathComponent("Fenpo report.txt")
        do {
            try text.write(to: url, atomically: true, encoding: .utf8)
            return (text, url)
        } catch {
            return (text, nil)
        }
    }
}

#Preview("Light · Türkçe") {
    NavigationStack { DiagnosticReportView() }.sampleModel().preview(.light, "tr")
}

#Preview("Dark · English") {
    NavigationStack { DiagnosticReportView() }.sampleModel().preview(.dark, "en")
}
