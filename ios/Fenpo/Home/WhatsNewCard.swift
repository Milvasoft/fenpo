import FenpoCore
import SwiftUI

/// What the last update brought, on Home until the user closes it.
struct WhatsNewCard: View {
    let close: () -> Void

    var body: some View {
        VStack(alignment: .leading, spacing: 14) {
            Text("whatsNew.title")
                .font(.headline)
                .foregroundStyle(.textPrimary)
                .accessibilityAddTraits(.isHeader)
            VStack(alignment: .leading, spacing: 12) {
                item("display", "whatsNew.pcScreen")
                item("display.2", "whatsNew.extraScreen")
                item("headphones", "whatsNew.pcSound")
                item("mic", "whatsNew.phoneMic")
                item("gamecontroller", "whatsNew.pad")
                item("photo.stack", "whatsNew.throw")
                item("safari", "whatsNew.goOn")
                item("wifi", "whatsNew.staysConnected")
                item("video", "whatsNew.camera4K")
                item("note.text", "whatsNew.notes")
                item("laptopcomputer.and.arrow.down", "whatsNew.pcs")
                item("pause.circle", "whatsNew.pause")
                item("square.grid.2x2", "whatsNew.board")
            }
            Button("whatsNew.close", action: close)
                .buttonStyle(SecondaryPillButtonStyle())
        }
        .padding([.horizontal, .top], 18)
        .padding(.bottom, 6)
        .frame(maxWidth: .infinity, alignment: .leading)
        .fenpoCard()
    }

    private func item(_ systemImage: String, _ text: LocalizedStringKey) -> some View {
        HStack(alignment: .firstTextBaseline, spacing: 12) {
            Image(systemName: systemImage)
                .foregroundStyle(.accent)
                .frame(width: 24)
                .accessibilityHidden(true)
            Text(text)
                .font(.subheadline)
                .foregroundStyle(.textSecondary)
                .fixedSize(horizontal: false, vertical: true)
        }
    }
}

#Preview("Light · Türkçe") {
    WhatsNewCard {}.padding().preview(.light, "tr")
}

#Preview("Dark · English") {
    WhatsNewCard {}.padding().preview(.dark, "en")
}
