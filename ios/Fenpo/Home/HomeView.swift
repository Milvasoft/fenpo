import FenpoCore
import SwiftUI
import UIKit

/// First tab: the paired PC, its connection paths, then the quick actions and the latest transfers in the user's order.
struct HomeView: View {
    @Environment(AppModel.self) private var model
    @Environment(\.openURL) private var openURL

    @AppStorage(HomeSection.storageKey, store: UserDefaults(suiteName: FenpoIdentifiers.appGroup))
    private var sections = Arrangement<HomeSection>()

    @AppStorage(HomeAction.storageKey, store: UserDefaults(suiteName: FenpoIdentifiers.appGroup))
    private var actions = Arrangement<HomeAction>()

    var body: some View {
        NavigationStack {
            ScrollView {
                VStack(spacing: 0) {
                    if let pc = model.snapshot.pc {
                        PCCard(pc: pc, isConnected: model.snapshot.isConnected, proximity: model.snapshot.proximity, links: model.snapshot.links, isLooking: model.snapshot.isLookingForPC, choice: model.pcChoice)
                            .fenpoAppear(0)
                        if model.snapshot.pairingRemovedOnPC {
                            NoticeBanner(title: "home.pairingRemoved.title", message: Text("home.pairingRemoved.message \(pc.name)"), actionTitle: "home.addPC.button") {
                                model.pairingEntry = .scan
                            }
                            .padding(.top, 12)
                            .fenpoAppear(1)
                        } else {
                            if let problem = model.snapshot.connectionProblem {
                                connectionNotice(problem, pcName: pc.name)
                                    .padding(.top, 12)
                                    .fenpoAppear(1)
                            }
                            if let problem = model.snapshot.bluetoothProblem {
                                bluetoothNotice(problem, pcName: pc.name)
                                    .padding(.top, 12)
                                    .fenpoAppear(1)
                            }
                        }
                        if model.snapshot.notificationsShared == false {
                            NoticeBanner(title: "home.notificationsOff.title", message: Text("home.notificationsOff.message \(pc.name)"))
                                .padding(.top, 12)
                                .fenpoAppear(1)
                        }
                        if let offer = model.clipboardOffer {
                            ClipboardOfferCard(offer: offer, send: { model.sendPasted($0) }, dismiss: { model.dismissClipboardOffer() })
                                .padding(.top, 12)
                                .fenpoAppear(1)
                        }
                        if model.isWhatsNewDue {
                            WhatsNewCard { model.closeWhatsNew() }
                                .padding(.top, 12)
                                .fenpoAppear(1)
                        }
                        ForEach(sections.shown, id: \.self) { section in
                            switch section {
                            case .quickActions:
                                if !actions.shown.isEmpty {
                                    quickActions
                                        .padding(.top, 12)
                                        .fenpoAppear(order(of: section))
                                }
                            case .recentTransfers:
                                if !model.snapshot.transfers.isEmpty {
                                    recentTransfers
                                        .fenpoAppear(order(of: section))
                                }
                            }
                        }
                    } else if model.isLoaded {
                        WelcomeCard {
                            model.pairingEntry = .scan
                        }
                        .fenpoAppear(0)
                        InstallOnPCCard()
                            .padding(.top, 12)
                            .fenpoAppear(1)
                    }
                }
                .padding(.horizontal, 16)
                .padding(.bottom, 24)
                // Notices and offers come and go with the connection.
                .fenpoAnimation(value: model.snapshot.connectionProblem)
                .fenpoAnimation(value: model.snapshot.bluetoothProblem)
                .fenpoAnimation(value: model.clipboardOffer)
                .fenpoAnimation(value: model.isWhatsNewDue)
            }
            .fenpoScreenBackground()
            .navigationDestination(for: TransferRoute.self) { route in
                TransferDetailView(recordID: route.id)
            }
            .tabHeader("app.name") {
                GlassCircleButton(systemImage: "plus", label: "home.addPC.accessibility") {
                    model.pairingEntry = .scan
                }
            }
            .refreshable {
                await model.refresh()
            }
        }
    }

