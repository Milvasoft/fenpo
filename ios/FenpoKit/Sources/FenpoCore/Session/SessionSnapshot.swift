import Foundation

/// Everything the home screen, the PC tab and the widgets show about the paired PC.
public struct SessionSnapshot: Equatable, Sendable {
    /// The paired PC, or `nil` before pairing.
    public var pc: PairedPC?

    /// Every paired PC, by name; the active one is `pc`.
    public var pcs: [PairedPC]

    /// Connection paths that are up.
    public var links: ChannelLinks

    /// Whether the PC receives the iPhone's notifications (ANCS, "Share System Notifications" in
    /// the iPhone's Bluetooth settings for the PC); `nil` while unknown.
    public var notificationsShared: Bool?

    /// Distance to the PC from the BLE signal.
    public var proximity: Proximity

    /// Start of the text that "Send clipboard" would send.
    public var phoneClipboardPreview: String?

    /// Start of the PC's latest clipboard item.
    public var pcClipboardPreview: String?

    /// Recent photos that are ready to send.
    public var readyPhotoCount: Int

    /// Latest transfers, newest first.
    public var transfers: [TransferRecord]

    /// Transfers in progress.
    public var activeTransfers: [ActiveTransfer]

    /// What plays on the PC; `nil` when nothing does or the PC is not connected.
    public var pcMedia: PCMedia?

    /// What keeps Bluetooth from working until the user does something; `nil` when nothing does.
    public var bluetoothProblem: BluetoothProblem?

    /// The PC does not know this iPhone any more: only pairing again helps.
    public var pairingRemovedOnPC: Bool

    /// Why the PC is not reachable; `nil` while it is, or while Fenpo is still looking for it.
    public var connectionProblem: ConnectionProblem?

    /// Commands the PC's user defined, as the PC last sent them.
    public var commands: [PCCommand]

    /// The connected PC runs commands; `nil` while no PC is connected.
    public var runsCommands: Bool?

    /// One side runs an older Fenpo; `nil` when not, or while no PC is connected.
    public var versionGap: VersionGap?

    /// The PC said how it can be woken.
    public var canWakePC: Bool

    /// What the connected PC offers of the features that show only then.
    public var offered: Set<Feature>

    /// Whether the PC's screen can be opened here; the way there always shows.
    public var pcScreen: PCScreenAccess

    /// Changing to another PC would stop a transfer the user started; a paused one from the PC waits there.
    public var stopsTransfersOnChange: Bool {
        activeTransfers.contains { !$0.isBackup && !($0.isPaused && $0.direction == .fromPC) }
    }

    /// Creates a snapshot.
    public init(
        pc: PairedPC?,
        links: ChannelLinks,
        notificationsShared: Bool? = nil,
        proximity: Proximity,
        phoneClipboardPreview: String?,
        pcClipboardPreview: String?,
        readyPhotoCount: Int,
        transfers: [TransferRecord],
        activeTransfers: [ActiveTransfer] = [],
        pcMedia: PCMedia? = nil,
        bluetoothProblem: BluetoothProblem? = nil,
        pairingRemovedOnPC: Bool = false,
        connectionProblem: ConnectionProblem? = nil,
        commands: [PCCommand] = [],
        runsCommands: Bool? = nil,
        versionGap: VersionGap? = nil,
        canWakePC: Bool = false,
        offered: Set<Feature> = [],
        pcScreen: PCScreenAccess = .noWiFi,
        pcs: [PairedPC]? = nil
    ) {
        self.pc = pc
        self.pcs = pcs ?? pc.map { [$0] } ?? []
        self.links = links
        self.notificationsShared = notificationsShared
        self.proximity = proximity
        self.phoneClipboardPreview = phoneClipboardPreview
        self.pcClipboardPreview = pcClipboardPreview
        self.readyPhotoCount = readyPhotoCount
        self.transfers = transfers
        self.activeTransfers = activeTransfers
        self.pcMedia = pcMedia
        self.bluetoothProblem = bluetoothProblem
        self.pairingRemovedOnPC = pairingRemovedOnPC
        self.connectionProblem = connectionProblem
        self.commands = commands
        self.runsCommands = runsCommands
        self.versionGap = versionGap
        self.canWakePC = canWakePC
        self.offered = offered
        self.pcScreen = pcScreen
    }

