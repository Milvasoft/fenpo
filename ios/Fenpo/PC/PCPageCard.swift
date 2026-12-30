import FenpoCore
import SwiftUI

/// The page that is open on the PC, with a button that opens it here.
struct PCPageCard: View {
    let page: OpenPage
    let open: () -> Void

    var body: some View {
        VStack(alignment: .leading, spacing: 14) {
            HStack(spacing: 12) {
                Image(systemName: page.position == nil ? "safari" : "play.rectangle")
                    .font(.title2)
                    .foregroundStyle(.onAccent)
                    .frame(width: 56, height: 56)
                    .background(.leaf, in: .rect(cornerRadius: 12, style: .continuous))
                    .accessibilityHidden(true)
                VStack(alignment: .leading, spacing: 2) {
                    Text(verbatim: page.title)
                        .font(.headline)
                        .foregroundStyle(.textPrimary)
                        .lineLimit(2)
                    if !page.app.isEmpty {
                        Text(verbatim: page.app)
                            .font(.subheadline)
                            .foregroundStyle(.textSecondary)
                            .lineLimit(1)
                    }
                    if let position = page.positionText {
                        Text("pcPage.position \(position)")
                            .font(.subheadline)
                            .foregroundStyle(.textSecondary)
                            .monospacedDigit()
                    }
                }
                Spacer(minLength: 0)
            }
            .accessibilityElement(children: .combine)
            Button(page.position == nil ? "pcPage.open" : "pcPage.goOn", action: open)
                .buttonStyle(PrimaryPillButtonStyle())
        }
        .padding(16)
        .fenpoCard()
    }
}

#Preview("Light · Türkçe") {
    PCPageCard(page: SampleSession.page) {}.padding().preview(.light, "tr")
}

#Preview("Dark · English") {
    PCPageCard(page: SampleSession.page) {}.padding().preview(.dark, "en")
}
