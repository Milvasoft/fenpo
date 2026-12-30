import FenpoCore
import FenpoProtocol
import Testing

struct PairingFailureReasonTests {
    @Test(arguments: [
        (.unspecified, .general),
        (.tokenExpired, .codeExpired),
        (.tokenInvalid, .codeExpired),
        (.rejectedByUser, .refused),
        (.protocolMismatch, .versionMismatch),
        (.noAnswer, .noAnswer),
        (.otherKey, .otherKey),
        (.UNRECOGNIZED(99), .general),
    ] as [(Fenpo_V1_PairingFailure, PairingFailureReason)])
    func pcAnswers(failure: Fenpo_V1_PairingFailure, reason: PairingFailureReason) {
        #expect(PairingFailureReason(failure) == reason)
    }

    /// The PC sends only failures up to the announced value, so every value up to it needs a reason.
    @Test
    func everyAnnouncedFailureHasAReason() {
        #expect(PairingFailureReason.highestFailure == 6)
        for value in 1...PairingFailureReason.highestFailure {
            let failure = Fenpo_V1_PairingFailure(rawValue: Int(value))
            #expect(failure.map(PairingFailureReason.init(_:)) != .general)
        }
    }

    @Test(arguments: [
        ([.unreachable, .unreachable], true, .pcUnreachable),
        ([.unreachable], false, .noWiFi),
        ([], false, .noWiFi),
        ([.unreachable, .localNetworkDenied], true, .localNetworkDenied),
        ([.localNetworkDenied], false, .localNetworkDenied),
        ([.unreachable, .wrongCertificate], true, .wrongCertificate),
    ] as [([AddressFailure], Bool, PairingFailureReason)])
    func addresses(failures: [AddressFailure], hasWiFi: Bool, reason: PairingFailureReason) {
        #expect(PairingFailureReason(addresses: failures, hasWiFi: hasWiFi) == reason)
    }

    @Test
    func anyError() {
        #expect(PairingFailureReason(error: PairingFailureReason.noAnswer) == .noAnswer)
        #expect(PairingFailureReason(error: PairingQRCode.ParseError.notPairingLink) == .notFenpoCode)
        #expect(PairingFailureReason(error: PairingQRCode.ParseError.unsupportedVersion("2")) == .newerCode)
        #expect(PairingFailureReason(error: TimeoutError(duration: .seconds(1))) == .general)
    }

    /// The PC uses the code up with the first request: only failures before it leave the code usable.
    @Test
    func onlyFailuresBeforeTheRequestKeepTheCode() {
        let keeping = PairingFailureReason.allCases.filter(\.keepsCode)
        #expect(Set(keeping) == [.noWiFi, .localNetworkDenied, .pcUnreachable])
    }
}

struct PairingProgressTests {
    @Test
    func stepsRunInOrder() {
        var progress = PairingProgress()
        #expect(progress.current == .dataChannel)
        #expect(progress.state(of: .bluetooth) == .queued)
        #expect(!progress.isPaired)

        progress.complete(.dataChannel)
        #expect(progress.isPaired)
        #expect(progress.current == .bluetooth)
        #expect(progress.state(of: .bluetooth) == .ready)
        #expect(progress.state(of: .notifications) == .queued)

        progress.start(.bluetooth)
        #expect(progress.state(of: .bluetooth) == .inProgress)
        progress.complete(.bluetooth)
        #expect(progress.state(of: .notifications) == .inProgress)
        progress.complete(.notifications)
        #expect(progress.isFinished)
        #expect(progress.current == nil)
    }

    @Test
    func unreachablePCCanBeTriedAgainWithTheSameCode() {
        var progress = PairingProgress()
        progress.wait = .localNetwork
        progress.fail(.dataChannel, .localNetworkDenied)
        #expect(progress.failure == .localNetworkDenied)
        #expect(progress.canTryAgain)

        progress.start(.dataChannel)
        #expect(progress.state(of: .dataChannel) == .inProgress)
        #expect(progress.wait == .connecting)
        #expect(progress.failure == nil)
    }

