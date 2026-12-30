import FenpoApple
import FenpoCore
import SwiftUI
import UIKit

/// The newest photos as large cards. A flick upward throws the one in front to the PC; sideways goes to the
/// next. The button below does the same without a flick.
struct ThrowPhotosView: View {
    @Environment(AppModel.self) private var model
    @Environment(\.scenePhase) private var scenePhase
    @Environment(\.accessibilityReduceMotion) private var reduceMotion

    @State private var photos: [String: LatestPhotos.Photo] = [:]
    @State private var deck = PhotoDeck()
    @State private var pictures: [String: UIImage] = [:]
    @State private var flights: [Flight] = []
    @State private var thrown = 0
    /// The finger's way on the card in front. Goes back to zero by itself when iOS takes the gesture away.
    @GestureState(resetTransaction: Transaction(animation: .spring(duration: 0.4, bounce: 0.25))) private var pull = Pull()

    /// Where the finger went, once it is clear whether it goes up or to the side.
    private struct Pull: Equatable {
        var isSideways: Bool?
        var offset = CGSize.zero
    }

    /// A card on its way out.
    private struct Flight: Identifiable {
        let id = UUID()
        let photo: LatestPhotos.Photo
        let picture: UIImage?
        let size: CGSize
        let start: CGSize
        let flick: PhotoFlick
    }

    var body: some View {
        ZStack {
            switch model.permissions.photos {
            case .allowed:
                if deck.current == nil, flights.isEmpty {
                    ContentUnavailableView {
                        Label("throw.empty.title", systemImage: "photo")
                    } description: {
                        Text("throw.empty.message")
                    }
                } else {
                    table
                }
            case .notDetermined, .denied, .unknown:
                access
            }
            VStack(spacing: 0) {
                header
                Spacer()
                if model.permissions.photos == .allowed, deck.current != nil {
                    footer
                }
            }
            if let toast = model.toast {
                VStack {
                    Spacer()
                    ToastView(toast: toast)
                        .padding(.bottom, 150)
                }
                .transition(.opacity)
            }
        }
        .animation(.snappy, value: model.toast?.id)
        .frame(maxWidth: .infinity, maxHeight: .infinity)
        .fenpoScreenBackground()
        .sensoryFeedback(.impact(weight: .medium), trigger: thrown)
        .onChange(of: scenePhase, initial: true) {
            if scenePhase == .active {
                reload()
            }
        }
        .onChange(of: model.permissions.photos) {
            reload()
        }
    }

    private var header: some View {
        HStack {
            GlassCircleButton(systemImage: "xmark", label: "throw.close") {
                model.isThrowOpen = false
            }
            Spacer()
            Text("throw.title")
                .font(.headline)
                .foregroundStyle(.textPrimary)
                .accessibilityAddTraits(.isHeader)
            Spacer()
            GlassCircleButton(systemImage: "photo.on.rectangle", label: "throw.library") {
                model.pickInsteadOfThrow()
            }
        }
        .padding(.horizontal, 16)
        .padding(.top, 8)
    }

    private var footer: some View {
        VStack(spacing: 10) {
            Text("throw.hint")
                .font(.footnote)
                .foregroundStyle(.textSecondary)
                .multilineTextAlignment(.center)
                .accessibilityHidden(true)
            Button("throw.send") {
                sendCurrent()
            }
            .buttonStyle(PrimaryPillButtonStyle())
            .disabled(!model.snapshot.isConnected)
        }
        .padding(.horizontal, 24)
        .padding(.bottom, 12)
    }

    /// Before the first time: what the photos are for. The picker works without any permission.
    private var access: some View {
        VStack(spacing: 14) {
            Image(systemName: "photo.stack")
                .font(.system(size: 48))
                .accessibilityHidden(true)
            Text("throw.access.title")
                .font(.title3.weight(.semibold))
            Text("throw.access.message")
                .font(.subheadline)
                .foregroundStyle(.textSecondary)
            if model.permissions.photos == .notDetermined {
                Button("throw.access.button") {
                    Task { await model.requestPhotoAccess() }
                }
                .buttonStyle(PrimaryPillButtonStyle())
            }
            Button("throw.library") {
                model.pickInsteadOfThrow()
            }
            .buttonStyle(SecondaryPillButtonStyle())
        }
        .multilineTextAlignment(.center)
        .foregroundStyle(.textPrimary)
        .padding(24)
        .frame(maxWidth: .infinity)
        .fenpoCard()
        .padding(.horizontal, 16)
    }

    // MARK: - The cards

    @State private var tableSize = CGSize.zero

