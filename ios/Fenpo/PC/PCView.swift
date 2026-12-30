import FenpoCore
import SwiftUI

/// The paired PC: connection paths and actions on the PC.
struct PCView: View {
    @Environment(AppModel.self) private var model
    @Environment(\.scenePhase) private var scenePhase
    @State private var isConfirmingUnpair = false
    @State private var isConfirmingDisconnect = false

    var body: some View {
        @Bindable var model = model

        NavigationStack(path: $model.pcPath) {
            Group {
                if let pc = model.snapshot.pc {
                    ScrollView {
                        VStack(spacing: 0) {
                            PCCard(pc: pc, isConnected: model.snapshot.isConnected, proximity: model.snapshot.proximity, links: model.snapshot.links, isLooking: model.snapshot.isLookingForPC, choice: model.pcChoice)
                                .fenpoAppear(0)
                            versionNotice(pcName: pc.name)
                                .fenpoAppear(1)

                            remoteScreen

                            if let media = model.snapshot.pcMedia, FeatureAccess.isAvailable(.pcMedia) {
                                SectionCaption(title: "pc.section.nowPlaying")
                                    .fenpoAppear(1)
                                NowPlayingCard(media: media) { command in
                                    model.pcMedia(command)
                                }
                                .fenpoAppear(1)
                            }

                            if let page = model.pcPage, model.snapshot.offered.contains(.openPage) {
                                SectionCaption(title: "pc.section.page")
                                    .fenpoAppear(1)
                                PCPageCard(page: page) {
                                    model.open(page)
                                }
                                .fenpoAppear(1)
                            }

                            SectionCaption(title: "pc.section.remote")
                                .fenpoAppear(2)
                            CardRows {
                                NavigationLink(value: AppModel.PCScreen.touchpad) {
                                    LinkRow(icon: .symbol("rectangle.and.hand.point.up.left"), color: .dusk, title: "remote.touchpad")
                                }
                                .buttonStyle(.fenpoRow)
                                .disabled(!FeatureAccess.isAvailable(.remoteControl))
                                NavigationLink(value: AppModel.PCScreen.presenter) {
                                    LinkRow(icon: .symbol("play.rectangle"), color: .bloom, title: "remote.presenter")
                                }
                                .buttonStyle(.fenpoRow)
                                .disabled(!FeatureAccess.isAvailable(.remoteControl))
                                if model.snapshot.offered.contains(.pad) {
                                    Button {
                                        model.isPadOpen = true
                                    } label: {
                                        LinkRow(icon: .symbol("gamecontroller"), color: .leaf, title: "pad.title")
                                    }
                                    .buttonStyle(.fenpoRow)
                                }
                                NavigationLink(value: AppModel.PCScreen.commands) {
                                    LinkRow(icon: .symbol("terminal"), color: .ink, title: "remote.commands")
                                }
                                .buttonStyle(.fenpoRow)
                                .disabled(!FeatureAccess.isAvailable(.pcCommands))
                                BroadcastPickerRow()
                                    .disabled(!FeatureAccess.isAvailable(.screenMirror))
                            }
                            .fenpoAppear(2)
                            Text("remote.screen.hint")
                                .font(.footnote)
                                .foregroundStyle(.textSecondary)
                                .padding(.horizontal, 16)
                                .padding(.top, 6)
                                .frame(maxWidth: .infinity, alignment: .leading)
                                .fenpoAppear(2)

                            pcOnPhone

                            notes

                            if model.snapshot.offered.contains(.pcLoad) {
                                SectionCaption(title: "pc.section.load")
                                    .fenpoAppear(1)
                                PCLoadCard()
                                    .fenpoAppear(1)
                            }

                            SectionCaption(title: "pc.section.links")
                                .fenpoAppear(1)
                            CardRows {
                                StatusRow(icon: .bluetooth, color: .blue, title: "link.bluetooth", isUp: model.snapshot.links.bluetooth)
                                StatusRow(icon: .wifi, color: .green, title: model.snapshot.links.way.title, isUp: model.snapshot.links.wifi)
                                StatusRow(icon: .usb, color: .slate, title: "link.usb", isUp: model.snapshot.links.usb)
                            }
                            .fenpoAppear(1)

                            Text("pc.links.hint")
                                .font(.footnote)
                                .foregroundStyle(.textSecondary)
                                .padding(.horizontal, 16)
                                .padding(.top, 6)
                                .frame(maxWidth: .infinity, alignment: .leading)
                                .fenpoAppear(1)

                            SectionCaption(title: "pc.section.actions")
                                .fenpoAppear(3)
                            CardRows {
                                ActionRow(icon: .lock, color: .ink, title: "pc.lock") {
                                    Task { await model.lockPC() }
                                }
                                .disabled(!model.snapshot.isConnected)
                                if model.snapshot.connectionProblem == .paused {
                                    ActionRow(icon: .symbol("link"), color: .green, title: "home.paused.connect") {
                                        Task { await model.connectNow() }
                                    }
                                    .disabled(model.isConnecting)
                                } else {
                                    ActionRow(icon: .symbol("pause"), color: .slate, title: "pc.disconnect") {
                                        isConfirmingDisconnect = true
                                    }
                                }
                                ActionRow(icon: .symbol("xmark"), color: .red, title: "pc.unpair", role: .destructive) {
                                    isConfirmingUnpair = true
                                }
                            }
                            .fenpoAppear(3)
                        }
                        .padding(.horizontal, 16)
                        .padding(.bottom, 24)
                        .fenpoAnimation(value: model.snapshot.pcMedia == nil)
                        .fenpoAnimation(value: model.pcPage)
                        .fenpoAnimation(value: model.snapshot.offered)
                        .fenpoAnimation(value: model.snapshot.connectionProblem)
                    }
                    .confirmationDialog("pc.disconnect.confirm.title \(pc.name)", isPresented: $isConfirmingDisconnect, titleVisibility: .visible) {
                        Button("pc.disconnect") {
                            Task { await model.disconnect() }
                        }
                    } message: {
                        Text("pc.disconnect.confirm.message")
                    }
                    .confirmationDialog("pc.unpair.confirm.title \(pc.name)", isPresented: $isConfirmingUnpair, titleVisibility: .visible) {
                        Button("pc.unpair", role: .destructive) {
                            Task { await model.unpair(pc) }
                        }
                    } message: {
                        Text(model.snapshot.pcs.count > 1 ? "pcs.remove.message" : "pc.unpair.confirm.message")
                    }
                } else if !model.isLoaded {
                    Color.clear
                } else {
                    ContentUnavailableView {
                        Label("pc.empty.title", systemImage: "display")
                    } description: {
                        Text("pc.empty.message")
                    } actions: {
                        Button("home.addPC.button") {
                            model.pairingEntry = .scan
                        }
                        .buttonStyle(PrimaryPillButtonStyle())
                        .padding(.horizontal, 40)
                    }
                    .foregroundStyle(.textPrimary)
                }
            }
            .fenpoScreenBackground()
            .tabHeader("tab.pc")
            .navigationDestination(for: AppModel.PCScreen.self) { screen in
                switch screen {
                case .touchpad:
                    TouchpadView()
                case .presenter:
                    PresenterView()
                case .commands:
                    PCCommandsView()
                case .notes:
                    NotesView()
                }
            }
        }
        // Asked when the user looks, never on a timer.
        .onAppear {
            model.lookForPCPage()
        }
        .onChange(of: scenePhase) {
            if scenePhase == .active {
                model.lookForPCPage()
            }
        }
        .onChange(of: model.snapshot.offered.contains(.openPage)) {
            model.lookForPCPage()
        }
    }
}