    /// State before any pairing.
    public static let unpaired = SessionSnapshot(
        pc: nil,
        links: .none,
        proximity: .unknown,
        phoneClipboardPreview: nil,
        pcClipboardPreview: nil,
        readyPhotoCount: 0,
        transfers: []
    )

    /// The PC is paired and at least one path is up.
    public var isConnected: Bool {
        pc != nil && links.isConnected
    }

    /// Fenpo is still trying the first time and does not know yet whether the PC is there.
    public var isLookingForPC: Bool {
        pc != nil && !isConnected && connectionProblem == nil && !pairingRemovedOnPC
    }
}

/// Why Bluetooth to the paired PC needs the user.
public enum BluetoothProblem: Equatable, Sendable {
    /// The Bluetooth step of pairing was left for later.
    case notSetUp

    /// The picked accessory is, or by its name may be, another PC.
    case otherPC

    /// The Bluetooth pairing was refused or exists on one side only.
    case pairingLost

    /// The key for the Bluetooth channel is lost or differs from the PC's; a new code brings a new one.
    case keyLost
}

/// A transfer that is still moving.
public struct ActiveTransfer: Equatable, Sendable, Identifiable {
    /// Transfer id from the offer.
    public let id: String

    /// First file name.
    public let firstFileName: String

    /// Number of files.
    public let fileCount: Int

    /// Which way the files go.
    public let direction: TransferRecord.Direction

    /// Bytes moved so far.
    public var bytesDone: UInt64

    /// Bytes in the offer.
    public let totalBytes: UInt64

    /// Files moved completely.
    public var filesDone: Int

    /// The connection broke; the transfer goes on by itself once it is back.
    public var isWaiting = false

    /// The user paused it, here or on the PC.
    public var isPaused = false

    /// It can be paused: the PC can go on with it later.
    public var canPause = false

    /// One item of the photo backup, which nobody started by hand.
    public var isBackup = false

    /// Creates a summary.
    public init(id: String, firstFileName: String, fileCount: Int, direction: TransferRecord.Direction, bytesDone: UInt64 = 0, totalBytes: UInt64, filesDone: Int = 0, canPause: Bool = false) {
        self.id = id
        self.firstFileName = firstFileName
        self.fileCount = fileCount
        self.direction = direction
        self.bytesDone = bytesDone
        self.totalBytes = totalBytes
        self.filesDone = filesDone
        self.canPause = canPause
    }

    /// Files not yet moved completely.
    public var filesLeft: Int {
        max(0, fileCount - filesDone)
    }

    /// Progress between 0 and 1.
    public var fraction: Double {
        totalBytes == 0 ? 1 : min(1, Double(bytesDone) / Double(totalBytes))
    }
}

/// Source of the session state and the actions the UI can trigger.
///
/// The real implementation sits on the Fenpo channels; `SampleSession` stands in until then.
public protocol SessionProviding: Sendable {
    /// Returns the current state.
    func snapshot() async -> SessionSnapshot

    /// Asks the PC to lock its Windows session.
    func lockPC() async throws

    /// Tries to reach the PC now instead of at the next planned attempt; returns once that ended.
    /// Ends a disconnection the user asked for.
    func connectNow() async

    /// Leaves the PC and stays away until `connectNow()`; the pairing stays.
    func disconnect() async

    /// Stops a transfer that moves or waits for the connection.
    /// - Parameter id: Transfer id.
    func cancelTransfer(_ id: String) async

    /// Pauses a transfer or lets it go on.
    /// - Parameters:
    ///   - id: Transfer id.
    ///   - isPaused: Pause it, or let it go on.
    func pauseTransfer(_ id: String, _ isPaused: Bool) async

    /// Forgets a paired PC. The others stay; without the active one, the one used before it is active.
    /// - Parameter pcID: PC id.
    func unpair(_ pcID: String) async throws

    /// Leaves the active PC and connects to another paired one.
    /// - Parameter pcID: PC id.
    func use(_ pcID: String) async
}
