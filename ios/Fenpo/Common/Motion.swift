import SwiftUI

// Every movement here stops with Settings › Accessibility › Motion › Reduce Motion.

/// Where a screen is in its entrance. A screen comes in once: what its parts do later is a change of
/// place or a fade, never the entrance again.
enum ScreenEntrance: Sendable {
    /// The parts are fading in and rising; nothing else moves meanwhile.
    case coming

    /// Everything stands. New parts are simply there.
    case done
}

private struct ScreenEntranceKey: EnvironmentKey {
    static let defaultValue = ScreenEntrance.done
}

extension EnvironmentValues {
    /// The entrance of the screen a view is on.
    var screenEntrance: ScreenEntrance {
        get { self[ScreenEntranceKey.self] }
        set { self[ScreenEntranceKey.self] = newValue }
    }
}

extension View {
    /// A screen whose parts come in the first time it shows. Part of `fenpoScreenBackground`.
    func fenpoEntrance() -> some View {
        modifier(ScreenEntranceModifier())
    }

    /// The `order`th part of a screen: the first time the screen shows, its parts fade in and rise one after the other.
    /// A part that comes later, for example with the connection, does not repeat it.
    func fenpoAppear(_ order: Int) -> some View {
        modifier(AppearModifier(order: order))
    }

    /// Animates what changes together with `value`: a card that comes or goes, a colour, a number.
    /// Not while the screen still comes in: filling it would look like a second entrance.
    func fenpoAnimation(value: some Equatable) -> some View {
        modifier(ValueAnimationModifier(value: value))
    }
}

private struct ScreenEntranceModifier: ViewModifier {
    @State private var entrance = ScreenEntrance.coming

    func body(content: Content) -> some View {
        content
            .environment(\.screenEntrance, entrance)
            .task {
                guard entrance == .coming else {
                    return
                }
                // Longer than the last part takes. Leaving the screen ends it as well.
                try? await Task.sleep(for: .milliseconds(900))
                entrance = .done
            }
    }
}

private struct AppearModifier: ViewModifier {
    let order: Int

    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    @Environment(\.screenEntrance) private var entrance
    @State private var isShown = false

    func body(content: Content) -> some View {
        let isVisible = isShown || reduceMotion || entrance == .done
        // Only the fade and the rise are animated, not what else changes in the same moment.
        // Parts further down come in together: nobody waits for the end of a long page.
        content
            .animation(isVisible && entrance == .coming && !reduceMotion ? Animation.smooth(duration: 0.38).delay(Double(min(order, 7)) * 0.045) : nil) { part in
                part
                    .opacity(isVisible ? 1 : 0)
                    .offset(y: isVisible ? 0 : 18)
            }
            .onAppear {
                isShown = true
            }
    }
}

private struct ValueAnimationModifier<Value: Equatable>: ViewModifier {
    let value: Value

    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    @Environment(\.screenEntrance) private var entrance

    func body(content: Content) -> some View {
        content
            .animation(reduceMotion || entrance == .coming ? nil : .smooth(duration: 0.35), value: value)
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
