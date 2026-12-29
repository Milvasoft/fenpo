import FenpoCore
import SwiftUI

/// The commands the PC's user defined in Fenpo on Windows, one tap each.
struct PCCommandsView: View {
    @Environment(AppModel.self) private var model
    @State private var asking: PCCommand?
    @State private var isAsking = false
    /// Three in a row, fewer with larger text.
    @ScaledMetric private var buttonWidth: CGFloat = 104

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
                board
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

    private var board: some View {
        ScrollView {
            VStack(spacing: 0) {
                LazyVGrid(columns: [GridItem(.adaptive(minimum: buttonWidth), spacing: 12, alignment: .top)], spacing: 12) {
                    ForEach(model.snapshot.commands) { command in
                        button(command)
                    }
                }
                .padding(.top, 8)
                .disabled(!model.snapshot.isConnected)
                .opacity(model.snapshot.isConnected ? 1 : 0.5)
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

    private func button(_ command: PCCommand) -> some View {
        Button {
            if command.asksFirst {
                asking = command
                isAsking = true
            } else {
                run(command)
            }
        } label: {
            PCCommandLabel(command: command, isRunning: model.runningCommand == command.id)
        }
        .buttonStyle(.fenpoPress)
        .disabled(model.runningCommand != nil)
    }

    private func run(_ command: PCCommand) {
        Task { await model.runCommand(command) }
    }
}

/// A command as a button of the board: its picture, its colour and its name.
private struct PCCommandLabel: View {
    let command: PCCommand
    let isRunning: Bool

    var body: some View {
        VStack(alignment: .leading, spacing: 10) {
            ZStack {
                if isRunning {
                    ProgressView()
                        .tint(Color.onAccent)
                } else {
                    Image(systemName: (command.icon ?? .terminal).systemImage)
                        .font(.system(size: 20, weight: .semibold))
                        .foregroundStyle(.onAccent)
                }
            }
            .frame(width: 44, height: 44)
            .background(tint.gradient, in: .rect(cornerRadius: 14, style: .continuous))
            .accessibilityHidden(true)
            Text(verbatim: command.name)
                .font(.subheadline.weight(.medium))
                .foregroundStyle(.textPrimary)
                .lineLimit(3)
                .multilineTextAlignment(.leading)
            Spacer(minLength: 0)
        }
        .padding(14)
        .frame(maxWidth: .infinity, minHeight: 124, alignment: .topLeading)
        .background(tint.opacity(0.14), in: .rect(cornerRadius: 24, style: .continuous))
        .fenpoCard(cornerRadius: 24)
        .contentShape(.rect(cornerRadius: 24, style: .continuous))
    }

    private var tint: Color {
        command.color?.color ?? .dusk
    }
}

extension PCCommandIcon {
    /// The system's symbol for it.
    var systemImage: String {
        switch self {
        case .terminal: "terminal"
        case .play: "play.fill"
        case .stop: "stop.fill"
        case .folder: "folder.fill"
        case .globe: "globe"
        case .music: "music.note"
        case .volume: "speaker.wave.2.fill"
        case .mic: "mic.fill"
        case .screen: "display"
        case .lock: "lock.fill"
        case .moon: "moon.fill"
        case .power: "power"
        case .camera: "camera.fill"
        case .game: "gamecontroller.fill"
        case .mail: "envelope.fill"
        case .chat: "bubble.left.fill"
        case .code: "chevron.left.forwardslash.chevron.right"
        case .print: "printer.fill"
        case .star: "star.fill"
        case .home: "house.fill"
        case .light: "lightbulb.fill"
        case .keyboard: "keyboard"
        }
    }
}

extension PCCommandColor {
    /// The colour, close to the one on the PC.
    var color: Color {
        switch self {
        case .pink: .bloom
        case .orange: .orange
        case .green: .leaf
        case .blue: .blue
        case .indigo: .indigo
        case .violet: .purple
        case .slate: .slate
        case .amber: Color.yellow.mix(with: .brown, by: 0.4)
        }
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
