import FenpoApple
import FenpoCore
import SwiftUI

/// Transfers in progress, then every finished one, newest first. Received files open in Quick Look.
struct TransfersView: View {
    @Environment(AppModel.self) private var model

    var body: some View {
        @Bindable var model = model

        NavigationStack(path: $model.transfersPath) {
            Group {
                if !model.isLoaded {
                    Color.clear
                } else if model.snapshot.transfers.isEmpty && model.snapshot.activeTransfers.isEmpty {
                    ContentUnavailableView {
                        Label("transfers.empty.title", systemImage: "arrow.up.arrow.down")
                    } description: {
                        Text(model.snapshot.pc == nil ? "transfers.empty.notPaired" : "transfers.empty.message")
                    } actions: {
                        if model.snapshot.pc == nil {
                            Button("home.addPC.button") {
                                model.pairingEntry = .scan
                            }
                            .buttonStyle(PrimaryPillButtonStyle())
                            .padding(.horizontal, 40)
                        } else {
                            VStack(spacing: 10) {
                                Button("home.sendPhotos") {
                                    model.sendPhotos()
                                }
                                .buttonStyle(PrimaryPillButtonStyle())
                                Button("transfers.sendFiles") {
                                    model.pickFiles()
                                }
                                .buttonStyle(SecondaryPillButtonStyle())
                            }
                            .padding(.horizontal, 40)
                        }
                    }
                    .foregroundStyle(.textPrimary)
                } else {
                    ScrollView {
                        VStack(spacing: 0) {
                            if !model.snapshot.activeTransfers.isEmpty {
                                SectionCaption(title: "transfers.section.active")
                                CardRows(separatorInset: 64) {
                                    ForEach(model.snapshot.activeTransfers) { transfer in
                                        ActiveTransferRow(transfer: transfer)
                                    }
                                }
                            }
                            if !model.snapshot.transfers.isEmpty {
                                SectionCaption(title: "transfers.section.done")
                                CardRows(separatorInset: 64) {
                                    ForEach(model.snapshot.transfers) { record in
                                        NavigationLink(value: TransferRoute(id: record.id)) {
                                            TransferRow(record: record)
                                                .contentShape(.rect)
                                        }
                                        .buttonStyle(.fenpoRow)
                                    }
                                }
                            }
                        }
                        .padding(.horizontal, 16)
                        .padding(.bottom, 24)
                        .fenpoAnimation(value: model.snapshot.activeTransfers.map(\.id))
                        .fenpoAppear(0)
                    }
                    .refreshable {
                        await model.refresh()
                    }
                }
            }
            .fenpoScreenBackground()
            .navigationDestination(for: TransferRoute.self) { route in
                TransferDetailView(recordID: route.id, opensFile: route.opensFile)
            }
            .tabHeader("tab.transfers") {
                HStack(spacing: 8) {
                    GlassCircleButton(systemImage: "doc.badge.plus", label: "transfers.sendFiles") {
                        model.pickFiles()
                    }
                    GlassCircleButton(systemImage: "photo.badge.plus", label: "home.sendPhotos") {
                        model.sendPhotos()
                    }
                }
                .disabled(model.snapshot.pc == nil)
            }
        }
    }
}

/// A transfer still moving: file, direction, progress bar and sizes.
struct ActiveTransferRow: View {
    let transfer: ActiveTransfer

    @Environment(AppModel.self) private var model

    var body: some View {
        HStack(spacing: 4) {
            status
                .accessibilityElement(children: .combine)
            if transfer.canPause || transfer.isPaused {
                Button {
                    Task { await model.pauseTransfer(transfer) }
                } label: {
                    Image(systemName: transfer.isPaused ? "play.fill" : "pause.fill")
                        .font(.footnote.weight(.semibold))
                        .foregroundStyle(transfer.isPaused ? Color.bloom : Color.textSecondary)
                        .frame(width: 44, height: 44)
                        .contentShape(.rect)
                }
                .buttonStyle(.fenpoPress)
                .accessibilityLabel(Text(transfer.isPaused ? "transfer.resume" : "transfer.pause"))
            }
            Button {
                Task { await model.cancelTransfer(transfer.id) }
            } label: {
                Image(systemName: "xmark")
                    .font(.footnote.weight(.semibold))
                    .foregroundStyle(.textSecondary)
                    .frame(width: 44, height: 44)
                    .contentShape(.rect)
            }
            .buttonStyle(.fenpoPress)
            .accessibilityLabel("transfer.cancel")
        }
        .padding(.leading, 16)
        .padding(.trailing, 6)
        .padding(.vertical, 11)
    }

    private var status: some View {
        HStack(spacing: 12) {
            Image(systemName: transfer.direction == .toPC ? "arrow.up" : "arrow.down")
                .font(.system(size: 16, weight: .semibold))
                .foregroundStyle(.onAccent)
                .frame(width: 36, height: 36)
                .background(.dusk, in: .rect(cornerRadius: 9, style: .continuous))
                .accessibilityHidden(true)
            VStack(alignment: .leading, spacing: 4) {
                title
                    .font(.body.weight(.medium))
                    .foregroundStyle(.textPrimary)
                    .lineLimit(1)
                    .truncationMode(.middle)
                ProgressView(value: transfer.fraction)
                    .tint(transfer.isPaused ? Color.slate : Color.bloom)
                    .fenpoAnimation(value: transfer.fraction)
                Text("transfer.progress \(sizeText(transfer.bytesDone)) \(sizeText(transfer.totalBytes))")
                    .font(.caption)
                    .foregroundStyle(.textSecondary)
                if transfer.isBackup {
                    Text("transfer.backup")
                        .font(.caption)
                        .foregroundStyle(.textSecondary)
                }
                if transfer.isPaused {
                    Text("transfer.paused")
                        .font(.caption)
                        .foregroundStyle(.textSecondary)
                } else if transfer.isWaiting {
                    Text("transfer.waiting")
                        .font(.caption)
                        .foregroundStyle(.textSecondary)
                }
            }
        }
    }

    private var title: Text {
        if transfer.fileCount == 1 {
            Text(verbatim: transfer.firstFileName)
        } else {
            Text("transfer.files \(transfer.fileCount)")
        }
    }

    private func sizeText(_ bytes: UInt64) -> String {
        ByteCountFormatter.string(fromByteCount: Int64(bytes), countStyle: .file)
    }
}

#Preview("Light · Türkçe") {
    TransfersView().sampleModel().preview(.light, "tr")
}

#Preview("Dark · English") {
    TransfersView().sampleModel().preview(.dark, "en")
}

#Preview("Light · English, empty") {
    TransfersView().sampleModel(paired: false).preview(.light, "en")
}

#Preview("Dark · Türkçe, empty") {
    TransfersView().sampleModel(paired: false).preview(.dark, "tr")
}