    private var table: some View {
        ZStack {
            ForEach(neighbours, id: \.photo.id) { neighbour in
                card(neighbour.photo, step: neighbour.step)
            }
            ForEach(flights) { flight in
                FlyingCard(picture: flight.picture, size: flight.size, start: flight.start, flick: flight.flick, fadesOnly: reduceMotion) {
                    flights.removeAll { $0.id == flight.id }
                }
                .transition(.identity)
            }
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity)
        // The whole screen: a photo leaves at its real edge.
        .onGeometryChange(for: CGSize.self) { proxy in
            proxy.size
        } action: { size in
            tableSize = size
        }
        .ignoresSafeArea()
        .task(id: deck.current) {
            await loadPictures()
        }
    }

    private struct Neighbour {
        let photo: LatestPhotos.Photo
        /// 0 in front, -1 and 1 beside it, and so on.
        let step: Int
    }

    private var neighbours: [Neighbour] {
        let shown = deck.shown
        // Two on each side: one that moves out of sight stays until it is there.
        return [-2, -1, 0, 1, 2].compactMap { step in
            let index = deck.index + step
            guard shown.indices.contains(index), let photo = photos[shown[index]] else {
                return nil
            }
            return Neighbour(photo: photo, step: step)
        }
    }

    @ViewBuilder
    private func card(_ photo: LatestPhotos.Photo, step: Int) -> some View {
        let size = size(of: photo)
        let isFront = step == 0
        let side = CGFloat(step) * tableSize.width * 0.82 + (pull.isSideways == true ? pull.offset.width : 0)
        let lift = isFront && pull.isSideways == false ? pull.offset : .zero
        PhotoCard(picture: pictures[photo.id])
            .frame(width: size.width, height: size.height)
            .scaleEffect(isFront ? 1 : 0.92)
            .rotationEffect(.degrees(isFront && !reduceMotion ? Double(lift.width) / 24 : 0))
            .offset(x: side + lift.width, y: lift.height)
            .gesture(drag, including: isFront ? .all : .subviews)
            // A thrown card goes at once: the flying one stands in its place.
            .transition(.asymmetric(insertion: .opacity, removal: .identity))
            .accessibilityElement()
            .accessibilityHidden(!isFront)
            .accessibilityLabel(label(of: photo))
            .accessibilityValue(Text("throw.place \(deck.index + 1) \(deck.shown.count)"))
            .accessibilityAddTraits(.isImage)
            .accessibilityAdjustableAction { direction in
                switch direction {
                case .increment:
                    deck.move(by: 1)
                case .decrement:
                    deck.move(by: -1)
                @unknown default:
                    break
                }
            }
            .accessibilityAction(named: Text("throw.send")) {
                sendCurrent()
            }
    }

    private var drag: some Gesture {
        DragGesture(minimumDistance: 8, coordinateSpace: .global)
            .updating($pull) { value, pull, _ in
                let isSideways = pull.isSideways ?? (abs(value.translation.width) > abs(value.translation.height))
                pull = Pull(isSideways: isSideways, offset: value.translation)
            }
            .onEnded { value in
                ended(value)
            }
    }

    /// The finger let go: a flick up throws, a pull to the side goes on, anything else springs back.
    private func ended(_ value: DragGesture.Value) {
        let way = value.translation
        if pull.isSideways ?? (abs(way.width) > abs(way.height)) {
            let reach = way.width + value.velocity.width * 0.15
            guard abs(reach) > tableSize.width * 0.3 else {
                return
            }
            withAnimation(reduceMotion ? nil : .spring(duration: 0.4)) {
                deck.move(by: reach < 0 ? 1 : -1)
            }
            return
        }
        guard model.snapshot.isConnected, let photo = front else {
            return
        }
        let size = size(of: photo)
        let center = (x: Double(tableSize.width / 2 + way.width), y: Double(tableSize.height / 2 + way.height))
        guard let flick = PhotoFlick(
            center: center,
            velocity: (Double(value.velocity.width), Double(value.velocity.height)),
            screen: (Double(tableSize.width), Double(tableSize.height)),
            photo: (Double(size.width), Double(size.height))
        ) else {
            return
        }
        send(photo, flick: flick, from: way)
    }

    private var front: LatestPhotos.Photo? {
        deck.current.flatMap { photos[$0] }
    }

