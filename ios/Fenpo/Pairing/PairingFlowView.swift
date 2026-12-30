import FenpoCore
import SwiftUI

/// Pairing from start to end: scan the QR code, then the setup steps.
struct PairingFlowView: View {
    @Environment(AppModel.self) private var model
    @State private var flow: PairingFlowModel

    /// Creates the flow.
    /// - Parameters:
    ///   - entry: Where to start.
    ///   - pairing: Runs the steps.
    ///   - pcName: Name of the paired PC, for a flow that continues a pairing.
    init(entry: PairingEntry, pairing: any PairingProviding, pcName: String) {
        _flow = State(initialValue: PairingFlowModel(entry: entry, pairing: pairing, pcName: pcName))
    }

    var body: some View {
        content
            .onDisappear {
                flow.cancel()
            }
    }

    @ViewBuilder
    private var content: some View {
        switch flow.stage {
        case .scanning:
            ScannerView(onCode: { flow.accept($0) }, onClose: close)
        case .setup:
            SetupStepsView(flow: flow, testConnection: { await model.testConnection() }, onClose: close)
        }
    }

    private func close() {
        flow.cancel()
        Task {
            await model.pairingFinished()
        }
    }
}
