import SwiftUI

/// Something the user should fix, with how and, where Fenpo can help, a button.
struct NoticeBanner: View {
    let title: LocalizedStringResource
    let message: Text
    var actionTitle: LocalizedStringResource?
    /// The action runs: the button waits and shows it.
    var isBusy = false
    var action: () -> Void = {}

    var body: some View {
        HStack(alignment: .top, spacing: 10) {
            Image(systemName: "exclamationmark.circle")
                .font(.subheadline)
                .foregroundStyle(.accent)
                .accessibilityHidden(true)
            VStack(alignment: .leading, spacing: 2) {
                VStack(alignment: .leading, spacing: 2) {
                    Text(title)
                        .font(.subheadline.weight(.semibold))
                    message
                        .font(.footnote)
                }
                .fixedSize(horizontal: false, vertical: true)
                .accessibilityElement(children: .combine)
                if let actionTitle {
                    Button(action: action) {
                        HStack(spacing: 8) {
                            Text(actionTitle)
                                .font(.subheadline.weight(.semibold))
                                .foregroundStyle(.accent)
                            if isBusy {
                                ProgressView()
                                    .controlSize(.small)
                            }
                        }
                        .frame(minHeight: 44)
                        .contentShape(.rect)
                    }
                    .buttonStyle(.plain)
                    .disabled(isBusy)
                }
            }
            .foregroundStyle(.textPrimary)
        }
        .padding(.horizontal, 14)
        .padding(.top, 12)
        .padding(.bottom, actionTitle == nil ? 12 : 2)
        .frame(maxWidth: .infinity, alignment: .leading)
        .background(Color.bloom.opacity(0.1), in: .rect(cornerRadius: 18, style: .continuous))
    }
}
