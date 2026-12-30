import PhotosUI
import SwiftUI
import UniformTypeIdentifiers

/// Tab bar with Fenpo, Transfers, PC and Settings, plus the pairing flow on top.
struct RootView: View {
    @Environment(AppModel.self) private var model
    @State private var pickedItems: [PhotosPickerItem] = []

    var body: some View {
        @Bindable var model = model

        TabView(selection: $model.selectedTab) {
            Tab("tab.home", systemImage: "house", value: AppModel.Tab.home) {
                HomeView()
            }
            Tab("tab.transfers", systemImage: "arrow.up.arrow.down", value: AppModel.Tab.transfers) {
                TransfersView()
            }
            Tab("tab.pc", systemImage: "display", value: AppModel.Tab.pc) {
                PCView()
            }
            Tab("tab.settings", systemImage: "gearshape", value: AppModel.Tab.settings) {
                SettingsView()
            }
        }
        .overlay(alignment: .bottom) {
            if let toast = model.toast {
                ToastView(toast: toast)
                    .padding(.bottom, 96)
                    .transition(.move(edge: .bottom).combined(with: .opacity))
            }
        }
        .animation(.snappy, value: model.toast?.id)
        // Only the close button and the PC end the camera; SwiftUI writing false here (for example
        // when a presentation is busy) must not stop it.
        .fullScreenCover(isPresented: Binding(
            get: { model.cameraState != nil || model.isCameraReadyPresented },
            set: { _ in }
        )) {
            if let state = model.cameraState {
                CameraModeView(state: state, session: model.cameraSession, actions: model.cameraActions)
            } else {
                CameraReadyView {
                    model.isCameraReadyPresented = false
                }
            }
        }
        // The PC and the camera itself end it, as above.
        .fullScreenCover(item: Binding(get: { model.capture }, set: { _ in })) { capture in
            CaptureView(capture: capture) {
                model.captureEnded(capture, $0)
            }
        }
        .fullScreenCover(isPresented: $model.isPCScreenOpen) {
            PCScreenView()
        }
        .fullScreenCover(isPresented: $model.isThrowOpen, onDismiss: { model.throwScreenClosed() }) {
            ThrowPhotosView()
        }
        .fullScreenCover(isPresented: $model.isPadOpen) {
            PadView()
        }
        .fullScreenCover(isPresented: $model.isRinging) {
            RingingView(pcName: model.snapshot.pc?.name) {
                model.stopRinging()
            }
        }
        .confirmationDialog(
            "pcs.change.title \(model.pcToConfirm?.name ?? "")",
            isPresented: Binding { model.pcToConfirm != nil } set: { isShown in
                if !isShown {
                    model.pcToConfirm = nil
                }
            },
            titleVisibility: .visible,
            presenting: model.pcToConfirm
        ) { pc in
            Button("pcs.change.confirm") {
                Task { await model.change(to: pc) }
            }
        } message: { _ in
            Text("pcs.change.message")
        }
        .photosPicker(
            isPresented: Bindable(model).isPhotoPickerPresented,
            selection: $pickedItems,
            maxSelectionCount: 50,
            matching: .any(of: [.images, .videos])
        )
        .onChange(of: pickedItems) { _, items in
            guard !items.isEmpty else {
                return
            }
            pickedItems = []
            let pcID = model.snapshot.pc?.id
            Task {
                var urls: [URL] = []
                for item in items {
                    if let file = try? await item.loadTransferable(type: PickedFile.self) {
                        urls.append(file.url)
                    }
                }
                model.sendFiles(urls, to: pcID)
            }
        }
        .fileImporter(isPresented: $model.isFilePickerPresented, allowedContentTypes: [.item], allowsMultipleSelection: true) { result in
            guard case .success(let urls) = result, !urls.isEmpty else {
                return
            }
            let pcID = model.snapshot.pc?.id
            Task {
                let copies = await PickedFile.copies(of: urls)
                if copies.count < urls.count {
                    model.filesUnreadable()
                }
                model.sendFiles(copies, to: pcID)
            }
        }
        .onChange(of: AppRequests.shared.pending, initial: true) { _, request in
            guard let request else {
                return
            }
            AppRequests.shared.pending = nil
            Task {
                // After a cold start the pairing and the list of transfers are read first.
                await model.refresh()
                model.open(request)
            }
        }
        .fullScreenCover(item: $model.pairingEntry) { entry in
            PairingFlowView(entry: entry, pairing: model.pairing, pcName: model.snapshot.pc?.name ?? "")
        }
    }
}

#Preview("Light · English") {
    RootView().sampleModel().preview(.light, "en")
}

#Preview("Dark · Türkçe") {
    RootView().sampleModel().preview(.dark, "tr")
}
