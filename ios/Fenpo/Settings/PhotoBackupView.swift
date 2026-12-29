import FenpoApple
import FenpoCore
import SwiftUI
import UIKit

/// The photo backup: its switch, what it does and does not do, and where it stands.
struct PhotoBackupView: View {
    @Environment(AppModel.self) private var model
    @Environment(\.openURL) private var openURL
    @State private var isOn = false
    @State private var isChanging = false

    var body: some View {
        ScrollView {
            VStack(spacing: 0) {
                CardRows {
                    ToggleRow(icon: .symbol("photo.badge.arrow.down"), color: .leaf, title: "photoBackup.toggle", isOn: $isOn)
                        .disabled(isChanging || model.snapshot.pc == nil)
                }
                .padding(.top, 8)
                note("photoBackup.explanation")
                note("photoBackup.ios")

                SectionCaption(title: "photoBackup.section.status")
                statusCard
            }
            .padding(.horizontal, 16)
            .padding(.bottom, 24)
        }
        .fenpoScreenBackground()
        .navigationTitle("settings.photoBackup")
        .navigationBarTitleDisplayMode(.inline)
        .onAppear {
            isOn = status.phase != .off
        }
        .onChange(of: isOn) { _, isOn in
            guard isOn != (status.phase != .off) else {
                return
            }
            isChanging = true
            Task {
                self.isOn = await model.setPhotoBackup(isOn)
                isChanging = false
            }
        }
    }

    private var status: PhotoBackupStatus {
        model.photoBackupStatus
    }

    private var statusCard: some View {
        VStack(alignment: .leading, spacing: 6) {
            HStack(spacing: 8) {
                Text(title)
                    .font(.body.weight(.medium))
                    .foregroundStyle(.textPrimary)
                if status.phase == .running {
                    ProgressView()
                        .controlSize(.small)
                }
            }
            if let hint {
                Text(hint)
            }
            if status.phase == .needsAccess {
                Button("common.openSettings") {
                    if let url = URL(string: UIApplication.openSettingsURLString) {
                        openURL(url)
                    }
                }
                .font(.subheadline.weight(.semibold))
                .foregroundStyle(.accent)
                .frame(minHeight: 44)
            }
            if status.savedCount > 0 {
                Text("photoBackup.saved \(status.savedCount)")
            }
            if let lastSavedAt = status.lastSavedAt {
                Text("photoBackup.last \(lastSavedAt.formatted(.relative(presentation: .named)))")
            }
            if status.skippedCount > 0 {
                Text("photoBackup.skipped \(status.skippedCount)")
            }
        }
        .font(.footnote)
        .foregroundStyle(.textSecondary)
        .fixedSize(horizontal: false, vertical: true)
        .padding(16)
        .frame(maxWidth: .infinity, alignment: .leading)
        .fenpoCard()
    }

    private var title: LocalizedStringKey {
        switch status.phase {
        case .off:
            "photoBackup.off"
        case .needsAccess:
            "photoBackup.needsAccess"
        case .unsupportedByPC:
            "photoBackup.unsupported"
        case .declinedByPC:
            "photoBackup.declined"
        case .running:
            "photoBackup.running"
        case .waiting:
            "photoBackup.waiting \(status.pendingCount)"
        case .upToDate:
            "photoBackup.upToDate"
        }
    }

    private var hint: LocalizedStringKey? {
        switch status.phase {
        case .off:
            model.snapshot.pc == nil ? "photoBackup.off.noPC" : nil
        case .needsAccess:
            "photoBackup.needsAccess.hint"
        case .unsupportedByPC:
            "photoBackup.unsupported.hint"
        case .declinedByPC:
            "photoBackup.declined.hint"
        case .waiting:
            "photoBackup.waiting.hint"
        case .running, .upToDate:
            nil
        }
    }

    private func note(_ text: LocalizedStringKey) -> some View {
        Text(text)
            .font(.footnote)
            .foregroundStyle(.textSecondary)
            .fixedSize(horizontal: false, vertical: true)
            .padding(.horizontal, 16)
            .padding(.top, 6)
            .frame(maxWidth: .infinity, alignment: .leading)
    }
}

#Preview("Light · Türkçe") {
    NavigationStack {
        PhotoBackupView()
    }
    .sampleModel()
    .preview(.light, "tr")
}

#Preview("Dark · English") {
    NavigationStack {
        PhotoBackupView()
    }
    .sampleModel()
    .preview(.dark, "en")
}
