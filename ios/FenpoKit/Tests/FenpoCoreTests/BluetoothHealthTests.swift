import FenpoCore
import Testing

struct BluetoothFaultTests {
    @Test(arguments: [
        ("CBErrorDomain", 14, .pairingRemoved),
        ("CBATTErrorDomain", 5, .accessRefused),
        ("CBATTErrorDomain", 8, .accessRefused),
        ("CBATTErrorDomain", 12, .accessRefused),
        ("CBATTErrorDomain", 15, .accessRefused),
        // Out of range, and an encryption that only took too long.
        ("CBErrorDomain", 6, .other),
        ("CBErrorDomain", 15, .other),
        ("CBATTErrorDomain", 14, .other),
        ("NSCocoaErrorDomain", 14, .other),
    ] as [(String, Int, BluetoothFault)])
    func errorsAreSorted(domain: String, code: Int, fault: BluetoothFault) {
        #expect(BluetoothFault(domain: domain, code: code) == fault)
    }

    @Test
    func onlyLostPairingsStopTheRetries() {
        #expect(BluetoothFault.pairingRemoved.stopsRetrying(inARow: 1, isKnownPC: true))
        #expect(BluetoothFault.accessRefused.stopsRetrying(inARow: 1, isKnownPC: false))
        #expect(!BluetoothFault.accessRefused.stopsRetrying(inARow: 1, isKnownPC: true))
        #expect(BluetoothFault.accessRefused.stopsRetrying(inARow: 2, isKnownPC: true))
        #expect(!BluetoothFault.other.stopsRetrying(inARow: 9, isKnownPC: false))
    }
}

struct SealedMessageHealthTests {
    let start = ContinuousClock.now

    @Test
    func unreadableMessagesForLongMeanALostKey() {
        var health = SealedMessageHealth()
        #expect(!health.isKeyLost(at: start + .seconds(100)))

        health.failed(at: start)
        #expect(!health.isKeyLost(at: start + .seconds(100)))

        health.failed(at: start + .seconds(5))
        #expect(!health.isKeyLost(at: start + .seconds(29)))
        #expect(health.isKeyLost(at: start + .seconds(30)))
    }

    @Test
    func oneReadableMessageClearsIt() {
        var health = SealedMessageHealth()
        health.failed(at: start)
        health.failed(at: start + .seconds(1))
        health.read()
        #expect(!health.isKeyLost(at: start + .seconds(60)))

        health.failed(at: start + .seconds(60))
        health.failed(at: start + .seconds(61))
        #expect(!health.isKeyLost(at: start + .seconds(70)))
    }
}
