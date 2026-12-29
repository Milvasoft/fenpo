import FenpoCore
import FenpoProtocol
import SwiftUI

/// The field whose text is typed on the PC, letter by letter.
struct PCTypingField: View {
    @Environment(AppModel.self) private var model
    @State private var typed = ""
    @State private var isResetting = false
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
                model.pcInput?.send(.key(.enter))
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
            model.pcInput?.send(input)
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
struct PCKeyRow: View {
    @Environment(AppModel.self) private var model

    var body: some View {
        ScrollView(.horizontal, showsIndicators: false) {
            HStack(spacing: 8) {
                KeyButton(label: "key.esc") { send(.escape) }
                KeyButton(label: "key.tab") { send(.tab) }
                KeyButton(systemImage: "arrow.left", label: "key.left") { send(.left) }
                KeyButton(systemImage: "arrow.up", label: "key.up") { send(.up) }
                KeyButton(systemImage: "arrow.down", label: "key.down") { send(.down) }
                KeyButton(systemImage: "arrow.right", label: "key.right") { send(.right) }
                KeyButton(systemImage: "delete.left", label: "key.backspace") { send(.backspace) }
                KeyButton(label: "key.enter") { send(.enter) }
                KeyButton(label: "key.windows") { send(.windows) }
            }
            .padding(.horizontal, 2)
        }
    }

    private func send(_ key: Fenpo_V1_PcKeyCode) {
        model.pcInput?.send(.key(key))
    }
}

/// A small key of the special key row.
private struct KeyButton: View {
    var systemImage: String?
    let label: LocalizedStringKey
    let action: () -> Void

    init(systemImage: String? = nil, label: LocalizedStringKey, action: @escaping () -> Void) {
        self.systemImage = systemImage
        self.label = label
        self.action = action
    }

    var body: some View {
        Button(action: action) {
            Group {
                if let systemImage {
                    Image(systemName: systemImage)
                        .accessibilityLabel(Text(label))
                } else {
                    Text(label)
                }
            }
            .font(.subheadline.weight(.semibold))
            .foregroundStyle(.textPrimary)
            .padding(.horizontal, 14)
            .frame(minWidth: 48, minHeight: 40)
            .fenpoCard(cornerRadius: 14)
        }
        .buttonStyle(.fenpoPress)
    }
}
