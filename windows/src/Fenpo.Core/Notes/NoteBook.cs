using System.Text;
using Fenpo.Core.Storage;
using Fenpo.Protocol.V1;
using Google.Protobuf.WellKnownTypes;

namespace Fenpo.Core.Notes;

/// <summary>
/// A note as it is kept.
/// </summary>
/// <param name="Id">UUID, chosen where it was written.</param>
/// <param name="Text">Text; empty once deleted.</param>
/// <param name="Created">When it was written.</param>
/// <param name="Edited">When it was last changed or deleted.</param>
/// <param name="WrittenOn">Name of the device it was written on.</param>
/// <param name="Deleted">Kept without its text for a while, so that the other device deletes it too.</param>
public sealed record StoredNote(string Id, string Text, DateTimeOffset Created, DateTimeOffset Edited, string WrittenOn, bool Deleted = false);

/// <summary>
/// The user's notes to themselves, the same on the PC and the phone (protocol/README.md, Notes to yourself). The last
/// change of a note wins, on both sides by the same rule, so both end with the same list.
/// </summary>
/// <param name="file">Where they are kept.</param>
/// <param name="time">Clock.</param>
/// <param name="device">This PC's name.</param>
public sealed class NoteBook(PrivateFile<List<StoredNote>> file, TimeProvider time, string device)
{
    /// <summary>
    /// Longest text.
    /// </summary>
    public const int LongestText = 4000;

    /// <summary>
    /// Most notes in one message.
    /// </summary>
    public const int MostSent = 200;

    private const int LargestPart = 256 * 1024;

    private static readonly TimeSpan _deletedFor = TimeSpan.FromDays(30);

    private readonly PrivateFile<List<StoredNote>> _file = file;
    private readonly TimeProvider _time = time;
    private readonly string _device = device;
    private readonly Lock _lock = new();
    private List<StoredNote>? _notes;

    /// <summary>
    /// Gets the notes, the last changed first.
    /// </summary>
    public IReadOnlyList<StoredNote> Items
    {
        get
        {
            lock (_lock)
            {
                return [.. Current().Where(n => !n.Deleted).OrderByDescending(n => n.Edited)];
            }
        }
    }

    /// <summary>
    /// Writes a note or changes one.
    /// </summary>
    /// <param name="id">The note to change, or null for a new one.</param>
    /// <param name="text">Text. Empty deletes the note.</param>
    /// <returns>What to tell the other device, or null when nothing changed.</returns>
    public StoredNote? Write(string? id, string text)
    {
        var clean = text.Trim();
        clean = clean.Length > LongestText ? clean[..(char.IsHighSurrogate(clean[LongestText - 1]) ? LongestText - 1 : LongestText)] : clean;

        lock (_lock)
        {
            var before = id is null ? null : Current().Find(n => n.Id == id);

            if (before is null ? clean.Length == 0 : before.Text == clean && !before.Deleted)
            {
                return null;
            }

            var now = Now(before);
            return Keep(before is null
                ? new StoredNote(Guid.NewGuid().ToString(), clean, now, now, _device)
                : before with { Text = clean, Edited = now, Deleted = clean.Length == 0 });
        }
    }

    /// <summary>
    /// Deletes a note.
    /// </summary>
    /// <param name="id">The note.</param>
    /// <returns>What to tell the other device, or null when there is no such note.</returns>
    public StoredNote? Delete(string id) => Items.Any(n => n.Id == id) ? Write(id, string.Empty) : null;

