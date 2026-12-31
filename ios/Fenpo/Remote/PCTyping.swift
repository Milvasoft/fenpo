import FenpoCore
import FenpoProtocol
import SwiftUI

/// The keys an iPhone's keyboard lacks and the field that types on the PC. Ctrl, Alt and Shift count
/// for both.
struct PCKeyboard: View {
    @State private var held = HeldKeys()
    let isTyping: FocusState<Bool>.Binding

    var body: some View {
        PCKeyRow(held: $held)
        PCTypingField(held: $held, isTyping: isTyping)
    }
}

/// The field whose text is typed on the PC, letter by letter.
private struct PCTypingField: View {
    @Environment(AppModel.self) private var model
    @State private var typed = ""
    @State private var isResetting = false
    @Binding var held: HeldKeys
    let isTyping: FocusState<Bool>.Binding

    /// The field keeps this many characters; older ones are already on the PC.
    private static let keptCharacters = 40
    /// Without a change for this long, nothing is being dictated.
    private static let dictationPause: Duration = .seconds(5)

    var body: some View {
        TextField("touchpad.type", text: $typed)
            .textInputAutocapitalization(.never)
            .autocorrectionDisabled()
            .submitLabel(.return)
            .focused(isTyping)
            .padding(.horizontal, 16)
            .frame(minHeight: 48)
            .fenpoCard(cornerRadius: 24)
            .onChange(of: typed) { old, new in
                typedChanged(from: old, to: new)
            }
            .onSubmit {
                model.pcInput?.send(held.release(with: .key(.enter)))
                reset()
                isTyping.wrappedValue = true
            }
            .task(id: typed) {
                // Emptying the field while iOS dictation still changes it would type the text twice.
                try? await Task.sleep(for: Self.dictationPause)
                if !Task.isCancelled, typed.count > Self.keptCharacters {
                    reset()
                }
            }
    }

    private func typedChanged(from old: String, to new: String) {
        if isResetting {
            isResetting = false
            return
        }
        for input in TypedTextDiff.inputs(from: old, to: new) {
            guard case .text(let text) = input.action else {
                model.pcInput?.send(held.release(with: input))
                continue
            }
            let (typing, isKey) = held.type(text)
            model.pcInput?.send(typing)
            if isKey {
                // Not text on the PC, so it is none here.
                isResetting = true
                typed = String(new.dropLast(text.count))
            }
        }
    }

    private func reset() {
        guard !typed.isEmpty else {
            return
        }
        isResetting = true
        typed = ""
    }
}

/// The keys an iPhone's keyboard does not have.
private struct PCKeyRow: View {
    @Environment(AppModel.self) private var model
    @Binding var held: HeldKeys

    var body: some View {
        ScrollView(.horizontal, showsIndicators: false) {
            HStack(spacing: 8) {
                KeyButton(label: "key.ctrl", isOn: held.ctrl) { held.ctrl.toggle() }
                KeyButton(label: "key.alt", isOn: held.alt) { held.alt.toggle() }
                KeyButton(label: "key.shift", isOn: held.shift) { held.shift.toggle() }
                Menu {
                    ForEach(PcShortcut.allCases, id: \.self) { shortcut in
                        Button(title(of: shortcut)) {
                            held = HeldKeys()
                            model.pcInput?.send(shortcut.input)
                        }
                    }
                } label: {
                    KeyFace(label: "key.shortcuts")
                }
                KeyButton(label: "key.esc") { send(.escape) }
                KeyButton(label: "key.tab") { send(.tab) }
                KeyButton(systemImage: "arrow.left", label: "key.left") { send(.left) }
                KeyButton(systemImage: "arrow.up", label: "key.up") { send(.up) }
                KeyButton(systemImage: "arrow.down", label: "key.down") { send(.down) }
                KeyButton(systemImage: "arrow.right", label: "key.right") { send(.right) }
                KeyButton(systemImage: "delete.left", label: "key.backspace") { send(.backspace) }
                KeyButton(label: "key.enter") { send(.enter) }
                KeyButton(label: "key.windows") { send(.windows) }
                KeyButton(label: "key.delete") { send(.delete) }
                KeyButton(label: "key.home") { send(.home) }
                KeyButton(label: "key.end") { send(.end) }
                KeyButton(label: "key.pageUp") { send(.pageUp) }
                KeyButton(label: "key.pageDown") { send(.pageDown) }
                Menu {
                    ForEach(1..<13) { number in
                        Button {
                            model.pcInput?.send(held.release(with: .function(number)))
                        } label: {
                            Text(verbatim: "F\(number)")
                        }
                    }
                } label: {
                    KeyFace(label: "key.functions")
                }
            }
            .padding(.horizontal, 2)
        }
    }

    private func send(_ key: Fenpo_V1_PcKeyCode) {
        model.pcInput?.send(held.release(with: .key(key)))
    }

    private func title(of shortcut: PcShortcut) -> LocalizedStringKey {
        switch shortcut {
        case .copy: "shortcut.copy"
        case .paste: "shortcut.paste"
        case .cut: "shortcut.cut"
        case .undo: "shortcut.undo"
        case .selectAll: "shortcut.selectAll"
        case .switchWindow: "shortcut.switchWindow"
        case .closeWindow: "shortcut.closeWindow"
        case .desktop: "shortcut.desktop"
        case .taskManager: "shortcut.taskManager"
        case .middleClick: "shortcut.middleClick"
        }
    }
}

/// A small key of the special key row.
private struct KeyButton: View {
    var systemImage: String?
    let label: LocalizedStringKey
    /// Stays down until the next key; `nil` for a key that is only tapped.
    var isOn: Bool?
    let action: () -> Void

    init(systemImage: String? = nil, label: LocalizedStringKey, isOn: Bool? = nil, action: @escaping () -> Void) {
        self.systemImage = systemImage
        self.label = label
        self.isOn = isOn
        self.action = action
    }

    var body: some View {
        Button(action: action) {
            KeyFace(systemImage: systemImage, label: label, isOn: isOn == true)
        }
        .buttonStyle(.fenpoPress)
        .accessibilityAddTraits(isOn == true ? .isSelected : [])
    }
}

/// How a small key looks.
private struct KeyFace: View {
    var systemImage: String?
    let label: LocalizedStringKey
    var isOn = false

    var body: some View {
        Group {
            if let systemImage {
                Image(systemName: systemImage)
                    .accessibilityLabel(Text(label))
            } else {
                Text(label)
            }
        }
        .font(.subheadline.weight(.semibold))
        .foregroundStyle(isOn ? Color.onAccent : Color.textPrimary)
        .padding(.horizontal, 14)
        .frame(minWidth: 48, minHeight: 40)
        .background(isOn ? Color.bloom : Color.clear, in: .rect(cornerRadius: 14, style: .continuous))
        .fenpoCard(cornerRadius: 14)
    }
}
