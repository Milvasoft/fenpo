import FenpoApple
import FenpoCore
import SwiftUI
import UIKit

/// Settings: appearance and language, features, and the permissions Fenpo depends on.
struct SettingsView: View {
    @Environment(AppModel.self) private var model
    @Environment(AppearanceStore.self) private var appearance
    @Environment(\.openURL) private var openURL

    @AppStorage(ClipboardOnOpen.sharingKey, store: UserDefaults(suiteName: FenpoIdentifiers.appGroup))
    private var clipboardSharing = true

    @AppStorage(ClipboardOnOpen.modeKey, store: UserDefaults(suiteName: FenpoIdentifiers.appGroup))
    private var clipboardOnOpen: ClipboardOnOpen.Mode = .ask

    @AppStorage(FocusSync.enabledKey, store: UserDefaults(suiteName: FenpoIdentifiers.appGroup))
    private var focusSync = true

    @AppStorage(StorageShare.enabledKey, store: UserDefaults(suiteName: FenpoIdentifiers.appGroup))
    private var showsStorage = false

    @AppStorage(PcNotificationPresenter.enabledKey, store: UserDefaults(suiteName: FenpoIdentifiers.appGroup))
    private var pcNotifications = true

    @AppStorage(ScreenshotSender.enabledKey, store: UserDefaults(suiteName: FenpoIdentifiers.appGroup))
    private var sendsScreenshots = false

    @AppStorage(IncomingPhotos.enabledKey, store: UserDefaults(suiteName: FenpoIdentifiers.appGroup))
    private var savesPhotos = false

    #if DEBUG
    @AppStorage("developer.unlocked")
    private var isDeveloperUnlocked = false
    @State private var isDeveloperPresented = false
    @State private var versionTaps = 0
    #endif

