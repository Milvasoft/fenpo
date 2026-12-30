import FenpoApple
import FenpoCore
import SwiftUI

/// The iPhone as a game controller of the PC: on its side, for two thumbs and the fingers beside them.
/// Always dark, like the PC's screen.
struct PadView: View {
    /// Where the switch "Feel the buttons" is kept.
    static let feedbackKey = "pad.feedback"

    @Environment(AppModel.self) private var model
    @AppStorage(PadView.feedbackKey, store: UserDefaults(suiteName: FenpoIdentifiers.appGroup)) private var isFelt = true
    @State private var touches = PadTouches(layout: PadLayout(area: .zero))
    @State private var showsNote = true

    private static let noteTime: Duration = .seconds(10)

    private var state: PadService.State {
        model.padState
    }

    private var opened: PadSession.Opened? {
        if case .open(let opened) = state.phase {
            return opened
        }
        return nil
    }

    var body: some View {
        GeometryReader { proxy in
            let insets = proxy.safeAreaInsets
            let layout = PadLayout(area: CGRect(origin: .zero, size: proxy.size))
            ZStack(alignment: .topLeading) {
                // Over the whole screen, so that a stick may also start beside the camera.
                PadSurface(layout: layout, origin: CGPoint(x: insets.leading, y: insets.top), isFelt: isFelt) { touches in
                    self.touches = touches
                    model.pad?.hold(touches.state)
                }
                .frame(width: proxy.size.width + insets.leading + insets.trailing, height: proxy.size.height + insets.top + insets.bottom)
                .offset(x: -insets.leading, y: -insets.top)

                PadControls(layout: layout, touches: touches)
                    .opacity(opened == nil ? 0.25 : state.hasRealController ? 0.4 : 1)
                    .allowsHitTesting(false)
                    .accessibilityHidden(true)

                options
                    .position(layout.options)
                status(layout)

                if case .ended(let end) = state.phase {
                    PadNotice(end: end) {
                        model.pad?.begin()
                    }
                    .frame(width: proxy.size.width, height: proxy.size.height)
                }
            }
        }
        .background {
            LinearGradient(colors: [.backdropStart, .backdropMiddle, .backdropEnd], startPoint: .topLeading, endPoint: .bottomTrailing)
                .ignoresSafeArea()
        }
        .fenpoAnimation(value: state)
        .fenpoAnimation(value: showsNote)
        .environment(\.colorScheme, .dark)
        .statusBarHidden()
        .persistentSystemOverlays(.hidden)
        .defersSystemGestures(on: .all)
        .task(id: opened) {
            showsNote = true
            try? await Task.sleep(for: Self.noteTime)
            if !Task.isCancelled {
                showsNote = false
            }
        }
        .onAppear {
            ScreenOrientation.lie()
            UIApplication.shared.isIdleTimerDisabled = true
            model.pad?.begin()
        }
        .onDisappear {
            model.pad?.end()
            UIApplication.shared.isIdleTimerDisabled = false
            ScreenOrientation.hold()
        }
    }

    private var options: some View {
        HStack(spacing: 8) {
            GlassCircleButton(systemImage: "xmark", label: "common.close") {
                model.isPadOpen = false
            }
            Menu {
                Toggle("pad.feedback", isOn: $isFelt)
            } label: {
                Image(systemName: "ellipsis")
                    .font(.title3)
                    .foregroundStyle(.textPrimary)
                    .frame(width: 44, height: 44)
                    .fenpoGlass(in: .circle, interactive: false)
                    .contentShape(.circle)
            }
            .accessibilityLabel("pad.options")
        }
    }

