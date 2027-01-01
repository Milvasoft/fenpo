using System.Runtime.InteropServices;
using Fenpo.Protocol.V1;

namespace Fenpo.App.Helpers;

/// <summary>
/// The shape Windows' pointer has now, for a phone that draws it.
/// </summary>
internal static unsafe partial class PointerShape
{
    // IDC_* of winuser.h. Windows hands out the same handle for each as long as somebody is signed in.
    private static readonly (ushort Id, PcPointerKind Kind)[] _named =
    [
        (32512, PcPointerKind.Arrow),
        (32513, PcPointerKind.Text),
        (32514, PcPointerKind.Wait),
        (32515, PcPointerKind.Cross),
        (32642, PcPointerKind.SizeFalling),
        (32643, PcPointerKind.SizeRising),
        (32644, PcPointerKind.SizeHorizontal),
        (32645, PcPointerKind.SizeVertical),
        (32646, PcPointerKind.SizeAll),
        (32648, PcPointerKind.No),
        (32649, PcPointerKind.Hand),
        (32650, PcPointerKind.ArrowWait),
        (32651, PcPointerKind.Help),
    ];

    private static readonly Lazy<Dictionary<nint, PcPointerKind>> _kinds = new(() =>
    {
        var kinds = new Dictionary<nint, PcPointerKind>();

        foreach (var (id, kind) in _named)
        {
            kinds.TryAdd(LoadCursorW(0, id), kind);
        }

        return kinds;
    });

    /// <summary>
    /// Looks at it.
    /// </summary>
    /// <returns>Its kind; <see cref="PcPointerKind.InPicture"/> when it is hidden or an app's own.</returns>
    public static PcPointerKind Now()
    {
        var info = new Info { Size = sizeof(Info) };
        return GetCursorInfo(&info) != 0 && info.Flags == 1 && _kinds.Value.TryGetValue(info.Cursor, out var kind) ? kind : PcPointerKind.InPicture;
    }

    [LibraryImport("user32.dll")]
    private static partial nint LoadCursorW(nint module, nint name);

    [LibraryImport("user32.dll")]
    private static partial int GetCursorInfo(Info* info);

    [StructLayout(LayoutKind.Sequential)]
    private struct Info
    {
        public int Size;
        public uint Flags;
        public nint Cursor;
        public int X;
        public int Y;
    }
}