    var body: some View {
        NavigationStack {
            ScrollView {
                VStack(spacing: 0) {
                    CardRows {
                        NavigationLink {
                            AppearancePickerView()
                        } label: {
                            SettingsRowLayout(icon: .sun, color: .dusk, title: "settings.appearance") {
                                Text(appearance.preference.title)
                                    .foregroundStyle(.textSecondary)
                                chevron
                            }
                            .contentShape(.rect)
                        }
                        .buttonStyle(.fenpoRow)

                        DisclosureRow(icon: .globe, color: .blue, title: "settings.language", value: Text(verbatim: currentLanguageName)) {
                            openAppSettings()
                        }

                        NavigationLink {
                            HomeLayoutView()
                        } label: {
                            SettingsRowLayout(icon: .home, color: .orange, title: "settings.homeLayout") {
                                chevron
                            }
                            .contentShape(.rect)
                        }
                        .buttonStyle(.fenpoRow)
                    }
                    .fenpoAppear(0)
                    .padding(.top, 8)

                    SectionCaption(title: "settings.section.pcs")
                        .fenpoAppear(0)
                    PairedPCsSection()
                        .fenpoAppear(0)

                    SectionCaption(title: "settings.section.features")
                        .fenpoAppear(1)
                    CardRows {
                        ToggleRow(icon: .clipboard, color: .bloom, title: "settings.clipboardSharing", isOn: $clipboardSharing)
                        SettingsRowLayout(icon: .symbol("arrow.up.doc"), color: .bloom, title: "settings.clipboardOnOpen") {
                            Picker("settings.clipboardOnOpen", selection: $clipboardOnOpen) {
                                ForEach(ClipboardOnOpen.Mode.allCases, id: \.self) { mode in
                                    Text(mode.title).tag(mode)
                                }
                            }
                            .labelsHidden()
                            .pickerStyle(.menu)
                            .tint(.textSecondary)
                        }
                        .disabled(!clipboardSharing)
                        .opacity(clipboardSharing ? 1 : 0.5)
                        NavigationLink {
                            BackTapGuideView()
                        } label: {
                            SettingsRowLayout(icon: .hand, color: .ink, title: "settings.backTap") {
                                Text("home.sendClipboard")
                                    .foregroundStyle(.textSecondary)
                                chevron
                            }
                            .contentShape(.rect)
                        }
                        .buttonStyle(.fenpoRow)
                        ToggleRow(icon: .moon, color: .orange, title: "settings.focus", isOn: $focusSync)
                            .onChange(of: focusSync) {
                                Task { await model.focusSyncChanged() }
                            }
                        ToggleRow(icon: .bell, color: .dusk, title: "settings.pcNotifications", isOn: $pcNotifications)
                        ToggleRow(icon: .symbol("internaldrive"), color: .slate, title: "settings.storage", isOn: $showsStorage)
                            .onChange(of: showsStorage) {
                                Task { await model.storageShareChanged() }
                            }
                        NavigationLink {
                            HotspotSettingsView()
                        } label: {
                            SettingsRowLayout(icon: .symbol("personalhotspot"), color: .green, title: "settings.hotspot") {
                                Text(model.hotspot?.details == nil ? "settings.hotspot.notSet" : "settings.hotspot.set")
                                    .foregroundStyle(.textSecondary)
                                chevron
                            }
                            .contentShape(.rect)
                        }
                        .buttonStyle(.fenpoRow)
                        ToggleRow(icon: .photo, color: .dusk, title: "settings.screenshots", isOn: $sendsScreenshots)
                            .onChange(of: sendsScreenshots) { _, isOn in
                                model.screenshots?.setEnabled(isOn)
                            }
                        NavigationLink {
                            PhotoBackupView()
                        } label: {
                            SettingsRowLayout(icon: .symbol("photo.badge.arrow.down"), color: .leaf, title: "settings.photoBackup") {
                                Text(model.photoBackupStatus.phase == .off ? "settings.photoBackup.off" : "settings.photoBackup.on")
                                    .foregroundStyle(.textSecondary)
                                chevron
                            }
                            .contentShape(.rect)
                        }
                        .buttonStyle(.fenpoRow)
                        ToggleRow(icon: .symbol("square.and.arrow.down"), color: .green, title: "settings.savePhotos", isOn: $savesPhotos)
                            .onChange(of: savesPhotos) { _, isOn in
                                guard isOn else {
                                    return
                                }
                                Task { savesPhotos = await model.allowSavingPhotos() }
                            }
                    }
                    .fenpoAppear(1)
                    if clipboardSharing, let hint = clipboardOnOpen.hint {
                        Text(hint)
                            .font(.footnote)
                            .foregroundStyle(.textSecondary)
                            .padding(.horizontal, 16)
                            .padding(.top, 6)
                            .frame(maxWidth: .infinity, alignment: .leading)
                            .fenpoAppear(1)
                    }
                    Text("settings.focus.hint")
                        .font(.footnote)
                        .foregroundStyle(.textSecondary)
                        .padding(.horizontal, 16)
                        .padding(.top, 6)
                        .frame(maxWidth: .infinity, alignment: .leading)
                        .fenpoAppear(1)

                    SectionCaption(title: "settings.section.permissions")
                        .fenpoAppear(2)
                    CardRows {
                        permissionRow(icon: .bluetooth, color: .blue, title: "settings.permission.bluetooth", state: model.permissions.bluetooth)
                        permissionRow(icon: .wifi, color: .green, title: "settings.permission.localNetwork", state: model.permissions.localNetwork)
                        permissionRow(icon: .paste, color: .slate, title: "settings.permission.paste", state: model.permissions.paste)
                        if model.permissions.photos == .notDetermined {
                            DisclosureRow(icon: .photo, color: .dusk, title: "settings.permission.photos", value: Text(PermissionState.notDetermined.title), valueColor: .textSecondary) {
                                Task { await model.requestPhotoAccess() }
                            }
                        } else {
                            permissionRow(icon: .photo, color: .dusk, title: "settings.permission.photos", state: model.permissions.photos)
                        }
                    }
                    .fenpoAppear(2)
                    Text("settings.permission.paste.note")
                        .font(.footnote)
                        .foregroundStyle(.textSecondary)
                        .padding(.horizontal, 16)
                        .padding(.top, 6)
                        .frame(maxWidth: .infinity, alignment: .leading)
                        .fenpoAppear(2)

                    SectionCaption(title: "settings.section.help")
                        .fenpoAppear(3)
                    CardRows {
                        NavigationLink {
                            DiagnosticReportView()
                        } label: {
                            SettingsRowLayout(icon: .symbol("stethoscope"), color: .slate, title: "settings.report") {
                                chevron
                            }
                            .contentShape(.rect)
                        }
                        .buttonStyle(.fenpoRow)
                    }
                    .fenpoAppear(3)

                    #if DEBUG
                    if isDeveloperUnlocked {
                        SectionCaption(title: "developer.title")
                            .fenpoAppear(4)
                        CardRows {
                            DisclosureRow(icon: .symbol("hammer"), color: .ink, title: "developer.title", value: Text(verbatim: "")) {
                                isDeveloperPresented = true
                            }
                        }
                        .fenpoAppear(4)
                    }
                    #endif

                    versionFooter
                }
                .padding(.horizontal, 16)
                .padding(.bottom, 24)
            }
            .fenpoScreenBackground()
            .tabHeader("tab.settings")
            #if DEBUG
            .navigationDestination(isPresented: $isDeveloperPresented) {
                DeveloperView()
            }
            #endif
            .onAppear(perform: openScreenshotScene)
        }
    }

