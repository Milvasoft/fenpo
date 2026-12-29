import FenpoCore
import SwiftUI
import UIKit

/// The steps after the scan: data channel, Bluetooth bond and notification sharing, each with its
/// state. A failed step says why and what to do; Close and "Scan again" are always there.
struct SetupStepsView: View {
    /// Where the connection test on the result screen stands.
    private enum Test: Equatable {
        case notRun
        case running
        case answered(ChannelLinks)
        case failed
    }

    let flow: PairingFlowModel
    /// Asks the PC for an answer on every path; `nil` when it does not answer.
    var testConnection: @MainActor () async -> ChannelLinks? = { nil }
    let onClose: () -> Void

    /// A step that takes longer than this gets help.
    private static let helpDelay: Duration = .seconds(20)

    @State private var showsHelp = false
    @State private var test = Test.notRun
    @Environment(\.openURL) private var openURL

    private var progress: PairingProgress {
        flow.progress
    }

    var body: some View {
        NavigationStack {
            // With large text the steps and the buttons need more room than the screen has.
            ViewThatFits(in: .vertical) {
                content
                ScrollView {
                    content
                }
            }
            .fenpoScreenBackground()
            .navigationTitle(title)
            .toolbar {
                ToolbarItem(placement: .cancellationAction) {
                    Button("common.close", systemImage: "xmark", action: onClose)
                }
                if !progress.isFinished {
                    ToolbarItem(placement: .primaryAction) {
                        Button("pairing.scanAgain", systemImage: "qrcode.viewfinder") {
                            flow.scanAgain()
                        }
                    }
                }
            }
        }
        .task(id: progress) {
            showsHelp = false
            try? await Task.sleep(for: Self.helpDelay)
            showsHelp = !Task.isCancelled
        }
        .onChange(of: progress.failure) { _, failure in
            if let failure {
                AccessibilityNotification.Announcement(failure.announcement).post()
            }
        }
    }

    @ViewBuilder
    private var content: some View {
        if progress.isFinished {
            result
        } else {
            steps
        }
    }

    /// What works now and what a step left for later would bring. Stays until the user leaves it.
    private var result: some View {
        VStack(spacing: 0) {
            SectionCaption(title: "pairing.result.works")
            CardRows(separatorInset: 64) {
                ForEach(progress.working, id: \.self) { ability in
                    AbilityRow(ability: ability, works: true)
                }
            }
            if !progress.missing.isEmpty {
                SectionCaption(title: "pairing.result.later")
                CardRows(separatorInset: 64) {
                    ForEach(progress.missing, id: \.self) { ability in
                        AbilityRow(ability: ability, works: false)
                    }
                }
            }
            if let testText {
                Text(testText)
                    .font(.footnote)
                    .foregroundStyle(.textSecondary)
                    .fixedSize(horizontal: false, vertical: true)
                    .padding(.horizontal, 16)
                    .padding(.top, 12)
                    .frame(maxWidth: .infinity, alignment: .leading)
            }

            Spacer(minLength: 24)

            VStack(spacing: 4) {
                Button("pairing.done", action: onClose)
                    .buttonStyle(PrimaryPillButtonStyle())
                Button("pairing.test", action: runTest)
                    .buttonStyle(SecondaryPillButtonStyle())
                    .disabled(test == .running)
            }
        }
        .padding(.horizontal, 16)
        .padding(.bottom, 16)
    }

    private var testText: LocalizedStringResource? {
        switch test {
        case .notRun:
            nil
        case .running:
            "pairing.test.running"
        case .answered(let links):
            if links.wifi {
                links.bluetooth ? "pairing.test.both" : "pairing.test.wifi"
            } else {
                "pairing.test.bluetooth"
            }
        case .failed:
            "pairing.test.failed"
        }
    }

    private func runTest() {
        test = .running
        Task {
            if let links = await testConnection() {
                test = .answered(links)
            } else {
                test = .failed
            }
            if let testText {
                AccessibilityNotification.Announcement(String(localized: testText)).post()
            }
        }
    }