extension PCView {
    /// The PC's screen, near the top and always there: when the PC does not allow it, the screen behind it
    /// asks the PC's user or says what to do.
    @ViewBuilder
    private var remoteScreen: some View {
        CardRows {
            Button {
                model.openPCScreen()
            } label: {
                RemoteScreenLabel(hint: remoteScreenHint, isUsable: model.snapshot.pcScreen == .ready || model.snapshot.pcScreen == .ask)
            }
            .buttonStyle(.fenpoRow)
            if model.snapshot.offered.contains(.extraScreen) {
                Button {
                    model.openPCScreen(asExtra: true)
                } label: {
                    LinkRow(icon: .symbol("display.2"), color: .leaf, title: "pcScreen.extra.title")
                }
                .buttonStyle(.fenpoRow)
            }
        }
        .padding(.top, 12)
        .fenpoAppear(1)
    }

    private var remoteScreenHint: LocalizedStringKey {
        switch model.snapshot.pcScreen {
        case .ready: "pcScreen.hint.ready"
        case .ask: "pcScreen.hint.ask"
        case .off: "pcScreen.hint.off"
        case .noWiFi: "pcScreen.hint.noWiFi"
        }
    }

    /// What comes from the PC to this iPhone, while the PC offers it.
    @ViewBuilder
    private var pcOnPhone: some View {
        let hasSound = model.snapshot.offered.contains(.pcSound) || model.pcSoundPhase != .off
        let hasMic = model.snapshot.offered.contains(.phoneMic) || model.phoneMic.phase != .off
        if hasSound || hasMic {
            SectionCaption(title: "pc.section.onPhone")
                .fenpoAppear(2)
            if hasSound {
                CardRows {
                    ToggleRow(icon: .symbol("headphones"), color: .dusk, title: "pcSound.title", isOn: Binding(
                        get: { model.pcSoundPhase != .off },
                        set: { model.setPCSound($0) }
                    ))
                }
                .fenpoAppear(2)
                Text("pcSound.hint")
                    .font(.footnote)
                    .foregroundStyle(.textSecondary)
                    .padding(.horizontal, 16)
                    .padding(.top, 6)
                    .frame(maxWidth: .infinity, alignment: .leading)
                    .fenpoAppear(2)
            }
            if hasMic {
                PhoneMicCard()
                    .padding(.top, hasSound ? 12 : 0)
                    .fenpoAppear(2)
            }
        }
    }