    /// The button and VoiceOver: as if thrown straight up.
    private func sendCurrent() {
        guard model.snapshot.isConnected, let photo = front else {
            return
        }
        let size = size(of: photo)
        let flick = PhotoFlick.straightUp(
            from: (Double(tableSize.width / 2), Double(tableSize.height / 2)),
            screen: (Double(tableSize.width), Double(tableSize.height)),
            photo: (Double(size.width), Double(size.height))
        )
        if let flick {
            send(photo, flick: flick, from: .zero)
        }
    }

    private func send(_ photo: LatestPhotos.Photo, flick: PhotoFlick, from start: CGSize) {
        let picture = pictures[photo.id]
        thrown += 1
        flights.append(Flight(photo: photo, picture: picture, size: size(of: photo), start: start, flick: flick))
        withAnimation(reduceMotion ? nil : .spring(duration: 0.45)) {
            deck.leave(photo.id)
        }
        Task {
            if await !model.throwPhoto(photo.id, flick: flick, picture: picture) {
                deck.comeBack(photo.id)
            }
        }
    }

    /// As large as fits between the buttons, in the photo's own shape.
    private func size(of photo: LatestPhotos.Photo) -> CGSize {
        let most = CGSize(width: tableSize.width * 0.8, height: tableSize.height * 0.58)
        let shape = min(max(CGFloat(photo.shape), 0.4), 2.5)
        let width = min(most.width, most.height * shape)
        return CGSize(width: max(width, 1), height: max(width / shape, 1))
    }

    private func label(of photo: LatestPhotos.Photo) -> Text {
        guard let takenAt = photo.takenAt else {
            return Text("throw.photo")
        }
        return Text("throw.photo.date \(takenAt.formatted(date: .long, time: .shortened))")
    }

    private func reload() {
        let latest = model.latestPhotos()
        photos = Dictionary(latest.map { ($0.id, $0) }) { first, _ in first }
        deck.update(latest.map(\.id))
    }

    /// Loads the photo in front first, then those beside it, and lets go of the others.
    private func loadPictures() async {
        let near = [0, 1, -1, 2].compactMap { step in
            let index = deck.index + step
            return deck.shown.indices.contains(index) ? deck.shown[index] : nil
        }
        pictures = pictures.filter { near.contains($0.key) }
        for id in near where pictures[id] == nil {
            let picture = await model.picture(of: id)
            guard !Task.isCancelled else {
                return
            }
            pictures[id] = picture
        }
    }
}

/// A photo with round corners; a plain card until its picture is there.
private struct PhotoCard: View {
    let picture: UIImage?

    var body: some View {
        ZStack {
            LinearGradient(colors: [.haze, .dusk], startPoint: .top, endPoint: .bottom)
            if let picture {
                Image(uiImage: picture)
                    .resizable()
                    .scaledToFill()
            }
        }
        // Without this the card would grow with a photo that is wider than its place.
        .frame(minWidth: 0, maxWidth: .infinity, minHeight: 0, maxHeight: .infinity)
        .clipShape(.rect(cornerRadius: 26, style: .continuous))
        .contentShape(.rect(cornerRadius: 26, style: .continuous))
        .shadow(color: Color.ink.opacity(0.25), radius: 18, y: 8)
    }
}

/// A thrown card: goes on in the finger's direction at its speed until it is gone. With Reduce Motion it fades.
private struct FlyingCard: View {
    let picture: UIImage?
    let size: CGSize
    let start: CGSize
    let flick: PhotoFlick
    let fadesOnly: Bool
    let done: () -> Void

    @State private var hasLeft = false

    /// It starts as the finger held it.
    private var tilt: Double {
        guard !fadesOnly else {
            return 0
        }
        return Double(start.width) / 24 + (hasLeft ? flick.angle / 4 : 0)
    }

    var body: some View {
        PhotoCard(picture: picture)
            .frame(width: size.width, height: size.height)
            .rotationEffect(.degrees(tilt))
            .offset(
                x: start.width + (hasLeft && !fadesOnly ? CGFloat(flick.way.right) : 0),
                y: start.height + (hasLeft && !fadesOnly ? CGFloat(flick.way.up) : 0)
            )
            .opacity(hasLeft && fadesOnly ? 0 : 1)
            .allowsHitTesting(false)
            .accessibilityHidden(true)
            .onAppear {
                withAnimation(fadesOnly ? Animation.easeOut(duration: 0.25) : Animation.linear(duration: flick.duration)) {
                    hasLeft = true
                } completion: {
                    done()
                }
            }
    }
}

#Preview("Light · Türkçe") {
    ThrowPhotosView().sampleModel().preview(.light, "tr")
}

#Preview("Dark · English") {
    ThrowPhotosView().sampleModel().preview(.dark, "en")
}
