import FenpoApple
import FenpoCore
import SwiftUI

/// The iPhone as the PC's microphone: start, mute, how loud it is and where the PC plays it.
struct PhoneMicCard: View {
    @Environment(AppModel.self) private var model
    @Environment(\.openURL) private var openURL
    @AppStorage(PhoneMicService.rawKey, store: UserDefaults(suiteName: FenpoIdentifiers.appGroup)) private var isRaw = false

    private var state: PhoneMicService.State {
        model.phoneMic
    }

    private var isRunning: Bool {
        state.phase == .running
    }

    var body: some View {
        VStack(spacing: 0) {
            CardRows {
                ToggleRow(icon: .symbol("mic.fill"), color: .bloom, title: "phoneMic.title", isOn: Binding(
                    get: { state.isOn },
                    set: { model.setPhoneMic($0) }
                ))
                if isRunning {
                    HStack(spacing: 12) {
                        Button {
                            model.mutePhoneMic(!state.isMuted)
                        } label: {
                            Image(systemName: state.isMuted ? "mic.slash.fill" : "mic.fill")
                                .font(.body.weight(.medium))
                                .foregroundStyle(state.isMuted ? Color.onAccent : .textPrimary)
                                .frame(width: 44, height: 44)
                                .background(state.isMuted ? Color.red : Color.textPrimary.opacity(0.08), in: .circle)
                                .contentShape(.circle)
                        }
                        .buttonStyle(.fenpoPress)
                        .accessibilityLabel(state.isMuted ? "phoneMic.unmute" : "phoneMic.mute")
                        VStack(alignment: .leading, spacing: 6) {
                            Text(line)
                                .font(.subheadline)
                                .foregroundStyle(.textPrimary)
                            PhoneMicMeter(isSilent: state.isMuted || state.isPaused)
                        }
                    }
                    .padding(.horizontal, 16)
                    .padding(.vertical, 10)
                    ToggleRow(icon: .symbol("music.note"), color: .dusk, title: "phoneMic.raw", isOn: $isRaw)
                }
            }
            if state.phase == .ended(.notAllowed) {
                NoticeBanner(title: "phoneMic.notAllowed.title", message: Text("phoneMic.notAllowed.message"), actionTitle: "common.openSettings") {
                    if let url = URL(string: UIApplication.openSettingsURLString) {
                        openURL(url)
                    }
                }
                .padding(.top, 8)
            } else {
                VStack(alignment: .leading, spacing: 4) {
                    hint
                    if isRunning, isRaw {
                        Text("phoneMic.rawHint")
                    }
                }
                .font(.footnote)
                .foregroundStyle(.textSecondary)
                .fixedSize(horizontal: false, vertical: true)
                .padding(.horizontal, 16)
                .padding(.top, 6)
                .frame(maxWidth: .infinity, alignment: .leading)
            }
        }
        .fenpoAnimation(value: state)
        .onChange(of: isRaw) {
            model.phoneMicRawChanged()
        }
    }

    private var line: LocalizedStringKey {
        if state.isPaused {
            return "phoneMic.paused"
        }
        return state.isMuted ? "phoneMic.muted" : "phoneMic.running"
    }

    private var hint: Text {
        switch state.phase {
        case .off:
            return Text("phoneMic.hint")
        case .waitingForTap, .asking, .opening:
            return Text("phoneMic.opening")
        case .ended:
            return Text("phoneMic.failed")
        case .running:
            guard let place = state.place else {
                return Text("phoneMic.hint")
            }
            guard place.isMicrophone else {
                return Text("phoneMic.noCable")
            }
            if let name = place.name {
                return Text("phoneMic.place \(name)")
            }
            return Text("phoneMic.place.unnamed")
        }
    }
}

/// A bar that follows how loud the microphone is.
private struct PhoneMicMeter: View {
    let isSilent: Bool

    @Environment(AppModel.self) private var model
    @Environment(\.accessibilityReduceMotion) private var reduceMotion

    var body: some View {
        let level = isSilent ? 0 : model.phoneMicLevel
        Capsule()
            .fill(Color.textPrimary.opacity(0.1))
            .frame(height: 6)
            .overlay {
                Capsule()
                    .fill(level > 0.95 ? Color.red : Color.green)
                    .scaleEffect(x: level, anchor: .leading)
            }
            .clipShape(.capsule)
            .animation(reduceMotion ? nil : .linear(duration: 0.1), value: level)
            .accessibilityHidden(true)
    }
}

extension PhoneMicService.State {
    /// Running, for previews and screenshots.
    static let sample = PhoneMicService.State(phase: .running, place: PhoneMicPlace(name: "CABLE Output"))
}

#Preview("Light · Türkçe") {
    PhoneMicCard().padding().sampleModel().preview(.light, "tr")
}

#Preview("Dark · English") {
    PhoneMicCard().padding().sampleModel().preview(.dark, "en")
}
