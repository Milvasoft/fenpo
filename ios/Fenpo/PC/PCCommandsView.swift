import FenpoCore
import SwiftUI

/// The commands the PC's user defined in Fenpo on Windows, one tap each.
struct PCCommandsView: View {
    @Environment(AppModel.self) private var model
    @State private var asking: PCCommand?
    @State private var isAsking = false

    var body: some View {
        Group {
            if model.snapshot.runsCommands == false {
                ContentUnavailableView {
                    Label("commands.unsupported.title", systemImage: "arrow.down.app")
                } description: {
                    Text("commands.unsupported.message")
                }
                .foregroundStyle(.textPrimary)
            } else if model.snapshot.commands.isEmpty {
                ContentUnavailableView {
                    Label("commands.empty.title", systemImage: "terminal")
                } description: {
                    Text("commands.empty.message")
                }
                .foregroundStyle(.textPrimary)
            } else {
                list
            }
        }
        .fenpoScreenBackground()
        .navigationTitle("remote.commands")
        .navigationBarTitleDisplayMode(.inline)
        .confirmationDialog("commands.confirm.title \(asking?.name ?? "")", isPresented: $isAsking, titleVisibility: .visible, presenting: asking) { command in
            Button("commands.confirm.run") {
                run(command)
            }
        } message: { _ in
            Text("commands.confirm.message \(model.snapshot.pc?.name ?? "")")
        }
    }

    private var list: some View {
        ScrollView {
            VStack(spacing: 0) {
                CardRows(separatorInset: 16) {
                    ForEach(model.snapshot.commands) { command in
                        row(command)
                    }
                }
                .padding(.top, 8)
                .disabled(!model.snapshot.isConnected)
                Text(model.snapshot.isConnected ? "commands.hint" : "commands.disconnected")
                    .font(.footnote)
                    .foregroundStyle(.textSecondary)
                    .fixedSize(horizontal: false, vertical: true)
                    .padding(.horizontal, 16)
                    .padding(.top, 6)
                    .frame(maxWidth: .infinity, alignment: .leading)
            }
            .padding(.horizontal, 16)
            .padding(.bottom, 24)
        }
    }

    private func row(_ command: PCCommand) -> some View {
        Button {
            if command.asksFirst {
                asking = command
                isAsking = true
            } else {
                run(command)
            }
        } label: {
            HStack(spacing: 12) {
                Text(verbatim: command.name)
                    .foregroundStyle(model.snapshot.isConnected ? .textPrimary : .textTertiary)
                    .multilineTextAlignment(.leading)
                Spacer(minLength: 0)
                if model.runningCommand == command.id {
                    ProgressView()
                        .controlSize(.small)
                } else {
                    Image(systemName: "play.fill")
                        .font(.footnote)
                        .foregroundStyle(.accent)
                        .accessibilityHidden(true)
                }
            }
            .padding(.horizontal, 16)
            .padding(.vertical, 8)
            .frame(minHeight: 50)
            .contentShape(.rect)
        }
        .buttonStyle(.fenpoRow)
        .disabled(model.runningCommand != nil)
    }

    private func run(_ command: PCCommand) {
        Task { await model.runCommand(command) }
    }
}

#Preview("Light · Türkçe") {
    NavigationStack {
        PCCommandsView()
    }
    .sampleModel()
    .preview(.light, "tr")
}

#Preview("Dark · English") {
    NavigationStack {
        PCCommandsView()
    }
    .sampleModel()
    .preview(.dark, "en")
}