    /// What the games on the PC see, and for a moment what else is worth knowing.
    private func status(_ layout: PadLayout) -> some View {
        VStack(spacing: 6) {
            HStack(spacing: 6) {
                if state.phase == .asking || state.phase == .off {
                    ProgressView()
                        .controlSize(.small)
                }
                Text(line)
                    .font(.footnote.weight(.semibold))
                    .foregroundStyle(.textPrimary)
            }
            if state.hasRealController {
                Text("pad.real")
            } else if opened?.isControllerMissing == true, showsNote {
                Text("pad.missing")
                    .transition(.opacity)
            } else if opened != nil, showsNote {
                Text("pad.stickHint")
                    .transition(.opacity)
            }
        }
        .font(.caption)
        .foregroundStyle(.textSecondary)
        .multilineTextAlignment(.center)
        .lineLimit(5)
        .minimumScaleFactor(0.8)
        .frame(width: layout.statusWidth, height: 110 * layout.scale, alignment: .top)
        .position(x: layout.status.x, y: layout.status.y + 40 * layout.scale)
        .allowsHitTesting(false)
        .accessibilityElement(children: .combine)
    }

    private var line: LocalizedStringKey {
        guard let opened else {
            return state.phase == .asking || state.phase == .off ? "pad.opening" : "pad.title"
        }
        guard opened.isController else {
            return "pad.mode.keys"
        }
        if let player = opened.player {
            return "pad.mode.controller.player \(player)"
        }
        return "pad.mode.controller"
    }
}

/// The drawing of the controller; `PadSurface` under it takes the fingers.
private struct PadControls: View {
    let layout: PadLayout
    let touches: PadTouches

    var body: some View {
        let state = touches.state
        ZStack(alignment: .topLeading) {
            stick(rest: layout.leftStick, touched: touches.leftStick)
            stick(rest: layout.rightStick, touched: touches.rightStick)
            cross(state.buttons)
            ForEach(PadLayout.Part.allCases.filter { $0 != .cross }, id: \.self) { part in
                button(part, isDown: isDown(part, in: state))
            }
        }
    }

    private func isDown(_ part: PadLayout.Part, in state: PadState) -> Bool {
        switch part {
        case .leftTrigger: state.leftTrigger > 0
        case .rightTrigger: state.rightTrigger > 0
        default: part.button.map { state.buttons.contains($0) } ?? false
        }
    }

    private func button(_ part: PadLayout.Part, isDown: Bool) -> some View {
        let frame = layout.frame(of: part)
        let radius = part == .leftTrigger || part == .rightTrigger || part == .leftShoulder || part == .rightShoulder ? 16 * layout.scale : frame.height / 2
        let color = color(of: part)
        return label(of: part)
            .font(.system(size: (part.isFace ? 22 : 15) * layout.scale, weight: .semibold, design: .rounded))
            .foregroundStyle(isDown ? Color.onAccent : color ?? .textPrimary)
            .frame(width: frame.width, height: frame.height)
            .background(isDown ? color ?? .bloom : Color.card.opacity(0.85), in: .rect(cornerRadius: radius, style: .continuous))
            .overlay {
                RoundedRectangle(cornerRadius: radius, style: .continuous)
                    .strokeBorder((color ?? .textPrimary).opacity(0.3), lineWidth: 1)
            }
            .position(x: frame.midX, y: frame.midY)
    }

    private func color(of part: PadLayout.Part) -> Color? {
        switch part {
        case .a: .green
        case .b: .red
        case .x: .blue
        case .y: .bloom
        default: nil
        }
    }

    @ViewBuilder
    private func label(of part: PadLayout.Part) -> some View {
        switch part {
        case .leftTrigger: Text(verbatim: "LT")
        case .leftShoulder: Text(verbatim: "LB")
        case .rightTrigger: Text(verbatim: "RT")
        case .rightShoulder: Text(verbatim: "RB")
        case .leftStickButton: Text(verbatim: "L3")
        case .rightStickButton: Text(verbatim: "R3")
        case .back: Image(systemName: "rectangle.on.rectangle")
        case .guide: Image(systemName: "house.fill")
        case .start: Image(systemName: "line.3.horizontal")
        case .a: Text(verbatim: "A")
        case .b: Text(verbatim: "B")
        case .x: Text(verbatim: "X")
        case .y: Text(verbatim: "Y")
        case .cross: EmptyView()
        }
    }

