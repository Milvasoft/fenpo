import SwiftUI
import WidgetKit

@main
struct FenpoWidgetsBundle: WidgetBundle {
    var body: some Widget {
        SendClipboardControl()
        PasteFromPCControl()
        LockPCControl()
        QuickActionsWidget()
        StatusWidget()
        PCBatteryWidget()
        PasteWidget()
        TransferLiveActivity()
    }
}