    /// Also without a PC that keeps notes, once there are some: they are the user's.
    @ViewBuilder
    private var notes: some View {
        if model.snapshot.offered.contains(.notes) || !model.notes.isEmpty {
            SectionCaption(title: "pc.section.shared")
                .fenpoAppear(2)
            CardRows {
                NavigationLink(value: AppModel.PCScreen.notes) {
                    LinkRow(icon: .symbol("note.text"), color: .leaf, title: "notes.title")
                }
                .buttonStyle(.fenpoRow)
            }
            .fenpoAppear(2)
        }
    }

    /// Says on which side an update brings features the other one has.
    @ViewBuilder
    private func versionNotice(pcName: String) -> some View {
        switch model.snapshot.versionGap {
        case .pcIsOlder:
            NoticeBanner(title: "pc.versionGap.pc.title", message: Text("pc.versionGap.pc.message \(pcName)"))
                .padding(.top, 12)
        case .phoneIsOlder:
            NoticeBanner(title: "pc.versionGap.phone.title", message: Text("pc.versionGap.phone.message"))
                .padding(.top, 12)
        case nil:
            EmptyView()
        }
    }
}

/// What the PC tab is most for: larger than the rows, with the one filled mark of the screen.
private struct RemoteScreenLabel: View {
    let hint: LocalizedStringKey
    /// Filled only while a tap leads to the picture.
    let isUsable: Bool

    var body: some View {
        HStack(spacing: 12) {
            IconBadge(icon: .symbol("display"), color: .bloom)
            VStack(alignment: .leading, spacing: 2) {
                Text("pcScreen.title")
                    .font(.title3.weight(.semibold))
                    .foregroundStyle(.textPrimary)
                Text(hint)
                    .font(.subheadline)
                    .foregroundStyle(.textSecondary)
                    .multilineTextAlignment(.leading)
                    .fixedSize(horizontal: false, vertical: true)
            }
            .frame(maxWidth: .infinity, alignment: .leading)
            Image(systemName: "chevron.right")
                .font(.body.weight(.semibold))
                .foregroundStyle(isUsable ? Color.onAccent : Color.textSecondary)
                .frame(width: 44, height: 44)
                .background(isUsable ? Color.bloom : Color.hairline, in: .circle)
                .accessibilityHidden(true)
        }
        .padding(.horizontal, 16)
        .padding(.vertical, 14)
        .contentShape(.rect)
    }
}

/// A row that opens another screen.
struct LinkRow: View {
    let icon: FenpoIcon
    let color: Color
    let title: LocalizedStringKey

    var body: some View {
        SettingsRowLayout(icon: icon, color: color, title: title) {
            Image(systemName: "chevron.right")
                .font(.footnote.weight(.semibold))
                .foregroundStyle(.textTertiary)
        }
        .contentShape(.rect)
    }
}

/// A row with an icon, a title and "Connected" or "Not connected".
struct StatusRow: View {
    let icon: FenpoIcon
    let color: Color
    let title: LocalizedStringKey
    let isUp: Bool

    var body: some View {
        SettingsRowLayout(icon: icon, color: color, title: title) {
            Text(isUp ? "pc.status.connected" : "pc.status.disconnected")
                .foregroundStyle(.textSecondary)
        }
    }
}

/// A tappable row that runs an action.
struct ActionRow: View {
    let icon: FenpoIcon
    let color: Color
    let title: LocalizedStringKey
    var role: ButtonRole?
    let action: () -> Void

    var body: some View {
        Button(role: role, action: action) {
            SettingsRowLayout(icon: icon, color: color, title: title, titleColor: role == .destructive ? .red : .textPrimary) {
                EmptyView()
            }
            .contentShape(.rect)
        }
        .buttonStyle(.fenpoRow)
    }
}

#Preview("Light · Türkçe") {
    PCView().sampleModel().preview(.light, "tr")
}

#Preview("Dark · English") {
    PCView().sampleModel().preview(.dark, "en")
}

#Preview("Dark · Türkçe, not paired") {
    PCView().sampleModel(paired: false).preview(.dark, "tr")
}

#Preview("Light · English, not paired") {
    PCView().sampleModel(paired: false).preview(.light, "en")
}
