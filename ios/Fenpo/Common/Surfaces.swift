import SwiftUI

extension View {
    /// White (dark: graphite) card with the design's large corner radius and a hairline around it.
    func fenpoCard(cornerRadius: CGFloat = 26) -> some View {
        background(.card, in: .rect(cornerRadius: cornerRadius, style: .continuous))
            .overlay {
                RoundedRectangle(cornerRadius: cornerRadius, style: .continuous)
                    .strokeBorder(Color.textPrimary.opacity(0.08), lineWidth: 1)
                    .allowsHitTesting(false)
                    .accessibilityHidden(true)
            }
    }

    /// Screen background used behind every list and card; the screen's parts come in over it once.
    func fenpoScreenBackground() -> some View {
        frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .top)
            .background {
                FenpoBackdrop()
            }
            .fenpoEntrance()
    }

    /// Liquid Glass on iOS 26, a thin material before that.
    @ViewBuilder
    /// - Parameters:
    ///   - shape: Shape of the glass.
    ///   - interactive: The glass reacts to touches. Off for a glass button's own label: interactive
    ///     glass there takes the tap and the button never fires (the camera screen's close button).
    func fenpoGlass<S: Shape>(in shape: S, interactive: Bool = true) -> some View {
        if #available(iOS 26, *) {
            glassEffect(interactive ? .regular.interactive() : .regular, in: shape)
        } else {
            background(.ultraThinMaterial, in: shape)
        }
    }
}

/// The page behind every screen: a soft gradient from corner to corner.
struct FenpoBackdrop: View {
    var body: some View {
        LinearGradient(colors: [.backdropStart, .backdropMiddle, .backdropEnd], startPoint: .topLeading, endPoint: .bottomTrailing)
            .ignoresSafeArea()
            .accessibilityHidden(true)
    }
}

/// Small grey caption above a card, e.g. "Recent transfers".
struct SectionCaption: View {
    let title: LocalizedStringKey

    var body: some View {
        Text(title)
            .font(.footnote)
            .foregroundStyle(.textSecondary)
            .padding(.horizontal, 16)
            .padding(.top, 20)
            .padding(.bottom, 6)
            .frame(maxWidth: .infinity, alignment: .leading)
    }
}

/// Rows inside a card, separated by a hairline that starts after the leading icon.
struct CardRows<Content: View>: View {
    var separatorInset: CGFloat = 58
    @ViewBuilder let content: Content

    var body: some View {
        VStack(spacing: 0) {
            Group(subviews: content) { subviews in
                // By the row itself, not its place: a row that moves glides there.
                ForEach(Array(subviews.enumerated()), id: \.element.id) { index, subview in
                    if index > 0 {
                        Rectangle()
                            .fill(.hairline)
                            .frame(height: 1)
                            .padding(.leading, separatorInset)
                    }
                    subview
                }
            }
        }
        .fenpoCard()
        .clipShape(.rect(cornerRadius: 26, style: .continuous))
    }
}

/// Full width text button under a `PrimaryPillButtonStyle` one.
struct SecondaryPillButtonStyle: ButtonStyle {
    func makeBody(configuration: Configuration) -> some View {
        configuration.label
            .font(.headline)
            .foregroundStyle(.accent)
            .multilineTextAlignment(.center)
            .frame(maxWidth: .infinity, minHeight: 48)
            .contentShape(.rect)
            .opacity(configuration.isPressed ? 0.6 : 1)
    }
}

/// Full width capsule button in the brand color.
struct PrimaryPillButtonStyle: ButtonStyle {
    @Environment(\.isEnabled) private var isEnabled
    @Environment(\.accessibilityReduceMotion) private var reduceMotion

    func makeBody(configuration: Configuration) -> some View {
        configuration.label
            .font(.headline)
            .foregroundStyle(.onAccent)
            .frame(maxWidth: .infinity, minHeight: 52)
            .background(.bloom, in: .capsule)
            .opacity(isEnabled ? (configuration.isPressed ? 0.8 : 1) : 0.4)
            .scaleEffect(configuration.isPressed && !reduceMotion ? 0.97 : 1)
            .animation(reduceMotion ? nil : .spring(duration: 0.3, bounce: 0.35), value: configuration.isPressed)
    }
}