    /// App version; in debug builds seven taps open the Developer menu. Release builds have no menu.
    private var versionFooter: some View {
        Text(verbatim: "Fenpo \(LocalDevice.appVersion) (\(Bundle.main.object(forInfoDictionaryKey: "CFBundleVersion") as? String ?? "?"))")
            .font(.footnote)
            .foregroundStyle(.textTertiary)
            .frame(maxWidth: .infinity)
            .padding(.top, 28)
            .contentShape(.rect)
            .onTapGesture(perform: revealDeveloperMenu)
    }

    private func revealDeveloperMenu() {
        #if DEBUG
        versionTaps += 1
        if versionTaps >= 7 {
            versionTaps = 0
            isDeveloperUnlocked = true
            isDeveloperPresented = true
        }
        #endif
    }

    private func openScreenshotScene() {
        #if DEBUG
        if ScreenshotScene.current == .developer {
            isDeveloperPresented = true
        }
        #endif
    }

    private var chevron: some View {
        Image(systemName: "chevron.right")
            .font(.footnote.weight(.semibold))
            .foregroundStyle(.textTertiary)
    }

    /// Name of the language the app runs in, in that language ("Türkçe", "English").
    private var currentLanguageName: String {
        let code = Bundle.main.preferredLocalizations.first ?? "en"
        let language = Locale(identifier: code)
        return language.localizedString(forLanguageCode: code)?.capitalized(with: language) ?? code
    }

    @ViewBuilder
    private func permissionRow(icon: FenpoIcon, color: Color, title: LocalizedStringKey, state: PermissionState) -> some View {
        let value = Text(state.title)
        if state == .allowed {
            ValueRow(icon: icon, color: color, title: title, value: value)
        } else {
            // Only a permission that is off, so the feature cannot work, is in the accent color; one
            // not asked yet or not known just leads to Settings.
            DisclosureRow(icon: icon, color: color, title: title, value: value, valueColor: state == .denied ? .accent : .textSecondary) {
                openAppSettings()
            }
        }
    }

    private func openAppSettings() {
        if let url = URL(string: UIApplication.openSettingsURLString) {
            openURL(url)
        }
    }
}

extension AppearancePreference {
    /// User visible name.
    var title: LocalizedStringKey {
        switch self {
        case .system:
            "appearance.system"
        case .light:
            "appearance.light"
        case .dark:
            "appearance.dark"
        }
    }
}

extension ClipboardOnOpen.Mode {
    /// User visible name.
    var title: LocalizedStringKey {
        switch self {
        case .ask:
            "settings.clipboardOnOpen.ask"
        case .automatic:
            "settings.clipboardOnOpen.automatic"
        case .off:
            "settings.clipboardOnOpen.off"
        }
    }

    /// What the choice does, under the features.
    var hint: LocalizedStringKey? {
        switch self {
        case .ask:
            "settings.clipboardOnOpen.ask.hint"
        case .automatic:
            "settings.clipboardOnOpen.automatic.hint"
        case .off:
            nil
        }
    }
}

extension PermissionState {
    /// User visible state.
    var title: LocalizedStringKey {
        switch self {
        case .allowed:
            "permission.allowed"
        case .denied:
            "permission.denied"
        case .notDetermined:
            "permission.notDetermined"
        case .unknown:
            "permission.unknown"
        }
    }
}

#Preview("Light · Türkçe") {
    SettingsView().sampleModel().preview(.light, "tr")
}

#Preview("Dark · Türkçe") {
    SettingsView().sampleModel().preview(.dark, "tr")
}

#Preview("Light · English") {
    SettingsView().sampleModel().preview(.light, "en")
}

#Preview("Dark · English") {
    SettingsView().sampleModel().preview(.dark, "en")
}
