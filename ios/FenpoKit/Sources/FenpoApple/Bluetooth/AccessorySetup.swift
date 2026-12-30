#if os(iOS)
import AccessorySetupKit
@preconcurrency import CoreBluetooth
import FenpoCore
import UIKit

/// Adds the PC as an accessory through AccessorySetupKit, which lets iOS relaunch Fenpo after a
/// force quit or a Bluetooth toggle (RESEARCH §6). Create once at launch and call `activate()`.
@MainActor
public final class AccessorySetup {
    /// Why the picker did not return an accessory.
    public enum Error: Swift.Error, Equatable, Sendable {
        /// The user closed the picker.
        case cancelled

        /// The picked accessory has no Bluetooth identifier.
        case missingBluetoothIdentifier

        /// The session is not activated yet.
        case notActivated
    }

    private let session = ASAccessorySession()
    private var isActivated = false
    /// iOS reported the session as active; the picker and `accessories` work from then on.
    private var isReady = false
    private var pickerContinuation: CheckedContinuation<ASAccessory, Swift.Error>?
    /// Name and picture for the open picker, while it lists the PCs under their own names.
    private var listing: (name: String, image: UIImage)?
    /// Accessories found since the picker opened.
    private var discovered: [ASAccessory] = []
    /// The picker that shows the PCs under their own names stayed empty; the next one leaves the list to iOS.
    private var usesPlainPicker = false
    private let log = FenpoLog("AccessorySetup")

    /// Accessories this app has added.
    public private(set) var accessories: [ASAccessory] = []

    /// Called when `accessories` changes, also when the user forgets the PC in the iPhone's Settings.
    public var onChange: (() -> Void)?

    /// Whether iOS no longer has this accessory; `false` while that is not known yet.
    /// - Parameter bluetoothIdentifier: Identifier of the accessory.
    public func isGone(_ bluetoothIdentifier: UUID) -> Bool {
        isReady && !accessories.contains { $0.bluetoothIdentifier == bluetoothIdentifier }
    }

    /// Creates the setup helper.
    public init() {
    }

    /// Starts the session. Safe to call more than once.
    public func activate() {
        guard !isActivated else {
            return
        }
        isActivated = true
        session.activate(on: .main) { [weak self] event in
            MainActor.assumeIsolated {
                self?.handle(event)
            }
        }
    }

    /// Waits a few seconds for the session to become active, for a step that starts right after launch.
    public func waitUntilReady() async throws {
        for _ in 0..<50 where !isReady {
            try await Task.sleep(for: .milliseconds(100))
        }
        guard isReady else {
            throw Error.notActivated
        }
    }

    /// Shows the system picker for nearby Fenpo PCs and returns the one the user added. Every Fenpo
    /// PC advertises the same service, so the picker can list another Fenpo PC nearby. By itself iOS
    /// shows each of them under `name`; from iOS 26.1 on Fenpo names them itself (`PCPickerEntry`).
    /// `BLECentral` stops at one whose name does not fit, before bonding, and the user decides. The picker is not narrowed with
    /// `bluetoothNameSubstring`: AccessorySetupKit stops the app (FatalError in
    /// `_validateDiscoveryDescriptor`) for a name that is not listed in Info.plist's
    /// `NSAccessorySetupBluetoothNames`, and a PC's name is only known at pairing (build 94).
    /// - Parameters:
    ///   - name: PC name from pairing, shown in the picker.
    ///   - image: Picture shown in the picker.
    public func pickPC(named name: String, image: UIImage) async throws -> ASAccessory {
        try await waitUntilReady()
        let descriptor = ASDiscoveryDescriptor()
        descriptor.bluetoothServiceUUID = CBUUID(string: BLEChannelIdentifiers.service)
        let item = ASPickerDisplayItem(name: name, productImage: image, descriptor: descriptor)
        discovered = []
        listing = nil
        if #available(iOS 26.1, *) {
            let settings = ASPickerDisplaySettings.default
            if usesPlainPicker {
                settings.options.remove(.filterDiscoveryResults)
            } else {
                settings.options.insert(.filterDiscoveryResults)
                settings.discoveryTimeout = .short
                listing = (name, image)
            }
            session.pickerDisplaySettings = settings
        }
        log.info("Showing the accessory picker, \(self.listing == nil ? "names from iOS" : "own names")")
        defer {
            usesPlainPicker = listing != nil && discovered.isEmpty
            listing = nil
            discovered = []
        }
        return try await showPicker(for: item)
    }

    /// Lists the PCs found so far, each under its own name.
    @available(iOS 26.1, *)
    private func updateListing() {
        guard let listing else {
            return
        }
        let found = discovered.compactMap { $0 as? ASDiscoveredAccessory }
        let names = found.map { $0.bluetoothAdvertisementData?[CBAdvertisementDataLocalNameKey] as? String }
        let entries = PCPickerEntry.list(bluetoothNames: names, pairedName: listing.name, unknownName: "Fenpo")
        log.info("Picker lists \(entries.count) PC(s), \(names.compactMap(\.self).count) with a name")
        let items = entries.map { entry in
            ASDiscoveredDisplayItem(name: entry.name, productImage: listing.image, accessory: found[entry.index])
        }
        let log = log
        session.updatePicker(showing: items) { error in
            if let error {
                log.error("Updating the picker failed: \(String(describing: error))")
            }
        }
    }

    private func showPicker(for item: ASPickerDisplayItem) async throws -> ASAccessory {
        // A step that was given up may still wait for its picker.
        finishPicker(throwing: Error.cancelled)
        return try await withCheckedThrowingContinuation { continuation in
            pickerContinuation = continuation
            session.showPicker(for: [item]) { [weak self] error in
                guard let error else {
                    return
                }
                MainActor.assumeIsolated {
                    self?.finishPicker(throwing: error)
                }
            }
        }
    }

    /// Removes an accessory, e.g. when unpairing.
    /// - Parameter bluetoothIdentifier: Identifier of the accessory to remove.
    public func remove(bluetoothIdentifier: UUID) async throws {
        guard let accessory = accessories.first(where: { $0.bluetoothIdentifier == bluetoothIdentifier }) else {
            return
        }
        try await session.removeAccessory(accessory)
    }

    private func handle(_ event: ASAccessoryEvent) {
        switch event.eventType {
        case .activated:
            isReady = true
            accessories = session.accessories
            log.info("Accessory session active with \(self.accessories.count) accessory(ies)")
            onChange?()
        case .accessoryAdded:
            accessories = session.accessories
            if let accessory = event.accessory, let continuation = pickerContinuation {
                pickerContinuation = nil
                continuation.resume(returning: accessory)
            }
        case .accessoryRemoved, .accessoryChanged:
            accessories = session.accessories
            onChange?()
        case .accessoryDiscovered:
            if #available(iOS 26.1, *), let accessory = event.accessory as? ASDiscoveredAccessory, !discovered.contains(accessory) {
                discovered.append(accessory)
                updateListing()
            }
        case .pickerDidDismiss:
            finishPicker(throwing: Error.cancelled)
        default:
            break
        }
    }

    private func finishPicker(throwing error: Swift.Error) {
        guard let continuation = pickerContinuation else {
            return
        }
        pickerContinuation = nil
        continuation.resume(throwing: error)
    }
}
#endif
