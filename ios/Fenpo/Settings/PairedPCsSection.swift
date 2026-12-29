import FenpoCore
import SwiftUI

/// The paired PCs in Settings, one of them in use, and "Add a PC". With one PC only the last row is there.
struct PairedPCsSection: View {
    @Environment(AppModel.self) private var model
    @State private var pcToRemove: PairedPC?

    var body: some View {
        CardRows {
            if model.snapshot.pcs.count > 1 {
                ForEach(model.snapshot.pcs) { pc in
                    PairedPCRow(pc: pc, isInUse: pc.id == model.snapshot.pc?.id, use: { model.use(pc) }, remove: { pcToRemove = pc })
                }
            }
            Button {
                model.pairingEntry = .scan
            } label: {
                SettingsRowLayout(icon: .symbol("plus"), color: .bloom, title: "pcs.add") {
                    EmptyView()
                }
                .contentShape(.rect)
            }
            .buttonStyle(.fenpoRow)
        }
        .fenpoAnimation(value: model.snapshot.pcs)
        .confirmationDialog(
            "pc.unpair.confirm.title \(pcToRemove?.name ?? "")",
            isPresented: Binding { pcToRemove != nil } set: { isShown in
                if !isShown {
                    pcToRemove = nil
                }
            },
            titleVisibility: .visible,
            presenting: pcToRemove
        ) { pc in
            Button("pc.unpair", role: .destructive) {
                Task { await model.unpair(pc) }
            }
        } message: { _ in
            Text("pcs.remove.message")
        }
    }
}

/// One paired PC: "In use" or a button to use it, and a menu to remove it.
private struct PairedPCRow: View {
    let pc: PairedPC
    let isInUse: Bool
    let use: () -> Void
    let remove: () -> Void

    var body: some View {
        HStack(spacing: 12) {
            IconBadge(icon: .symbol("laptopcomputer"), color: isInUse ? Color.leaf : Color.slate)
            Text(verbatim: pc.name)
                .foregroundStyle(.textPrimary)
                .frame(maxWidth: .infinity, alignment: .leading)
            if isInUse {
                Text("pcs.inUse")
                    .foregroundStyle(.textSecondary)
            } else {
                Button("pcs.use", action: use)
                    .buttonStyle(.borderless)
                    .foregroundStyle(.accent)
                    .accessibilityLabel(Text("pcs.use.accessibility \(pc.name)"))
            }
            Menu {
                Button("pcs.remove", systemImage: "trash", role: .destructive, action: remove)
            } label: {
                Image(systemName: "ellipsis")
                    .foregroundStyle(.textSecondary)
                    .frame(width: 32, height: 44)
                    .contentShape(.rect)
            }
            .accessibilityLabel(Text("pcs.more.accessibility \(pc.name)"))
        }
        .padding(.leading, 16)
        .padding(.trailing, 10)
        .frame(minHeight: 50)
    }
}

#Preview("Light · Türkçe") {
    PairedPCsSection().sampleModel(SampleSession.severalPCs()).padding().fenpoScreenBackground().preview(.light, "tr")
}

#Preview("Dark · English") {
    PairedPCsSection().sampleModel(SampleSession.severalPCs()).padding().fenpoScreenBackground().preview(.dark, "en")
}

#Preview("Light · English, one PC") {
    PairedPCsSection().sampleModel().padding().fenpoScreenBackground().preview(.light, "en")
}