    /// The place of a card when the screen comes in; the PC is the first.
    private func order(of section: HomeSection) -> Int {
        (sections.shown.firstIndex(of: section) ?? 0) + 1
    }

    /// Why the PC is not connected, with the way forward.
    private func connectionNotice(_ problem: ConnectionProblem, pcName: String) -> NoticeBanner {
        let connect: () -> Void = {
            Task { await model.connectNow() }
        }
        return switch problem {
        case .paused:
            NoticeBanner(title: "home.paused.title \(pcName)", message: Text("home.paused.message"), actionTitle: "home.paused.connect", isBusy: model.isConnecting, action: connect)
        case .offline:
            NoticeBanner(title: "home.offline.title", message: Text("home.offline.message \(pcName)"), actionTitle: "home.connectNow", isBusy: model.isConnecting, action: connect)
        case .noWiFi:
            NoticeBanner(title: "pairing.failure.noWiFi.title", message: Text("home.noWiFi.message \(pcName)"), actionTitle: "home.connectNow", isBusy: model.isConnecting, action: connect)
        case .localNetworkDenied:
            NoticeBanner(title: "pairing.failure.localNetwork.title", message: Text("home.localNetwork.message"), actionTitle: "common.openSettings") {
                if let url = URL(string: UIApplication.openSettingsURLString) {
                    openURL(url)
                }
            }
        case .otherDevice:
            NoticeBanner(title: "home.otherDevice.title \(pcName)", message: Text("home.otherDevice.message"), actionTitle: "home.connectNow", isBusy: model.isConnecting, action: connect)
        case .pcUnreachable:
            NoticeBanner(
                title: "home.unreachable.title \(pcName)",
                message: Text(model.snapshot.canWakePC ? "home.unreachable.message.wake" : "home.unreachable.message"),
                actionTitle: "home.connectNow",
                isBusy: model.isConnecting,
                second: model.snapshot.canWakePC ? NoticeBanner.SecondAction(title: "home.wakePC", isBusy: model.isWaking) {
                    Task { await model.wakePC() }
                } : nil,
                action: connect
            )
        }
    }

    /// What Bluetooth waits for, with the button that opens the step.
    private func bluetoothNotice(_ problem: BluetoothProblem, pcName: String) -> NoticeBanner {
        switch problem {
        case .notSetUp:
            NoticeBanner(title: "home.bluetoothNotSetUp.title", message: Text("home.bluetoothNotSetUp.message \(pcName)"), actionTitle: "pairing.connectBluetooth") {
                model.pairingEntry = .bluetooth(isQuestioned: false)
            }
        case .otherPC:
            NoticeBanner(title: "home.bluetoothOtherPC.title", message: Text("home.bluetoothOtherPC.message \(pcName)"), actionTitle: "home.bluetoothOtherPC.button") {
                model.pairingEntry = .bluetooth(isQuestioned: true)
            }
        case .pairingLost:
            NoticeBanner(title: "home.bluetoothLost.title", message: Text("home.bluetoothLost.message \(pcName)"), actionTitle: "pairing.connectBluetooth") {
                model.pairingEntry = .bluetooth(isQuestioned: false)
            }
        case .keyLost:
            NoticeBanner(title: "home.keyLost.title", message: Text("home.keyLost.message \(pcName)"), actionTitle: "home.addPC.button") {
                model.pairingEntry = .scan
            }
        }
    }

    private var cameraSubtitle: Text {
        guard let state = model.cameraState else {
            return Text("home.camera.subtitle")
        }
        return state.consumer.isEmpty ? Text("camera.live") : Text("camera.live.consumer \(state.consumer)")
    }

    private var recentTransfers: some View {
        VStack(spacing: 0) {
            SectionCaption(title: "home.recentTransfers")
            CardRows(separatorInset: 64) {
                ForEach(model.snapshot.transfers.prefix(3)) { record in
                    NavigationLink(value: TransferRoute(id: record.id)) {
                        TransferRow(record: record)
                            .contentShape(.rect)
                    }
                    .buttonStyle(.fenpoRow)
                }
            }
        }
    }