    /// <summary>
    /// Takes the other device's notes.
    /// </summary>
    /// <param name="notes">What it sent.</param>
    /// <returns>True when something changed here.</returns>
    public bool Take(IEnumerable<Note> notes)
    {
        lock (_lock)
        {
            var changed = false;

            foreach (var note in notes)
            {
                if (note.Id.Length is 0 or > 64 || note.Text.Length > LongestText || note.EditedAt is null)
                {
                    continue;
                }

                var edited = note.EditedAt.ToDateTimeOffset();
                var theirs = new StoredNote(note.Id, note.Deleted ? string.Empty : note.Text, note.CreatedAt?.ToDateTimeOffset() ?? edited, edited, note.WrittenOn, note.Deleted);
                var ours = Current().FindIndex(n => n.Id == note.Id);

                // One that was deleted long ago and is not known here has nothing left to delete.
                if (ours < 0 && theirs.Deleted)
                {
                    continue;
                }

                if (ours >= 0 && !Wins(theirs, Current()[ours]))
                {
                    continue;
                }

                if (ours >= 0)
                {
                    Current()[ours] = theirs;
                }
                else
                {
                    Current().Add(theirs);
                }

                changed = true;
            }

            if (changed)
            {
                _file.Write(Current());
            }

            return changed;
        }
    }

    /// <summary>
    /// Everything the other device should have after it came: the last changed first, deleted ones too.
    /// </summary>
    /// <returns>The message.</returns>
    public Protocol.V1.Notes All()
    {
        lock (_lock)
        {
            return ToMessage(Current().OrderByDescending(n => n.Edited).Take(MostSent));
        }
    }

    /// <summary>
    /// The same in messages that stay well below the largest frame: 200 long notes are more than one can hold.
    /// </summary>
    /// <returns>The messages; one without notes when there is none.</returns>
    public IReadOnlyList<Protocol.V1.Notes> AllInParts()
    {
        var parts = new List<Protocol.V1.Notes> { new() };
        var size = 0;

        foreach (var note in All().Notes_)
        {
            var bytes = note.CalculateSize();

            if (size > 0 && size + bytes > LargestPart)
            {
                parts.Add(new Protocol.V1.Notes());
                size = 0;
            }

            parts[^1].Notes_.Add(note);
            size += bytes;
        }

        return parts;
    }

    /// <summary>
    /// Turns notes into the message.
    /// </summary>
    /// <param name="notes">Notes.</param>
    /// <returns>The message.</returns>
    public static Protocol.V1.Notes ToMessage(IEnumerable<StoredNote> notes)
    {
        var message = new Protocol.V1.Notes();
        message.Notes_.AddRange(notes.Select(n => new Note
        {
            Id = n.Id,
            Text = n.Text,
            CreatedAt = Timestamp.FromDateTimeOffset(n.Created),
            EditedAt = Timestamp.FromDateTimeOffset(n.Edited),
            Deleted = n.Deleted,
            WrittenOn = n.WrittenOn,
        }));
        return message;
    }

    private static bool Wins(StoredNote theirs, StoredNote ours)
    {
        if (theirs.Edited != ours.Edited)
        {
            return theirs.Edited > ours.Edited;
        }

        return theirs.Deleted != ours.Deleted ? theirs.Deleted : Encoding.UTF8.GetBytes(theirs.Text).AsSpan().SequenceCompareTo(Encoding.UTF8.GetBytes(ours.Text)) > 0;
    }

    // Whole milliseconds, as phones keep them; a change here always comes after the one before, whatever the clocks say.
    private DateTimeOffset Now(StoredNote? before)
    {
        var now = DateTimeOffset.FromUnixTimeMilliseconds(_time.GetUtcNow().ToUnixTimeMilliseconds());
        return before is not null && before.Edited >= now ? before.Edited.AddMilliseconds(1) : now;
    }

    private StoredNote Keep(StoredNote note)
    {
        var notes = Current();
        var at = notes.FindIndex(n => n.Id == note.Id);

        if (at < 0)
        {
            notes.Add(note);
        }
        else
        {
            notes[at] = note;
        }

        _file.Write(notes);
        return note;
    }

    private List<StoredNote> Current()
    {
        _notes ??= _file.Read() ?? [];
        var oldest = _time.GetUtcNow() - _deletedFor;
        _notes.RemoveAll(n => n.Deleted && n.Edited < oldest);
        return _notes;
    }
}
