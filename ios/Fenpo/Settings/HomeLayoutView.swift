import FenpoCore
import SwiftUI

/// Order and visibility of the home screen's cards and shortcuts. Buttons move a row, so it works without dragging
/// and with VoiceOver.
struct HomeLayoutView: View {
    @AppStorage(HomeSection.storageKey, store: UserDefaults(suiteName: FenpoIdentifiers.appGroup))
    private var sections = Arrangement<HomeSection>()

    @AppStorage(HomeAction.storageKey, store: UserDefaults(suiteName: FenpoIdentifiers.appGroup))
    private var actions = Arrangement<HomeAction>()

    var body: some View {
        ScrollView {
            VStack(spacing: 0) {
                SectionCaption(title: "homeLayout.cards")
                ArrangedRows(arrangement: $sections, look: \.look)
                // With their card hidden there is nothing to see of the shortcuts.
                if sections.shown.contains(.quickActions) {
                    SectionCaption(title: "homeLayout.actions")
                    ArrangedRows(arrangement: $actions, look: \.look)
                }
                Text("homeLayout.note")
                    .font(.footnote)
                    .foregroundStyle(.textSecondary)
                    .padding(.horizontal, 16)
                    .padding(.top, 6)
                    .frame(maxWidth: .infinity, alignment: .leading)
            }
            .padding(.horizontal, 16)
            .padding(.bottom, 24)
        }
        .fenpoScreenBackground()
        .navigationTitle("settings.homeLayout")
        .navigationBarTitleDisplayMode(.inline)
    }
}

/// How an item of an arranged list looks, in its row and on the home screen.
struct ArrangedLook {
    let title: LocalizedStringKey
    let icon: FenpoIcon
    let color: Color
}

/// The rows of one list: up, down and whether it shows.
private struct ArrangedRows<Item: Arrangeable>: View {
    @Binding var arrangement: Arrangement<Item>
    let look: (Item) -> ArrangedLook

    @Environment(\.accessibilityReduceMotion) private var reduceMotion

    var body: some View {
        CardRows {
            ForEach(arrangement.entries, id: \.item) { entry in
                let row = look(entry.item)
                SettingsRowLayout(icon: row.icon, color: row.color, title: row.title) {
                    HStack(spacing: 0) {
                        moveButton(entry.item, up: true, title: row.title)
                        moveButton(entry.item, up: false, title: row.title)
                    }
                    Toggle(row.title, isOn: shown(entry))
                        .labelsHidden()
                }
            }
        }
    }

    private func moveButton(_ item: Item, up: Bool, title: LocalizedStringKey) -> some View {
        Button {
            withAnimation(reduceMotion ? nil : .spring(duration: 0.4, bounce: 0.2)) {
                arrangement.move(item, up: up)
            }
        } label: {
            Image(systemName: up ? "chevron.up" : "chevron.down")
                .font(.footnote.weight(.semibold))
                .foregroundStyle(.accent)
                .frame(width: 40, height: 44)
                .contentShape(.rect)
        }
        .buttonStyle(.fenpoPress)
        .disabled(!arrangement.canMove(item, up: up))
        .opacity(arrangement.canMove(item, up: up) ? 1 : 0.3)
        .accessibilityLabel(up ? Text("homeLayout.up \(Text(title))") : Text("homeLayout.down \(Text(title))"))
    }

    private func shown(_ entry: Arrangement<Item>.Entry) -> Binding<Bool> {
        Binding {
            entry.isShown
        } set: { isShown in
            withAnimation(reduceMotion ? nil : .smooth(duration: 0.35)) {
                arrangement.setShown(entry.item, isShown)
            }
        }
    }
}

extension HomeSection {
    /// The section's row in Settings.
    var look: ArrangedLook {
        switch self {
        case .quickActions:
            ArrangedLook(title: "homeLayout.actions", icon: .hand, color: .bloom)
        case .recentTransfers:
            ArrangedLook(title: "home.recentTransfers", icon: .transfers, color: .blue)
        }
    }
}

extension HomeAction {
    /// The action's tile and its row in Settings.
    var look: ArrangedLook {
        switch self {
        case .sendClipboard:
            ArrangedLook(title: "home.sendClipboard", icon: .clipboard, color: .bloom)
        case .pasteFromPC:
            ArrangedLook(title: "home.pasteFromPC", icon: .paste, color: .dusk)
        case .sendPhotos:
            ArrangedLook(title: "home.sendPhotos", icon: .photo, color: .leaf)
        case .camera:
            ArrangedLook(title: "home.camera", icon: .camera, color: .ink)
        }
    }
}

#Preview("Light · Türkçe") {
    NavigationStack { HomeLayoutView() }.sampleModel().preview(.light, "tr")
}

#Preview("Dark · English") {
    NavigationStack { HomeLayoutView() }.sampleModel().preview(.dark, "en")
}
