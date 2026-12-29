import FenpoApple
import FenpoCore
import FenpoProtocol
import SwiftUI

/// The PC's screen on the iPhone: seen, enlarged and used with the fingers, upright or on its side.
/// Always dark, like the camera.
struct PCScreenView: View {
    @Environment(AppModel.self) private var model
    @Environment(\.verticalSizeClass) private var verticalSizeClass
    @State private var showsKeys = false
    @State private var showsHint = true
    @FocusState private var isTyping: Bool

    /// Two-finger points per wheel notch, as on the touchpad.
    private static let pointsPerNotch: CGFloat = 15
    private static let hintTime: Duration = .seconds(6)

    private var state: PcScreenService.State {
        model.pcScreenState
    }

    private var isShowing: Bool {
        state.phase == .showing && (state.pictureSize != .zero || model.pcScreen == nil)
    }

    var body: some View {
        ZStack {
            Color.black
                .ignoresSafeArea()

            PCScreenSurface(
                layer: model.pcScreen?.layer,
                pictureSize: state.pictureSize,
                onPoint: { model.pcInput?.point(x: Float($0.x), y: Float($0.y)) },
                onClick: { click(.left, at: $0) },
                onRightClick: { click(.right, at: $0) },
                onScroll: { place, dx, dy in
                    model.pcInput?.point(x: Float(place.x), y: Float(place.y))
                    model.pcInput?.scroll(dx: Float(-dx / Self.pointsPerNotch), dy: Float(-dy / Self.pointsPerNotch))
                }
            )
            .ignoresSafeArea(.container)
            .opacity(isShowing ? 1 : 0.25)
            .allowsHitTesting(isShowing)

            if !isShowing {
                PCScreenNotice(phase: state.phase) {
                    model.pcScreen?.begin()
                }
                .padding(.horizontal, 24)
            }

            VStack(spacing: 8) {
                bar
                Spacer(minLength: 0)
                if isShowing, showsHint, !showsKeys {
                    Text("pcScreen.gestures")
                        .font(.footnote)
                        .foregroundStyle(.textPrimary)
                        .multilineTextAlignment(.center)
                        .padding(.horizontal, 16)
                        .padding(.vertical, 10)
                        .fenpoGlass(in: .rect(cornerRadius: 18, style: .continuous), interactive: false)
                        .allowsHitTesting(false)
                        .transition(.opacity)
                }
                if showsKeys {
                    PCKeyRow()
                    PCTypingField(isTyping: $isTyping)
                        .onAppear {
                            isTyping = true
                        }
                }
            }
            .padding(.horizontal, 12)
            .padding(.vertical, 8)
        }
        .fenpoAnimation(value: showsHint)
        .fenpoAnimation(value: showsKeys)
        .fenpoAnimation(value: isShowing)
        .environment(\.colorScheme, .dark)
        .statusBarHidden()
        .persistentSystemOverlays(.hidden)
        .defersSystemGestures(on: .bottom)
        .task(id: isShowing) {
            guard isShowing else {
                return
            }
            try? await Task.sleep(for: Self.hintTime)
            if !Task.isCancelled {
                showsHint = false
            }
        }
        .onAppear {
            ScreenOrientation.free()
            UIApplication.shared.isIdleTimerDisabled = true
            model.pcInput?.begin()
            model.pcScreen?.begin()
        }
        .onDisappear {
            model.pcScreen?.end()
            model.pcInput?.end()
            UIApplication.shared.isIdleTimerDisabled = false
            ScreenOrientation.hold()
        }
    }

    private var bar: some View {
        HStack(spacing: 8) {
            GlassCircleButton(systemImage: "xmark", label: "common.close") {
                model.isPCScreenOpen = false
            }
            Spacer()
            if state.monitors.count > 1 {
                monitorMenu
            }
            GlassCircleButton(systemImage: verticalSizeClass == .compact ? "rectangle.portrait" : "rectangle", label: verticalSizeClass == .compact ? "pcScreen.upright" : "pcScreen.sideways") {
                ScreenOrientation.turn(toLandscape: verticalSizeClass != .compact)
            }
            GlassCircleButton(systemImage: showsKeys ? "keyboard.chevron.compact.down" : "keyboard", label: "pcScreen.keyboard") {
                showsKeys.toggle()
            }
            .disabled(!isShowing && !showsKeys)
        }
    }

    private var monitorMenu: some View {
        Menu {
            Picker("pcScreen.monitor", selection: Binding(
                get: { state.monitor },
                set: { model.pcScreen?.choose($0) }
            )) {
                ForEach(state.monitors) { monitor in
                    Text(title(of: monitor))
                        .tag(monitor.id)
                }
            }
        } label: {
            Image(systemName: "display.2")
                .font(.title3)
                .foregroundStyle(.textPrimary)
                .frame(width: 44, height: 44)
                .fenpoGlass(in: .circle, interactive: false)
                .contentShape(.circle)
        }
        .accessibilityLabel("pcScreen.monitor")
    }

    private func title(of monitor: PCMonitor) -> String {
        monitor.name.isEmpty ? String(localized: "pcScreen.monitor.number \(Int(monitor.id))") : "\(monitor.id) · \(monitor.name)"
    }

    private func click(_ button: Fenpo_V1_PcButton, at place: CGPoint) {
        model.pcInput?.point(x: Float(place.x), y: Float(place.y))
        model.pcInput?.send(.click(button))
    }
}

/// Why there is no picture, and what to do.
private struct PCScreenNotice: View {
    let phase: PcScreenSession.Phase
    let retry: () -> Void

    var body: some View {
        VStack(spacing: 12) {
            if case .ended(let end) = phase {
                Text(title(of: end))
                    .font(.headline)
                    .foregroundStyle(.textPrimary)
                Text(message(for: end))
                    .font(.subheadline)
                    .foregroundStyle(.textSecondary)
                    .fixedSize(horizontal: false, vertical: true)
                if end != .notConnected {
                    Button("common.retry", action: retry)
                        .buttonStyle(PrimaryPillButtonStyle())
                        .padding(.top, 4)
                }
            } else {
                ProgressView()
                Text("pcScreen.opening")
                    .font(.subheadline)
                    .foregroundStyle(.textSecondary)
            }
        }
        .multilineTextAlignment(.center)
        .padding(20)
        .frame(maxWidth: 360)
        .fenpoGlass(in: .rect(cornerRadius: 28, style: .continuous), interactive: false)
    }

    private func title(of end: PcScreenSession.End) -> LocalizedStringKey {
        switch end {
        case .notAllowed: "pcScreen.notAllowed.title"
        case .locked: "pcScreen.locked.title"
        case .stopped: "pcScreen.stopped.title"
        case .failed: "pcScreen.failed.title"
        case .noAnswer: "pcScreen.noAnswer.title"
        case .notConnected: "pcScreen.notConnected.title"
        }
    }

    private func message(for end: PcScreenSession.End) -> LocalizedStringKey {
        switch end {
        case .notAllowed: "pcScreen.notAllowed.message"
        case .locked: "pcScreen.locked.message"
        case .stopped: "pcScreen.stopped.message"
        case .failed: "pcScreen.failed.message"
        case .noAnswer: "pcScreen.noAnswer.message"
        case .notConnected: "pcScreen.notConnected.message"
        }
    }
}

#Preview("Dark · Türkçe") {
    PCScreenView()
        .sampleModel()
        .preview(.dark, "tr")
}
