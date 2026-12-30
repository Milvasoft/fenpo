using Fenpo.Core.Input;

namespace Fenpo.Core.Peers;

/// <summary>
/// The user's PCs side by side, as their screens stand on the desk. The mouse goes from one to the next.
/// </summary>
public static class PcRow
{
    /// <summary>
    /// Completes a saved row: this PC is always in it, and what is there twice is left out.
    /// </summary>
    /// <param name="saved">Ids from left to right.</param>
    /// <param name="me">This PC's id.</param>
    /// <returns>The row.</returns>
    public static IReadOnlyList<string> Of(IReadOnlyList<string> saved, string me)
    {
        var row = saved.Distinct().ToList();

        if (!row.Contains(me))
        {
            row.Add(me);
        }

        return row;
    }

    /// <summary>
    /// Puts a PC at the right end, or takes it out.
    /// </summary>
    /// <param name="row">Row.</param>
    /// <param name="id">The PC.</param>
    /// <param name="inside">Whether it stands in the row.</param>
    /// <returns>The new row.</returns>
    public static IReadOnlyList<string> Put(IReadOnlyList<string> row, string id, bool inside) => inside == row.Contains(id) ? row : inside ? [.. row, id] : [.. row.Where(i => i != id)];

    /// <summary>
    /// Moves a PC one place.
    /// </summary>
    /// <param name="row">Row.</param>
    /// <param name="id">The PC.</param>
    /// <param name="left">True for one place to the left.</param>
    /// <returns>The new row; the same one when there is no place to go.</returns>
    public static IReadOnlyList<string> Move(IReadOnlyList<string> row, string id, bool left)
    {
        var moved = row.ToList();
        var from = moved.IndexOf(id);
        var to = left ? from - 1 : from + 1;

        if (from < 0 || to < 0 || to >= moved.Count)
        {
            return row;
        }

        (moved[from], moved[to]) = (moved[to], moved[from]);
        return moved;
    }

    /// <summary>
    /// Tells which PC comes next. One that cannot take the mouse now is passed over.
    /// </summary>
    /// <param name="row">Row.</param>
    /// <param name="from">The PC the mouse leaves.</param>
    /// <param name="side">The side it leaves at.</param>
    /// <param name="takes">Whether a PC can take it.</param>
    /// <returns>The PC, or null when there is none.</returns>
    public static string? Next(IReadOnlyList<string> row, string from, PhoneSide side, Func<string, bool> takes)
    {
        var at = row.ToList().IndexOf(from);

        if (at < 0 || side == PhoneSide.None)
        {
            return null;
        }

        return side == PhoneSide.Left ? row.Take(at).Reverse().FirstOrDefault(takes) : row.Skip(at + 1).FirstOrDefault(takes);
    }
}
