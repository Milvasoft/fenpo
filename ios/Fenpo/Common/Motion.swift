import SwiftUI

// Every movement here stops with Settings › Accessibility › Motion › Reduce Motion.

extension View {
    /// The `order`th part of a screen: the first time the screen shows, its parts fade in and rise one after the other.
    func fenpoAppear(_ order: Int) -> some View {
        modifier(AppearModifier(order: order))
    }

    /// Animates what changes together with `value`: a card that comes or goes, a colour, a number.
    func fenpoAnimation(value: some Equatable) -> some View {
        modifier(ValueAnimationModifier(value: value))
    }
}

private struct AppearModifier: ViewModifier {
    let order: Int

    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    @State private var isShown = false

    func body(content: Content) -> some View {
        content
            .opacity(isShown || reduceMotion ? 1 : 0)
            .offset(y: isShown || reduceMotion ? 0 : 18)
            .onAppear {
                guard !isShown else {
                    return
                }
                // Parts further down come in together: nobody waits for the end of a long page.
                withAnimation(reduceMotion ? nil : .smooth(duration: 0.38).delay(Double(min(order, 7)) * 0.045)) {
                    isShown = true
                }
            }
    }
}

private struct ValueAnimationModifier<Value: Equatable>: ViewModifier {
    let value: Value

    @Environment(\.accessibilityReduceMotion) private var reduceMotion

    func body(content: Content) -> some View {
        content
            .animation(reduceMotion ? nil : .smooth(duration: 0.35), value: value)
    }
}

/// A card, tile or round button that gives way a little under the finger and springs back.
struct PressButtonStyle: ButtonStyle {
    @Environment(\.accessibilityReduceMotion) private var reduceMotion

    func makeBody(configuration: Configuration) -> some View {
        configuration.label
            .scaleEffect(configuration.isPressed && !reduceMotion ? 0.96 : 1)
            .opacity(configuration.isPressed ? 0.85 : 1)
            .animation(reduceMotion ? nil : .spring(duration: 0.3, bounce: 0.35), value: configuration.isPressed)
    }
}

/// A row inside a card: it lights up under the finger and is dim while it cannot be used.
struct RowButtonStyle: ButtonStyle {
    @Environment(\.isEnabled) private var isEnabled

    func makeBody(configuration: Configuration) -> some View {
        configuration.label
            .opacity(isEnabled ? 1 : 0.5)
            .background(Color.textPrimary.opacity(configuration.isPressed ? 0.07 : 0))
            .animation(.easeOut(duration: configuration.isPressed ? 0.05 : 0.25), value: configuration.isPressed)
    }
}

extension ButtonStyle where Self == PressButtonStyle {
    /// For cards, tiles and round buttons.
    static var fenpoPress: PressButtonStyle {
        PressButtonStyle()
    }
}

extension ButtonStyle where Self == RowButtonStyle {
    /// For rows inside a card.
    static var fenpoRow: RowButtonStyle {
        RowButtonStyle()
    }
}