    private var steps: some View {
        VStack(spacing: 0) {
            CardRows(separatorInset: 64) {
                StepRow(icon: .wifi, color: .leaf, title: "pairing.step.wifi", subtitle: subtitle(for: .dataChannel), state: progress.state(of: .dataChannel))
                StepRow(icon: .bluetooth, color: .blue, title: "pairing.step.bluetooth", subtitle: subtitle(for: .bluetooth), state: progress.state(of: .bluetooth))
                StepRow(icon: .bell, color: .slate, title: "pairing.step.notifications", subtitle: subtitle(for: .notifications), state: progress.state(of: .notifications))
            }
            .padding(.top, 8)

            if let failure = progress.failure {
                NoticeBanner(title: failure.title, message: Text(failure.message))
                    .padding(.top, 12)
            } else if let hint {
                Text(hint)
                    .font(.footnote)
                    .foregroundStyle(.textSecondary)
                    .fixedSize(horizontal: false, vertical: true)
                    .padding(.horizontal, 16)
                    .padding(.top, 12)
                    .frame(maxWidth: .infinity, alignment: .leading)
            }

            Spacer(minLength: 24)

            VStack(spacing: 4) {
                actions
            }
        }
        .padding(.horizontal, 16)
        .padding(.bottom, 16)
    }

    private var title: LocalizedStringKey {
        if progress.isFinished {
            "pairing.title.done"
        } else if progress.isPaired {
            "pairing.almostDone"
        } else if progress.failure != nil {
            "pairing.title.failed"
        } else {
            "pairing.title.connecting"
        }
    }

    /// What to look at while a step waits for the user, on the iPhone or on the PC.
    private var hint: LocalizedStringResource? {
        guard let step = progress.current, progress.state(of: step) == .inProgress else {
            return nil
        }
        switch step {
        case .dataChannel:
            switch progress.wait {
            case .connecting:
                return nil
            case .localNetwork:
                return "pairing.hint.localNetwork"
            case .approval:
                return showsHelp ? "pairing.hint.approval.long" : "pairing.hint.approval"
            }
        case .bluetooth:
            return showsHelp ? "pairing.hint.bluetooth.long" : nil
        case .notifications:
            return showsHelp ? "pairing.failure.notifications.message" : "pairing.notifications.hint"
        }
    }

    @ViewBuilder
    private var actions: some View {
        if let failure = progress.failure {
            failureActions(failure)
        } else if progress.state(of: .bluetooth) == .ready {
            Button("pairing.connectBluetooth") {
                flow.connectBluetooth(.automatic)
            }
            .buttonStyle(PrimaryPillButtonStyle())
        }
        if progress.isPaired, !progress.isFinished {
            Button("pairing.later") {
                flow.skip()
            }
            .buttonStyle(SecondaryPillButtonStyle())
        }
    }

    @ViewBuilder
    private func failureActions(_ failure: PairingFailureReason) -> some View {
        if failure == .otherPC {
            Button("pairing.chooseAnother") {
                flow.connectBluetooth(.another)
            }
            .buttonStyle(PrimaryPillButtonStyle())
            Button("pairing.thisIsMyPC") {
                flow.connectBluetooth(.confirmed)
            }
            .buttonStyle(SecondaryPillButtonStyle())
        } else if failure.needsSettings {
            Button("common.openSettings") {
                if let url = URL(string: UIApplication.openSettingsURLString) {
                    openURL(url)
                }
            }
            .buttonStyle(PrimaryPillButtonStyle())
            Button("common.retry") {
                flow.tryAgain()
            }
            .buttonStyle(SecondaryPillButtonStyle())
        } else if progress.canTryAgain {
            Button("common.retry") {
                flow.tryAgain()
            }
            .buttonStyle(PrimaryPillButtonStyle())
        } else {
            Button("pairing.scanAgain") {
                flow.scanAgain()
            }
            .buttonStyle(PrimaryPillButtonStyle())
        }
    }

    private func subtitle(for step: PairingProgress.Step) -> Text {
        switch (step, progress.state(of: step)) {
        case (_, .queued):
            Text("pairing.step.queued")
        case (_, .ready):
            Text("pairing.step.ready")
        case (_, .failed):
            Text("pairing.step.failed")
        case (_, .skipped):
            Text("pairing.step.skipped")
        case (.dataChannel, .inProgress):
            switch progress.wait {
            case .connecting:
                Text("pairing.step.wifi.connecting \(flow.pcName)")
            case .localNetwork:
                Text("pairing.step.wifi.localNetwork")
            case .approval:
                Text("pairing.step.wifi.approval \(flow.pcName)")
            }
        case (.dataChannel, .done):
            Text("pairing.step.wifi.done \(flow.pcName)")
        case (.bluetooth, .inProgress):
            Text("pairing.step.bluetooth.inProgress")
        case (.bluetooth, .done):
            Text("pairing.step.bluetooth.done")
        case (.notifications, .inProgress):
            Text("pairing.step.notifications.inProgress")
        case (.notifications, .done):
            Text("pairing.step.notifications.done")
        }
    }
}

