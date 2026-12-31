import FenpoApple
import FenpoCore
import FenpoProtocol
import SwiftUI

/// The PC's screen on the iPhone: seen, enlarged and used with the fingers, upright or on its side. Or
/// a second screen of the PC, which fills the iPhone's.
/// Always dark, like the camera.
struct PCScreenView: View {
    @Environment(AppModel.self) private var model
    @Environment(\.verticalSizeClass) private var verticalSizeClass
    @AppStorage("pcScreenPushesPointer", store: UserDefaults(suiteName: FenpoIdentifiers.appGroup)) private var pushesPointer = false
    @State private var showsKeys = false
    @State private var showsHint = true
    @State private var showsBar = true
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

    private var offersExtra: Bool {
        model.snapshot.offered.contains(.extraScreen)
    }

    var body: some View {
        ZStack {
            Color.black
                .ignoresSafeArea()

            PCScreenSurface(
                layer: model.pcScreen?.layer,
                pictureSize: state.pictureSize,
                fills: state.isExtra,
                pushesPointer: pushesPointer,
                onPoint: { model.pcInput?.point(x: Float($0.x), y: Float($0.y)) },
                onClick: { click(.left, at: $0) },
                onRightClick: { click(.right, at: $0) },
                onPress: { click(.left, at: $0, kind: .press) },
                onRelease: { model.pcInput?.send(.click(.left, .release)) },
                onScroll: { place, dx, dy in
                    model.pcInput?.point(x: Float(place.x), y: Float(place.y))
                    model.pcInput?.scroll(dx: Float(-dx / Self.pointsPerNotch), dy: Float(-dy / Self.pointsPerNotch))
                }
            )
            .ignoresSafeArea(.container)
            .opacity(isShowing ? 1 : 0.25)
            .allowsHitTesting(isShowing)

            if !isShowing {
                PCScreenNotice(phase: state.phase, isExtra: state.isExtra) {
                    model.pcScreen?.begin()
                } showPC: {
                    show(isExtra: false)
                }
                .padding(.horizontal, 24)
            }

            VStack(spacing: 8) {
                if showsBar || !isShowing || !state.isExtra || showsKeys {
                    bar
                        .transition(.opacity)
                } else {
                    // Out of the way of the windows on this screen.
                    GlassCircleButton(systemImage: "chevron.down", label: "pcScreen.showBar") {
                        showsBar = true
                    }
                    .opacity(0.6)
                    .transition(.opacity)
                }
                Spacer(minLength: 0)
                if isShowing, showsHint, !showsKeys {
                    Text(pushesPointer ? "pcScreen.gestures.pointer" : "pcScreen.gestures")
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
                    PCKeyboard(isTyping: $isTyping)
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
        .fenpoAnimation(value: showsBar)
        .fenpoAnimation(value: isShowing)
        .environment(\.colorScheme, .dark)
        .statusBarHidden()
        .persistentSystemOverlays(.hidden)
        .defersSystemGestures(on: .bottom)
        .onChange(of: pushesPointer) {
            showsHint = true
        }
        .task(id: [isShowing, pushesPointer]) {
            guard isShowing else {
                return
            }
            try? await Task.sleep(for: Self.hintTime)
            if !Task.isCancelled {
                showsHint = false
            }
        }
        .task(id: showsBar && isShowing && state.isExtra) {
            guard showsBar, isShowing, state.isExtra else {
                return
            }
            try? await Task.sleep(for: Self.hintTime)
            if !Task.isCancelled {
                showsBar = false
            }
        }
        .onGeometryChange(for: CGSize.self) { proxy in
            proxy.size
        } action: { _ in
            // The keyboard changes the area as well; the size of the window is what counts.
            model.pcScreen?.turned { ScreenOrientation.extraScreenSize }
        }
        .onAppear {
            ScreenOrientation.free()
            UIApplication.shared.isIdleTimerDisabled = true
            model.pcInput?.begin()
            show(isExtra: model.opensExtraScreen)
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
            if hasChoice {
                choice
            }
            GlassCircleButton(systemImage: verticalSizeClass == .compact ? "rectangle.portrait" : "rectangle", label: verticalSizeClass == .compact ? "pcScreen.upright" : "pcScreen.sideways") {
                ScreenOrientation.turn(toLandscape: verticalSizeClass != .compact)
            }
            GlassCircleButton(systemImage: pushesPointer ? "hand.tap" : "cursorarrow", label: pushesPointer ? "pcScreen.touch" : "pcScreen.pointer") {
                pushesPointer.toggle()
            }
            .disabled(!isShowing)
            GlassCircleButton(systemImage: showsKeys ? "keyboard.chevron.compact.down" : "keyboard", label: "pcScreen.keyboard") {
                showsKeys.toggle()
            }
            .disabled(!isShowing && !showsKeys)
        }
    }

    private var hasMonitors: Bool {
        state.monitors.count > 1 && !state.isExtra
    }

    private var hasChoice: Bool {
        hasMonitors || offersExtra || state.isExtra
    }

    /// Which screen the iPhone shows: one of the PC's, or a second one of its own.
    private var choice: some View {
        Menu {
            if offersExtra || state.isExtra {
                Picker("pcScreen.which", selection: Binding(
                    get: { state.isExtra },
                    set: { show(isExtra: $0) }
                )) {
                    Text("pcScreen.this")
                        .tag(false)
                    Text("pcScreen.extra")
                        .tag(true)
                }
                .pickerStyle(.inline)
            }
            if hasMonitors {
                Picker("pcScreen.monitor", selection: Binding(
                    get: { state.monitor },
                    set: { model.pcScreen?.choose($0) }
                )) {
                    ForEach(state.monitors) { monitor in
                        Text(title(of: monitor))
                            .tag(monitor.id)
                    }
                }
                .pickerStyle(.inline)
            }
        } label: {
            Image(systemName: "display.2")
                .font(.title3)
                .foregroundStyle(.textPrimary)
                .frame(width: 44, height: 44)
                .fenpoGlass(in: .circle, interactive: false)
                .contentShape(.circle)
        }
        .accessibilityLabel("pcScreen.which")
    }

    private func show(isExtra: Bool) {
        showsBar = true
        // Without a size, which does not happen with a window on screen, it is the PC's own.
        model.pcScreen?.show(extra: isExtra ? ScreenOrientation.extraScreenSize : nil)
    }

    private func title(of monitor: PCMonitor) -> String {
        monitor.name.isEmpty ? String(localized: "pcScreen.monitor.number \(Int(monitor.id))") : "\(monitor.id) · \(monitor.name)"
    }

    private func click(_ button: Fenpo_V1_PcButton, at place: CGPoint, kind: Fenpo_V1_PcClickKind = .click) {
        model.pcInput?.point(x: Float(place.x), y: Float(place.y))
        model.pcInput?.send(.click(button, kind))
    }
}

/// Why there is no picture, and what to do.
private struct PCScreenNotice: View {
    let phase: PcScreenSession.Phase
    let isExtra: Bool
    let retry: () -> Void
    let showPC: () -> Void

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
                if isExtra, ![.notConnected, .notAllowed, .notOffered, .locked].contains(end) {
                    Button("pcScreen.showPC", action: showPC)
                        .buttonStyle(SecondaryPillButtonStyle())
                }
            } else {
                ProgressView()
                if phase == .waitingForUser {
                    Text("pcScreen.asking.title")
                        .font(.headline)
                        .foregroundStyle(.textPrimary)
                }
                Text(phase == .waitingForUser ? "pcScreen.asking.message" : isExtra ? "pcScreen.extra.opening" : "pcScreen.opening")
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
        case .notOffered: "pcScreen.notOffered.title"
        case .notAllowed: "pcScreen.notAllowed.title"
        case .locked: "pcScreen.locked.title"
        case .stopped: "pcScreen.stopped.title"
        case .failed: "pcScreen.failed.title"
        case .noExtraScreen: "pcScreen.noExtra.title"
        case .noAnswer: "pcScreen.noAnswer.title"
        case .notConnected: "pcScreen.notConnected.title"
        }
    }

    private func message(for end: PcScreenSession.End) -> LocalizedStringKey {
        switch end {
        case .notOffered: "pcScreen.notOffered.message"
        case .notAllowed: "pcScreen.notAllowed.message"
        case .locked: "pcScreen.locked.message"
        case .stopped: "pcScreen.stopped.message"
        case .failed: "pcScreen.failed.message"
        case .noExtraScreen: "pcScreen.noExtra.message"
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
