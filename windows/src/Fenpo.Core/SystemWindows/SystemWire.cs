using System.Buffers.Binary;

namespace Fenpo.Core.SystemWindows;

/// <summary>
/// What Fenpo asks its system helper for (Fenpo.SystemWindows).
/// </summary>
public enum SystemRequest : byte
{
    /// <summary>Puts INPUT records of Windows into the session.</summary>
    Input = 1,

    /// <summary>Puts the pointer on a place.</summary>
    Cursor = 2,

    /// <summary>Takes a picture of the lock screen or of Windows' question for administrator rights.</summary>
    Look = 3,
}

/// <summary>
/// What the helper saw.
/// </summary>
public enum SystemSight : byte
{
    /// <summary>The user's own desktop is in front; Fenpo sees it itself.</summary>
    Desktop = 0,

    /// <summary>A protected one is in front and looks as before.</summary>
    Same = 1,

    /// <summary>A protected one is in front, and its new picture is in the shared memory.</summary>
    New = 2,

    /// <summary>It could not be seen.</summary>
    Failed = 3,
}

/// <summary>
/// The answer to <see cref="SystemRequest.Look"/>.
/// </summary>
/// <param name="Sight">What was seen.</param>
/// <param name="Width">Width of the picture.</param>
/// <param name="Height">Height of it.</param>
/// <param name="Memory">A handle of the shared memory in Fenpo's process when there is a new one, otherwise 0.</param>
public readonly record struct SystemLook(SystemSight Sight, int Width, int Height, long Memory);

/// <summary>
/// The part of a screen to look at.
/// </summary>
/// <param name="Left">Left, in pixels of all screens together.</param>
/// <param name="Top">Top.</param>
/// <param name="Right">Right.</param>
/// <param name="Bottom">Bottom.</param>
/// <param name="WithPointer">Whether the pointer is drawn into the picture.</param>
public readonly record struct SystemArea(int Left, int Top, int Right, int Bottom, bool WithPointer)
{
    private const int _longestSide = 16384;

    /// <summary>Gets a value indicating whether a screen can have this size.</summary>
    public bool IsValid => Right > Left && Bottom > Top && (long)Right - Left <= _longestSide && (long)Bottom - Top <= _longestSide;
}

/// <summary>
/// The bytes between Fenpo and its system helper: a kind, a length and the content, each request on its own. Both sides
/// compile this file.
/// </summary>
public static class SystemWire
{
    /// <summary>
    /// The named pipe of the helper's service.
    /// </summary>
    public const string PipeName = "Fenpo.SystemWindows";

    /// <summary>
    /// The name of the helper's Windows service.
    /// </summary>
    public const string ServiceName = "FenpoSystemWindows";

    /// <summary>
    /// What the helper writes first, so that Fenpo knows it was let in.
    /// </summary>
    public const byte Welcome = 0xF1;

    /// <summary>
    /// Size of the kind and the length.
    /// </summary>
    public const int HeaderSize = 5;

    /// <summary>
    /// Size of one INPUT record on 64-bit Windows.
    /// </summary>
    public const int InputSize = 40;

    /// <summary>
    /// Most INPUT records in one request.
    /// </summary>
    public const int MostInputs = 1024;

    /// <summary>
    /// Size of the answer to <see cref="SystemRequest.Look"/>.
    /// </summary>
    public const int LookSize = 17;

    private const int _cursorSize = 8;
    private const int _areaSize = 17;

    /// <summary>
    /// Writes a request in front of its content.
    /// </summary>
    /// <param name="to">Room for <see cref="HeaderSize"/> bytes.</param>
    /// <param name="request">Kind.</param>
    /// <param name="length">Length of the content.</param>
    public static void WriteHeader(Span<byte> to, SystemRequest request, int length)
    {
        to[0] = (byte)request;
        BinaryPrimitives.WriteInt32LittleEndian(to[1..], length);
    }

