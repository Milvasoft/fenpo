using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Fenpo.App.Helpers;
using Fenpo.App.Services;
using Fenpo.Core.Notes;
using Microsoft.UI.Dispatching;

namespace Fenpo.App.ViewModels;

/// <summary>
/// One note in the list.
/// </summary>
/// <param name="note">The note.</param>
/// <param name="localization">Strings.</param>
public sealed class NoteRowViewModel(StoredNote note, LocalizationService localization)
{
    /// <summary>Gets the note.</summary>
    public StoredNote Note { get; } = note;

    /// <summary>Gets its text.</summary>
    public string Text => Note.Text;

    /// <summary>Gets when and where it was written.</summary>
    public string Caption { get; } = $"{NotificationRowViewModel.RelativeTime(note.Edited, localization)} · {note.WrittenOn}".TrimEnd(' ', '·');
}

/// <summary>
/// The Notes page.
/// </summary>
public sealed partial class NotesViewModel : ObservableObject, IDisposable
{
    private readonly NotesService _notes;
    private readonly ClipboardSync _clipboard;
    private readonly LocalizationService _localization;
    private readonly DispatcherQueue _dispatcher = DispatcherQueue.GetForCurrentThread();
    private StoredNote? _deleted;

    /// <summary>
    /// Initializes a new instance of the <see cref="NotesViewModel"/> class.
    /// </summary>
    /// <param name="notes">Notes.</param>
    /// <param name="clipboard">Copies a note.</param>
    /// <param name="localization">Strings.</param>
    public NotesViewModel(NotesService notes, ClipboardSync clipboard, LocalizationService localization)
    {
        _notes = notes;
        _clipboard = clipboard;
        _localization = localization;
        _notes.Changed += OnChanged;
        Refresh();
    }

    /// <summary>Gets the notes, last edited first.</summary>
    public ObservableCollection<NoteRowViewModel> Items { get; } = [];

    /// <summary>Gets the most characters of a note.</summary>
    public int LongestText => NoteBook.LongestText;

    /// <summary>Gets or sets a value indicating whether there is none.</summary>
    [ObservableProperty]
    public partial bool IsEmpty { get; set; }

    /// <summary>Gets or sets what is being written.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    public partial string Draft { get; set; } = string.Empty;

    /// <summary>Gets or sets the note that is being changed, or null for a new one.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEditing), nameof(SaveText))]
    public partial StoredNote? Editing { get; set; }

    /// <summary>Gets a value indicating whether a note is being changed.</summary>
    public bool IsEditing => Editing is not null;

    /// <summary>Gets the text of the button.</summary>
    public string SaveText => _localization.GetString(IsEditing ? "Notes_SaveChange" : "Notes_Save");

    /// <summary>Gets or sets a value indicating whether the last deleted note can come back.</summary>
    [ObservableProperty]
    public partial bool CanUndo { get; set; }

    /// <summary>Gets whether something is there to save.</summary>
    public bool HasDraft => !string.IsNullOrWhiteSpace(Draft);

    /// <inheritdoc/>
    public void Dispose() => _notes.Changed -= OnChanged;

    /// <summary>
    /// Copies a note.
    /// </summary>
    /// <param name="row">Row.</param>
    public void Copy(NoteRowViewModel row) => _clipboard.Copy(row.Text);

    /// <summary>
    /// Opens a note in the box.
    /// </summary>
    /// <param name="row">Row.</param>
    public void Edit(NoteRowViewModel row)
    {
        Editing = row.Note;
        Draft = row.Text;
    }

    /// <summary>
    /// Deletes a note; it can be taken back.
    /// </summary>
    /// <param name="row">Row.</param>
    public void Delete(NoteRowViewModel row)
    {
        _deleted = row.Note;

        if (Editing?.Id == row.Note.Id)
        {
            Cancel();
        }

        _notes.Delete(row.Note.Id);
        CanUndo = true;
    }

    [RelayCommand(CanExecute = nameof(HasDraft))]
    private void Save()
    {
        _notes.Write(Editing?.Id, Draft.Trim());
        Cancel();
        CanUndo = false;
    }

    [RelayCommand]
    private void Cancel()
    {
        Editing = null;
        Draft = string.Empty;
    }

    [RelayCommand]
    private void Undo()
    {
        if (_deleted is { } note)
        {
            _notes.Restore(note);
        }

        _deleted = null;
        CanUndo = false;
    }

    private void OnChanged(object? sender, EventArgs e) => _dispatcher.Post(Refresh);

    private void Refresh()
    {
        Items.Clear();

        foreach (var note in _notes.Items)
        {
            Items.Add(new NoteRowViewModel(note, _localization));
        }

        IsEmpty = Items.Count == 0;
    }
}