    private func cross(_ buttons: PadButtons) -> some View {
        let frame = layout.frame(of: .cross)
        let arm = frame.width / 3
        return ZStack {
            Group {
                RoundedRectangle(cornerRadius: 12 * layout.scale, style: .continuous)
                    .frame(width: arm, height: frame.height)
                RoundedRectangle(cornerRadius: 12 * layout.scale, style: .continuous)
                    .frame(width: frame.width, height: arm)
            }
            .foregroundStyle(Color.card)
            arrow("chevron.up", isDown: buttons.contains(.up), x: 0, y: -arm, size: arm)
            arrow("chevron.down", isDown: buttons.contains(.down), x: 0, y: arm, size: arm)
            arrow("chevron.left", isDown: buttons.contains(.left), x: -arm, y: 0, size: arm)
            arrow("chevron.right", isDown: buttons.contains(.right), x: arm, y: 0, size: arm)
        }
        .frame(width: frame.width, height: frame.height)
        .position(x: frame.midX, y: frame.midY)
    }

    private func arrow(_ systemImage: String, isDown: Bool, x: CGFloat, y: CGFloat, size: CGFloat) -> some View {
        Image(systemName: systemImage)
            .font(.system(size: 16 * layout.scale, weight: .semibold))
            .foregroundStyle(isDown ? Color.onAccent : .textPrimary)
            .frame(width: size, height: size)
            .background(isDown ? Color.bloom : .clear, in: .rect(cornerRadius: 12 * layout.scale, style: .continuous))
            .offset(x: x, y: y)
    }

    private func stick(rest: CGPoint, touched: PadTouches.Stick?) -> some View {
        let middle = touched?.middle ?? rest
        let knob = touched?.knob ?? rest
        let size = 2 * layout.stickRadius
        return ZStack(alignment: .topLeading) {
            Circle()
                .fill(Color.card.opacity(0.5))
                .overlay {
                    Circle()
                        .strokeBorder(Color.textPrimary.opacity(0.2), lineWidth: 1)
                }
                .frame(width: size, height: size)
                .position(middle)
            Circle()
                .fill(touched?.isPressed == true ? Color.bloom : touched == nil ? Color.card : Color.dusk)
                .overlay {
                    Circle()
                        .strokeBorder(Color.textPrimary.opacity(0.3), lineWidth: 1)
                }
                .frame(width: size * 0.5, height: size * 0.5)
                .position(knob)
        }
    }
}

/// Why the controller does nothing, and what to do.
private struct PadNotice: View {
    let end: PadSession.End
    let retry: () -> Void

    var body: some View {
        VStack(spacing: 10) {
            Text(title)
                .font(.headline)
                .foregroundStyle(.textPrimary)
            Text(message)
                .font(.subheadline)
                .foregroundStyle(.textSecondary)
                .fixedSize(horizontal: false, vertical: true)
            if end == .notConnected {
                ProgressView()
            } else {
                Button("common.retry", action: retry)
                    .buttonStyle(PrimaryPillButtonStyle())
                    .padding(.top, 4)
            }
        }
        .multilineTextAlignment(.center)
        .padding(20)
        .frame(maxWidth: 340)
        .fenpoGlass(in: .rect(cornerRadius: 28, style: .continuous), interactive: false)
    }

    private var title: LocalizedStringKey {
        switch end {
        case .notAllowed: "pad.notAllowed.title"
        case .closed: "pad.closed.title"
        case .failed: "pad.failed.title"
        case .noAnswer: "pad.noAnswer.title"
        case .notConnected: "pad.notConnected.title"
        }
    }

    private var message: LocalizedStringKey {
        switch end {
        case .notAllowed: "pad.notAllowed.message"
        case .closed: "pad.closed.message"
        case .failed: "pad.failed.message"
        case .noAnswer: "pad.noAnswer.message"
        case .notConnected: "pad.notConnected.message"
        }
    }
}

#Preview("Dark · Türkçe", traits: .landscapeLeft) {
    PadView()
        .sampleModel()
        .preview(.dark, "tr")
}

#Preview("Dark · English", traits: .landscapeLeft) {
    PadView()
        .sampleModel()
        .preview(.dark, "en")
}
