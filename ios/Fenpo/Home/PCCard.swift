import FenpoCore
import SwiftUI

/// The paired PC with its connection paths. Top of the home screen and the PC tab.
struct PCCard: View {
    let pc: PairedPC
    let isConnected: Bool
    let proximity: Proximity
    let links: ChannelLinks
    /// Fenpo does not know yet whether the PC is there.
    var isLooking = false
    /// The menu behind the name; `nil` while only one PC is paired.
    var choice: PCChoice?

    var body: some View {
        VStack(alignment: .leading, spacing: 16) {
            HStack(spacing: 14) {
                LaptopIllustration()
                VStack(alignment: .leading, spacing: 0) {
                    Text(status)
                        .font(.footnote)
                        .foregroundStyle(.textSecondary)
                    if let choice {
                        PCNameMenu(pc: pc, choice: choice)
                    } else {
                        PCNameText(name: pc.name)
                    }
                    placeLine
                        .font(.footnote)
                        .foregroundStyle(.textSecondary)
                }
            }
            HStack(spacing: 6) {
                LinkPill(title: "link.bluetooth", isUp: links.bluetooth)
                LinkPill(title: links.way.title, isUp: links.wifi)
                LinkPill(title: "link.usb", isUp: links.usb)
            }
        }
        .padding(18)
        .frame(maxWidth: .infinity, alignment: .leading)
        .background(alignment: .topTrailing) {
            Circle()
                .fill(RadialGradient(colors: [Color.bloom.opacity(0.28), Color.bloom.opacity(0)], center: .center, startRadius: 0, endRadius: 120))
                .frame(width: 240, height: 240)
                .offset(x: 60, y: -80)
        }
        .fenpoCard()
        .clipShape(.rect(cornerRadius: 26, style: .continuous))
        .fenpoAnimation(value: isConnected)
        .fenpoAnimation(value: links)
        // Combined, VoiceOver could not open the menu.
        .accessibilityElement(children: choice == nil ? .combine : .contain)
    }

    private var status: LocalizedStringKey {
        if isConnected {
            "pc.status.connected"
        } else {
            isLooking ? "pc.status.looking" : "pc.status.disconnected"
        }
    }

    private var placeLine: Text {
        switch proximity {
        case .near:
            Text("pc.place.near \(pc.systemName)")
        case .away:
            Text("pc.place.away \(pc.systemName)")
        case .unknown:
            Text(verbatim: pc.systemName)
        }
    }
}

/// The paired PCs and what the menu behind the name does with them.
struct PCChoice {
    let pcs: [PairedPC]
    let use: (PairedPC) -> Void
    let add: () -> Void
}

/// The name of the PC on its card.
private struct PCNameText: View {
    let name: String

    var body: some View {
        Text(verbatim: name)
            .font(.title3.weight(.semibold))
            .foregroundStyle(.textPrimary)
            .multilineTextAlignment(.leading)
    }
}

/// The name of the PC as a button: a menu with the paired PCs and "Add a PC".
private struct PCNameMenu: View {
    let pc: PairedPC
    let choice: PCChoice

    var body: some View {
        Menu {
            ForEach(choice.pcs) { other in
                Button {
                    choice.use(other)
                } label: {
                    if other.id == pc.id {
                        Label {
                            Text(verbatim: other.name)
                        } icon: {
                            Image(systemName: "checkmark")
                        }
                    } else {
                        Text(verbatim: other.name)
                    }
                }
            }
            Divider()
            Button(action: choice.add) {
                Label("pcs.add", systemImage: "plus")
            }
        } label: {
            HStack(spacing: 6) {
                PCNameText(name: pc.name)
                Image(systemName: "chevron.up.chevron.down")
                    .font(.footnote.weight(.semibold))
                    .foregroundStyle(.textTertiary)
                    .accessibilityHidden(true)
            }
            .padding(.vertical, 4)
            .contentShape(.rect)
        }
        .accessibilityLabel(Text(verbatim: pc.name))
        .accessibilityHint("pcs.menu.hint")
    }
}

extension NetworkWay {
    /// Its name on the pill and in the list of connection paths.
    var title: LocalizedStringKey {
        switch self {
        case .wifi:
            "link.wifi"
        case .vpn:
            "link.vpn"
        case .hotspot:
            "link.hotspot"
        }
    }
}

/// One connection path with a status dot.
struct LinkPill: View {
    let title: LocalizedStringKey
    let isUp: Bool

    var body: some View {
        HStack(spacing: 6) {
            Circle()
                .fill(isUp ? Color.leaf : Color.textTertiary)
                .frame(width: 7, height: 7)
            Text(title)
                .lineLimit(1)
        }
        .font(.caption)
        .foregroundStyle(.textSecondary)
        .padding(.horizontal, 10)
        .padding(.vertical, 8)
        .frame(maxWidth: .infinity, alignment: .leading)
        .background(.canvas, in: .rect(cornerRadius: 14, style: .continuous))
    }
}

/// Small laptop drawing from the design: glass-to-blush screen, dark bezel and base.
struct LaptopIllustration: View {
    var body: some View {
        RoundedRectangle(cornerRadius: 6, style: .continuous)
            .fill(LinearGradient(colors: [.haze, .blush], startPoint: .topLeading, endPoint: .bottomTrailing))
            .overlay {
                RoundedRectangle(cornerRadius: 6, style: .continuous)
                    .strokeBorder(.laptopFrame, lineWidth: 3)
            }
            .frame(width: 64, height: 44)
            .overlay(alignment: .bottom) {
                UnevenRoundedRectangle(bottomLeadingRadius: 5, bottomTrailingRadius: 5)
                    .fill(.laptopFrame)
                    .frame(width: 82, height: 5)
                    .offset(y: 9)
            }
            .padding(.horizontal, 9)
            .padding(.bottom, 9)
            .accessibilityHidden(true)
    }
}

#Preview("Light · Türkçe") {
    PCCard(pc: SampleSession.pairedSnapshot().pc!, isConnected: true, proximity: .near, links: SampleSession.pairedSnapshot().links)
        .padding()
        .fenpoScreenBackground()
        .preview(.light, "tr")
}

#Preview("Light · English, several PCs") {
    PCCard(
        pc: SampleSession.pairedSnapshot().pc!,
        isConnected: true,
        proximity: .near,
        links: SampleSession.pairedSnapshot().links,
        choice: PCChoice(pcs: SampleSession.severalPCs().pcs, use: { _ in }, add: {})
    )
    .padding()
    .fenpoScreenBackground()
    .preview(.light, "en")
}

#Preview("Dark · English") {
    PCCard(pc: SampleSession.pairedSnapshot().pc!, isConnected: false, proximity: .away, links: .none)
        .padding()
        .fenpoScreenBackground()
        .preview(.dark, "en")
}