/// One thing Fenpo does, on the result screen.
private struct AbilityRow: View {
    let ability: SetupAbility
    let works: Bool

    var body: some View {
        HStack(spacing: 12) {
            IconBadge(icon: icon, color: works ? color : .slate, size: 36, cornerRadius: 9)
            VStack(alignment: .leading, spacing: 1) {
                Text(title)
                    .font(.body.weight(.medium))
                    .foregroundStyle(.textPrimary)
                Text(works ? hint : laterHint)
                    .font(.footnote)
                    .foregroundStyle(.textSecondary)
            }
            .fixedSize(horizontal: false, vertical: true)
            Spacer(minLength: 0)
            if works {
                Image(systemName: "checkmark")
                    .font(.body.weight(.semibold))
                    .foregroundStyle(.green)
                    .accessibilityHidden(true)
            }
        }
        .padding(.horizontal, 16)
        .padding(.vertical, 11)
        .frame(minHeight: 52)
        .accessibilityElement(children: .combine)
    }

    private var icon: FenpoIcon {
        switch ability {
        case .files:
            .wifi
        case .background:
            .bluetooth
        case .notifications:
            .bell
        }
    }

    private var color: Color {
        switch ability {
        case .files:
            .leaf
        case .background:
            .blue
        case .notifications:
            .dusk
        }
    }

    private var title: LocalizedStringKey {
        switch ability {
        case .files:
            "pairing.result.files"
        case .background:
            "pairing.result.background"
        case .notifications:
            "pairing.result.notifications"
        }
    }

    private var hint: LocalizedStringKey {
        switch ability {
        case .files:
            "pairing.result.files.hint"
        case .background:
            "pairing.result.background.hint"
        case .notifications:
            "pairing.result.notifications.hint"
        }
    }

    private var laterHint: LocalizedStringKey {
        switch ability {
        case .files:
            "pairing.result.files.hint"
        case .background:
            "pairing.result.background.later"
        case .notifications:
            "pairing.result.notifications.later"
        }
    }
}

/// One pairing step: 36 pt icon, title, state text and a trailing state mark.
struct StepRow: View {
    let icon: FenpoIcon
    let color: Color
    let title: LocalizedStringKey
    let subtitle: Text
    let state: PairingProgress.State

    var body: some View {
        HStack(spacing: 12) {
            IconBadge(icon: icon, color: color, size: 36, cornerRadius: 9)
            VStack(alignment: .leading, spacing: 1) {
                Text(title)
                    .font(.body.weight(.medium))
                    .foregroundStyle(.textPrimary)
                subtitle
                    .font(.footnote)
                    .foregroundStyle(.textSecondary)
            }
            .fixedSize(horizontal: false, vertical: true)
            Spacer(minLength: 0)
            switch state {
            case .done:
                Image(systemName: "checkmark")
                    .font(.body.weight(.semibold))
                    .foregroundStyle(.green)
                    .accessibilityHidden(true)
            case .inProgress:
                ProgressView()
                    .accessibilityHidden(true)
            case .failed:
                Image(systemName: "exclamationmark.circle")
                    .foregroundStyle(.red)
                    .accessibilityHidden(true)
            case .queued, .ready, .skipped:
                EmptyView()
            }
        }
        .padding(.horizontal, 16)
        .padding(.vertical, 11)
        .frame(minHeight: 52)
        .accessibilityElement(children: .combine)
    }
}

#Preview("Light · Türkçe") {
    SetupStepsView(flow: PairingFlowModel(entry: .bluetooth(isQuestioned: false), pairing: SamplePairing(), pcName: "BUGRA-PC"), onClose: {})
        .preview(.light, "tr")
}

#Preview("Dark · English, another PC") {
    SetupStepsView(flow: PairingFlowModel(entry: .bluetooth(isQuestioned: true), pairing: SamplePairing(), pcName: "BUGRA-PC"), onClose: {})
        .preview(.dark, "en")
}

#Preview("Dark · Türkçe, result") {
    let flow = PairingFlowModel(entry: .bluetooth(isQuestioned: false), pairing: SamplePairing(), pcName: "BUGRA-PC")
    flow.skip()
    return SetupStepsView(flow: flow, onClose: {})
        .preview(.dark, "tr")
}