    @Test(arguments: [PairingFailureReason.refused, .noAnswer, .codeExpired, .connectionLost, .general])
    func usedCodeNeedsANewScan(reason: PairingFailureReason) {
        var progress = PairingProgress()
        progress.fail(.dataChannel, reason)
        #expect(!progress.canTryAgain)

        let started = progress.start(.dataChannel)
        #expect(!started)
        #expect(progress.failure == reason)
    }

    @Test
    func failedBluetoothCanAlwaysBeTriedAgain() {
        var progress = PairingProgress.resumedAtBluetooth
        progress.start(.bluetooth)
        progress.fail(.bluetooth, .pcNotOnBluetooth)
        #expect(progress.state(of: .notifications) == .queued)
        #expect(progress.canTryAgain)

        let started = progress.start(.bluetooth)
        #expect(started)
    }

    @Test
    func skippingBluetoothFinishesThePairing() {
        var progress = PairingProgress.resumedAtBluetooth
        progress.skip(.bluetooth)
        #expect(progress.state(of: .notifications) == .skipped)
        #expect(progress.isFinished)
        #expect(progress.isPaired)
    }

    @Test
    func refusedNotificationsStillFinishThePairing() {
        var progress = PairingProgress.resumedAtBluetooth
        progress.start(.bluetooth)
        progress.complete(.bluetooth)
        progress.fail(.notifications, .notificationsOff)
        #expect(!progress.isFinished)

        progress.skip(.notifications)
        #expect(progress.isFinished)
        #expect(progress.state(of: .bluetooth) == .done)
    }

    @Test
    func nothingCanBeSkippedBeforeThePCAccepted() {
        var progress = PairingProgress()
        progress.skip(.dataChannel)
        progress.skip(.bluetooth)
        #expect(progress == PairingProgress())
    }
}

struct AddressRaceTests {
    private actor Discarded {
        var connections: [String] = []

        func add(_ connection: String) {
            connections.append(connection)
        }
    }

    @Test
    func firstConnectionWinsAndTheRestIsClosed() async {
        let discarded = Discarded()
        let outcome: AddressRace.Outcome<String> = await AddressRace.run(["dead", "slow", "good"], connect: { target in
            switch target {
            case "good":
                return .success(target)
            case "slow":
                // Comes up although it was cancelled: must be closed, not leaked.
                try? await Task.sleep(for: .seconds(60))
                return .success(target)
            default:
                return .failure(.unreachable)
            }
        }, discard: { connection in
            await discarded.add(connection)
        })
        guard case .connected(let winner) = outcome else {
            Issue.record("No connection")
            return
        }
        #expect(winner == "good")
        #expect(await discarded.connections == ["slow"])
    }

    @Test
    func reportsEveryFailure() async {
        let targets: [AddressFailure] = [.unreachable, .wrongCertificate]
        let outcome: AddressRace.Outcome<Int> = await AddressRace.run(targets, connect: { target in
            .failure(target)
        }, discard: { _ in
        })
        guard case .failed(let failures) = outcome else {
            Issue.record("Connected to nothing")
            return
        }
        #expect(failures.count == 2)
        #expect(failures.contains(.unreachable))
        #expect(failures.contains(.wrongCertificate))
    }
}

struct ConnectPatienceTests {
    @Test
    func givesUpAfterTheLimit() {
        var patience = ConnectPatience(limit: .seconds(3), permissionLimit: .seconds(60))
        let early = patience.isOver(after: .seconds(2), isAsking: false)
        let late = patience.isOver(after: .seconds(1), isAsking: false)
        #expect(!early)
        #expect(late)
    }

    @Test
    func waitsForThePermissionAndThenStartsOver() {
        var patience = ConnectPatience(limit: .seconds(3), permissionLimit: .seconds(60))
        let results = [
            patience.isOver(after: .seconds(2), isAsking: false),
            patience.isOver(after: .seconds(50), isAsking: true),
            patience.isOver(after: .seconds(2), isAsking: false),
            patience.isOver(after: .seconds(1), isAsking: false),
        ]
        #expect(results == [false, false, false, true])
    }

    @Test
    func thePermissionHasALimitToo() {
        var patience = ConnectPatience(limit: .seconds(3), permissionLimit: .seconds(60))
        let isOver = patience.isOver(after: .seconds(60), isAsking: true)
        #expect(isOver)
    }
}