    /// <summary>
    /// Reads what comes, and only lets through what this version knows.
    /// </summary>
    /// <param name="from">The <see cref="HeaderSize"/> bytes.</param>
    /// <param name="request">Kind.</param>
    /// <param name="length">Length of the content.</param>
    /// <returns>False when the rest must not be read.</returns>
    public static bool TryReadHeader(ReadOnlySpan<byte> from, out SystemRequest request, out int length)
    {
        request = (SystemRequest)from[0];
        length = BinaryPrimitives.ReadInt32LittleEndian(from[1..]);
        return request switch
        {
            SystemRequest.Input => length is > 0 and <= InputSize * MostInputs && length % InputSize == 0,
            SystemRequest.Cursor => length == _cursorSize,
            SystemRequest.Look => length == _areaSize,
            _ => false,
        };
    }

    /// <summary>
    /// Writes a place of the pointer as a whole request.
    /// </summary>
    /// <param name="x">Left.</param>
    /// <param name="y">Top.</param>
    /// <returns>The request.</returns>
    public static byte[] Cursor(int x, int y)
    {
        var bytes = new byte[HeaderSize + _cursorSize];
        WriteHeader(bytes, SystemRequest.Cursor, _cursorSize);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(HeaderSize), x);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(HeaderSize + 4), y);
        return bytes;
    }

    /// <summary>
    /// Reads a place of the pointer.
    /// </summary>
    /// <param name="content">Content of the request.</param>
    /// <returns>The place.</returns>
    public static (int X, int Y) ReadCursor(ReadOnlySpan<byte> content) => (BinaryPrimitives.ReadInt32LittleEndian(content), BinaryPrimitives.ReadInt32LittleEndian(content[4..]));

    /// <summary>
    /// Writes the wish for a picture as a whole request.
    /// </summary>
    /// <param name="area">What to look at.</param>
    /// <returns>The request.</returns>
    public static byte[] Look(SystemArea area)
    {
        var bytes = new byte[HeaderSize + _areaSize];
        WriteHeader(bytes, SystemRequest.Look, _areaSize);
        var content = bytes.AsSpan(HeaderSize);
        BinaryPrimitives.WriteInt32LittleEndian(content, area.Left);
        BinaryPrimitives.WriteInt32LittleEndian(content[4..], area.Top);
        BinaryPrimitives.WriteInt32LittleEndian(content[8..], area.Right);
        BinaryPrimitives.WriteInt32LittleEndian(content[12..], area.Bottom);
        content[16] = area.WithPointer ? (byte)1 : (byte)0;
        return bytes;
    }

    /// <summary>
    /// Reads what to look at.
    /// </summary>
    /// <param name="content">Content of the request.</param>
    /// <returns>The area.</returns>
    public static SystemArea ReadArea(ReadOnlySpan<byte> content) => new(
        BinaryPrimitives.ReadInt32LittleEndian(content),
        BinaryPrimitives.ReadInt32LittleEndian(content[4..]),
        BinaryPrimitives.ReadInt32LittleEndian(content[8..]),
        BinaryPrimitives.ReadInt32LittleEndian(content[12..]),
        content[16] != 0);

    /// <summary>
    /// Writes what was seen.
    /// </summary>
    /// <param name="look">The answer.</param>
    /// <returns>Its <see cref="LookSize"/> bytes.</returns>
    public static byte[] Answer(SystemLook look)
    {
        var bytes = new byte[LookSize];
        bytes[0] = (byte)look.Sight;
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(1), look.Width);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(5), look.Height);
        BinaryPrimitives.WriteInt64LittleEndian(bytes.AsSpan(9), look.Memory);
        return bytes;
    }

    /// <summary>
    /// Reads what was seen.
    /// </summary>
    /// <param name="bytes">The <see cref="LookSize"/> bytes.</param>
    /// <returns>The answer.</returns>
    public static SystemLook ReadAnswer(ReadOnlySpan<byte> bytes) => new(
        (SystemSight)bytes[0],
        BinaryPrimitives.ReadInt32LittleEndian(bytes[1..]),
        BinaryPrimitives.ReadInt32LittleEndian(bytes[5..]),
        BinaryPrimitives.ReadInt64LittleEndian(bytes[9..]));
}
