import Foundation

/// Sample data shaped like design/mobile/mobile.html, used until the channels exist and in previews.
public actor SampleSession: SessionProviding {
    private var current: SessionSnapshot

    /// Creates a sample session.
    /// - Parameters:
    ///   - paired: Start with a paired, connected PC.
    ///   - now: Reference time for the transfer dates.
    public init(paired: Bool = true, now: Date = .now) {
        current = paired ? Self.pairedSnapshot(now: now) : .unpaired
    }

    /// Creates a sample session with a given state.
    /// - Parameter snapshot: The state to show.
    public init(snapshot: SessionSnapshot) {
        current = snapshot
    }

    public func snapshot() async -> SessionSnapshot {
        current
    }

    public func lockPC() async throws {
    }

    public func disconnect() async {
        current.links = .none
        current.connectionProblem = .paused
    }

    public func connectNow() async {
    }

    public func cancelTransfer(_ id: String) async {
        current.activeTransfers.removeAll { $0.id == id }
    }

    public func pauseTransfer(_ id: String, _ isPaused: Bool) async {
        for index in current.activeTransfers.indices where current.activeTransfers[index].id == id {
            current.activeTransfers[index].isPaused = isPaused
        }
    }

    public func unpair(_ pcID: String) async throws {
        let left = current.pcs.filter { $0.id != pcID }
        guard let next = current.pc?.id == pcID ? left.first : current.pc else {
            current = .unpaired
            return
        }
        current.pc = next
        current.pcs = left
    }

    public func use(_ pcID: String) async {
        current.pc = current.pcs.first { $0.id == pcID } ?? current.pc
    }

    /// The paired state with a second PC next to the first.
    public static func severalPCs() -> SessionSnapshot {
        var snapshot = pairedSnapshot()
        let isTurkish = Locale.preferredLanguages.first?.hasPrefix("tr") ?? false
        snapshot.pcs.insert(PairedPC(id: "sample-pc-2", name: isTurkish ? "Ev PC" : "Home PC", systemName: "Windows"), at: 0)
        return snapshot
    }

    /// A load for previews and screenshots.
    public static let load = PCLoad(
        processor: 0.23,
        memoryUsed: 9_800_000_000,
        memoryTotal: 17_179_869_184,
        drives: [PCLoad.Drive(id: "C:", free: 121_000_000_000, total: 511_000_000_000), PCLoad.Drive(id: "D:", free: 42_000_000_000, total: 1_000_000_000_000)],
        battery: nil,
        isCharging: false,
        uptime: 190_000
    )

    /// The page open on the PC, for previews and screenshots.
    public static var page: OpenPage {
        let isTurkish = Locale.preferredLanguages.first?.hasPrefix("tr") ?? false
        return OpenPage(
            url: URL(string: "https://example.com/watch")!,
            title: isTurkish ? "Balkonda domates yetiştirmek" : "Growing tomatoes on a balcony",
            app: isTurkish ? "Tarayıcı" : "Browser",
            position: 754
        )
    }

    /// Notes for previews and screenshots.
    /// - Parameters:
    ///   - now: Reference time.
    ///   - turkish: Turkish demo content; by default from the preferred language.
    public static func notes(now: Date = .now, turkish: Bool = Locale.preferredLanguages.first?.hasPrefix("tr") ?? false) -> [Note] {
        let texts = turkish ? ["Yarın 10.00 toplantı, sunumu yanına al", "Süt, ekmek, limon"] : ["Meeting tomorrow at 10, bring the slides", "Milk, bread, lemons"]
        let time = Int64(now.timeIntervalSince1970 * 1_000)
        return texts.enumerated().map { index, text in
            let written = time - Int64(index + 1) * 3_600_000
            return Note(id: "sample-\(index)", text: text, createdMs: written, editedMs: written, writtenOn: index == 0 ? "PC" : "iPhone")
        }
    }

    /// The paired state from the design, with demo content in the app's language: no real names,
    /// people, songs or other apps' trademarks, since the App Store screenshots show it.
    /// - Parameters:
    ///   - now: Reference time for the transfer dates.
    ///   - turkish: Turkish demo content; by default from the preferred language.
    public static func pairedSnapshot(now: Date = .now, turkish: Bool = Locale.preferredLanguages.first?.hasPrefix("tr") ?? false) -> SessionSnapshot {
        func id(_ number: Int) -> UUID {
            UUID(uuidString: "00000000-0000-0000-0000-00000000000\(number)")!
        }
        let demo = turkish ? Demo.turkish : Demo.english
        return SessionSnapshot(
            pc: PairedPC(id: "sample-pc", name: demo.pcName, systemName: "Windows 11"),
            links: ChannelLinks(bluetooth: true, wifi: true, usb: false),
            proximity: .near,
            phoneClipboardPreview: demo.phoneClipboard,
            pcClipboardPreview: demo.pcClipboard,
            readyPhotoCount: 3,
            transfers: [
                TransferRecord(id: id(1), fileName: demo.files[0], direction: .fromPC, date: now.addingTimeInterval(-120), localFileName: demo.files[0]),
                TransferRecord(id: id(2), fileName: "IMG_4835.HEIC", direction: .toPC, date: now.addingTimeInterval(-3_600), folder: demo.picturesFolder),
                TransferRecord(id: id(3), fileName: demo.files[1], direction: .fromPC, date: now.addingTimeInterval(-86_400), localFileName: demo.files[1]),
                TransferRecord(id: id(4), fileName: demo.files[2], direction: .toPC, date: now.addingTimeInterval(-172_800), folder: demo.documentsFolder),
            ],
            activeTransfers: [
                ActiveTransfer(id: "sample", firstFileName: "IMG_4836.MOV", fileCount: 1, direction: .toPC, bytesDone: 123_731_968, totalBytes: 192_937_984, canPause: true),
            ],
            pcMedia: PCMedia(
                appName: demo.player,
                title: demo.song,
                artist: demo.artist,
                isPlaying: true,
                durationMs: 248_000,
                positionMs: 81_000,
                positionAt: now,
                volumePercent: 60,
                canPrevious: true,
                canNext: true
            ),
            commands: [
                PCCommand(id: "1", name: demo.commands[0], asksFirst: false, icon: .folder, color: .blue),
                PCCommand(id: "2", name: demo.commands[1], asksFirst: true, icon: .power, color: .pink),
            ],
            runsCommands: true,
            offered: [.pcSound, .pcScreen, .notes, .pcLoad, .pad, .phoneMic, .extraScreen, .openPage],
            pcScreen: .ready
        )
    }

    /// Made-up content for the sample session.
    private struct Demo {
        let pcName: String
        let phoneClipboard: String
        let pcClipboard: String
        let files: [String]
        let picturesFolder: String
        let documentsFolder: String
        let player: String
        let song: String
        let artist: String
        let commands: [String]

        static let turkish = Demo(
            pcName: "Ofis PC",
            phoneClipboard: "Toplantı 15.30’da, B salonu",
            pcClipboard: "Üçüncü çeyrek raporunun son hali ekte",
            files: ["Sözleşme_v3.pdf", "Bütçe_Ekim.xlsx", "Teklif v2.docx"],
            picturesFolder: "Resimler",
            documentsFolder: "Belgeler",
            player: "Radyo",
            song: "Sabah Yolu",
            artist: "Fenerler",
            commands: ["Çalışma programlarını aç", "Bilgisayarı kapat"]
        )

        static let english = Demo(
            pcName: "Office PC",
            phoneClipboard: "Meeting at 3:30 pm, room B",
            pcClipboard: "Q3 report, final version attached",
            files: ["Contract_v3.pdf", "Budget_October.xlsx", "Proposal v2.docx"],
            picturesFolder: "Pictures",
            documentsFolder: "Documents",
            player: "Radio",
            song: "Morning Drive",
            artist: "The Lanterns",
            commands: ["Open my work apps", "Shut down the PC"]
        )
    }
}