    private var quickActions: some View {
        LazyVGrid(columns: [GridItem(.flexible(), spacing: 10), GridItem(.flexible(), spacing: 10)], spacing: 10) {
            ForEach(actions.shown, id: \.self) { action in
                QuickActionTile(title: action.look.title, subtitle: subtitle(of: action), icon: action.look.icon, color: action.look.color) {
                    run(action)
                }
                .disabled(!model.snapshot.isConnected || !FeatureAccess.isAvailable(action.feature))
            }
        }
    }

    private func subtitle(of action: HomeAction) -> Text {
        let snapshot = model.snapshot
        return switch action {
        case .sendClipboard:
            snapshot.phoneClipboardPreview.map { Text("home.clipboard.preview \($0)") } ?? Text("home.sendClipboard.hint")
        case .pasteFromPC:
            snapshot.pcClipboardPreview.map { Text(verbatim: $0) } ?? Text("home.pasteFromPC.empty")
        case .sendPhotos:
            Text("home.sendPhotos.ready \(snapshot.readyPhotoCount)")
        case .camera:
            cameraSubtitle
        }
    }

    private func run(_ action: HomeAction) {
        switch action {
        case .sendClipboard:
            model.sendClipboard()
        case .pasteFromPC:
            model.pasteFromPC()
        case .sendPhotos:
            model.throwPhotos()
        case .camera:
            // The PC starts the camera; until it does, the screen says how.
            model.isCameraReadyPresented = true
        }
    }
}

/// Shown on the home screen until a PC is paired: what Fenpo is for and the one thing to do now.
struct WelcomeCard: View {
    let action: () -> Void

    var body: some View {
        VStack(alignment: .leading, spacing: 18) {
            LaptopIllustration()
            VStack(alignment: .leading, spacing: 6) {
                Text("welcome.title")
                    .font(.title2.weight(.semibold))
                    .foregroundStyle(.textPrimary)
                    .accessibilityAddTraits(.isHeader)
                Text("welcome.message")
                    .font(.subheadline)
                    .foregroundStyle(.textSecondary)
            }
            .fixedSize(horizontal: false, vertical: true)
            Button("welcome.connect", action: action)
                .buttonStyle(PrimaryPillButtonStyle())
        }
        .padding(18)
        .frame(maxWidth: .infinity, alignment: .leading)
        .fenpoCard()
    }
}

/// Where to get Fenpo for the PC, for people who found the iPhone app first.
struct InstallOnPCCard: View {
    /// Where Fenpo for Windows is, for the PC's browser.
    private static let storePage = URL(string: "https://apps.microsoft.com/detail/9MTTKJ8BV1LG")!

    var body: some View {
        VStack(alignment: .leading, spacing: 10) {
            VStack(alignment: .leading, spacing: 4) {
                Text("welcome.install.title")
                    .font(.headline)
                    .foregroundStyle(.textPrimary)
                Text("welcome.install.message")
                    .font(.footnote)
                    .foregroundStyle(.textSecondary)
            }
            .fixedSize(horizontal: false, vertical: true)
            .accessibilityElement(children: .combine)
            ShareLink(item: Self.storePage) {
                Label("welcome.install.share", systemImage: "square.and.arrow.up")
                    .font(.subheadline.weight(.semibold))
                    .foregroundStyle(.accent)
                    .frame(minHeight: 44)
                    .contentShape(.rect)
            }
            .buttonStyle(.fenpoPress)
        }
        .padding(.horizontal, 18)
        .padding(.top, 16)
        .padding(.bottom, 6)
        .frame(maxWidth: .infinity, alignment: .leading)
        .fenpoCard()
    }
}

#Preview("Light · Türkçe") {
    HomeView().sampleModel().preview(.light, "tr")
}

#Preview("Dark · Türkçe") {
    HomeView().sampleModel().preview(.dark, "tr")
}

#Preview("Light · English") {
    HomeView().sampleModel().preview(.light, "en")
}

#Preview("Dark · English, not paired") {
    HomeView().sampleModel(paired: false).preview(.dark, "en")
}

#Preview("Light · Türkçe, not paired") {
    HomeView().sampleModel(paired: false).preview(.light, "tr")
}
