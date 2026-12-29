import FenpoCore
import SwiftUI

/// Notes to yourself: what is written here is on the PC, and the other way round.
struct NotesView: View {
    @Environment(AppModel.self) private var model
    @State private var editing: NoteDraft?
    @State private var deleted: Note?

    private static let undoTime: Duration = .seconds(8)

    var body: some View {
        Group {
            if model.notes.isEmpty {
                ContentUnavailableView {
                    Label("notes.empty.title", systemImage: "note.text")
                } description: {
                    Text("notes.empty.message")
                } actions: {
                    Button("notes.new") {
                        editing = NoteDraft()
                    }
                    .buttonStyle(PrimaryPillButtonStyle())
                    .padding(.horizontal, 40)
                }
                .foregroundStyle(.textPrimary)
            } else {
                list
            }
        }
        .fenpoScreenBackground()
        .navigationTitle("notes.title")
        .navigationBarTitleDisplayMode(.inline)
        .toolbar {
            ToolbarItem(placement: .primaryAction) {
                Button("notes.new", systemImage: "square.and.pencil") {
                    editing = NoteDraft()
                }
            }
        }
        .safeAreaInset(edge: .bottom) {
            if let deleted {
                undoBar(deleted)
                    .transition(.move(edge: .bottom).combined(with: .opacity))
            }
        }
        .fenpoAnimation(value: deleted)
        .task(id: deleted) {
            guard deleted != nil else {
                return
            }
            try? await Task.sleep(for: Self.undoTime)
            if !Task.isCancelled {
                deleted = nil
            }
        }
        .sheet(item: $editing) { draft in
            NoteEditor(draft: draft)
        }
    }

    private var list: some View {
        ScrollView {
            LazyVStack(spacing: 10) {
                ForEach(model.notes) { note in
                    NoteCard(note: note, onEdit: { editing = NoteDraft(note) }, onCopy: { model.copyNote(note) }, onDelete: { delete(note) })
                }
                Text(model.snapshot.offered.contains(.notes) ? "notes.hint.same" : "notes.hint.later")
                    .font(.footnote)
                    .foregroundStyle(.textSecondary)
                    .fixedSize(horizontal: false, vertical: true)
                    .padding(.horizontal, 16)
                    .frame(maxWidth: .infinity, alignment: .leading)
            }
            .padding(.horizontal, 16)
            .padding(.top, 8)
            .padding(.bottom, 24)
            .fenpoAnimation(value: model.notes)
        }
    }

    private func undoBar(_ note: Note) -> some View {
        HStack(spacing: 12) {
            Text("notes.deleted")
                .font(.subheadline)
                .foregroundStyle(.textPrimary)
            Spacer(minLength: 0)
            Button("notes.undo") {
                model.writeNote(note.id, note.text)
                deleted = nil
            }
            .font(.subheadline.weight(.semibold))
            .foregroundStyle(.accent)
            .frame(minHeight: 44)
        }
        .padding(.horizontal, 18)
        .fenpoCard(cornerRadius: 24)
        .padding(.horizontal, 16)
        .padding(.bottom, 8)
    }

    private func delete(_ note: Note) {
        if model.writeNote(note.id, "") {
            deleted = note
        }
    }
}

/// The note that is being written.
struct NoteDraft: Identifiable {
    /// Of this draft, not of the note.
    let id = UUID()

    /// The note that is changed; `nil` for a new one.
    let noteID: String?
    let text: String

    init(_ note: Note? = nil) {
        noteID = note?.id
        text = note?.text ?? ""
    }
}

/// A note in the list; a tap opens it.
private struct NoteCard: View {
    let note: Note
    let onEdit: () -> Void
    let onCopy: () -> Void
    let onDelete: () -> Void

    @Environment(\.locale) private var locale

    var body: some View {
        HStack(alignment: .top, spacing: 4) {
            Button(action: onEdit) {
                VStack(alignment: .leading, spacing: 6) {
                    Text(verbatim: note.text)
                        .foregroundStyle(.textPrimary)
                        .lineLimit(6)
                        .multilineTextAlignment(.leading)
                    Text(verbatim: footer)
                        .font(.footnote)
                        .foregroundStyle(.textSecondary)
                }
                .frame(maxWidth: .infinity, alignment: .leading)
                .contentShape(.rect)
            }
            .buttonStyle(.plain)
            .accessibilityHint("notes.edit")
            Menu {
                Button("notes.copy", systemImage: "doc.on.doc", action: onCopy)
                Button("notes.edit", systemImage: "pencil", action: onEdit)
                Button("notes.delete", systemImage: "trash", role: .destructive, action: onDelete)
            } label: {
                Image(systemName: "ellipsis")
                    .foregroundStyle(.textSecondary)
                    .frame(width: 44, height: 44)
                    .contentShape(.rect)
            }
            .accessibilityLabel("notes.more")
        }
        .padding(.leading, 18)
        .padding(.trailing, 6)
        .padding(.vertical, 12)
        .fenpoCard(cornerRadius: 22)
    }

    private var footer: String {
        let when = note.edited.formatted(.relative(presentation: .named).locale(locale))
        return note.writtenOn.isEmpty ? when : "\(when) · \(note.writtenOn)"
    }
}

/// Writes or changes one note.
private struct NoteEditor: View {
    let draft: NoteDraft

    @Environment(AppModel.self) private var model
    @Environment(\.dismiss) private var dismiss
    @State private var text = ""
    @FocusState private var isTyping: Bool

    private var isTooLong: Bool {
        text.utf16.count > NoteBook.maxTextLength
    }

    var body: some View {
        NavigationStack {
            VStack(spacing: 8) {
                TextEditor(text: $text)
                    .scrollContentBackground(.hidden)
                    .focused($isTyping)
                    .padding(12)
                    .fenpoCard(cornerRadius: 22)
                if isTooLong {
                    Text("notes.tooLong \(NoteBook.maxTextLength)")
                        .font(.footnote)
                        .foregroundStyle(.red)
                        .frame(maxWidth: .infinity, alignment: .leading)
                }
            }
            .padding(16)
            .fenpoScreenBackground()
            .navigationTitle(Text(draft.noteID == nil ? "notes.new" : "notes.edit"))
            .navigationBarTitleDisplayMode(.inline)
            .toolbar {
                ToolbarItem(placement: .cancellationAction) {
                    Button("common.cancel") {
                        dismiss()
                    }
                }
                ToolbarItem(placement: .confirmationAction) {
                    Button("notes.save") {
                        if model.writeNote(draft.noteID, text) {
                            dismiss()
                        }
                    }
                    .disabled(isTooLong || NoteBook.clean(text).isEmpty)
                }
            }
        }
        // Swiping it away would lose what was written.
        .interactiveDismissDisabled(text != draft.text)
        .onAppear {
            text = draft.text
            isTyping = true
        }
    }
}

#Preview("Light · Türkçe") {
    NavigationStack {
        NotesView()
    }
    .sampleModel()
    .preview(.light, "tr")
}

#Preview("Dark · English") {
    NavigationStack {
        NotesView()
    }
    .sampleModel()
    .preview(.dark, "en")
}
