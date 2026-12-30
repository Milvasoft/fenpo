using System.Runtime.InteropServices;

namespace Fenpo.App.Helpers;

/// <summary>
/// Turns the pictures of a screen into H.264, one at a time and without holding any back.
/// </summary>
public abstract unsafe class ScreenEncoder : IDisposable
{
    /// <summary>
    /// Gets what encodes, for the log.
    /// </summary>
    public abstract string Name { get; }

    /// <summary>
    /// Encodes the last picture of a screen.
    /// </summary>
    /// <param name="screen">The screen.</param>
    /// <param name="time">Time of the picture.</param>
    /// <param name="keyFrame">Whether a decoder has to be able to start here.</param>
    /// <returns>H.264 with start codes; empty when the encoder keeps it for now.</returns>
    public abstract byte[] Encode(ScreenPictures screen, TimeSpan time, bool keyFrame);

    /// <summary>
    /// Changes the bitrate from the next picture on.
    /// </summary>
    /// <param name="kbps">Average bitrate while things move.</param>
    public abstract void SetBitrate(uint kbps);

    /// <inheritdoc/>
    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// Calls a COM method by its place in the table.
    /// </summary>
    /// <param name="instance">The object.</param>
    /// <param name="slot">Place of the method.</param>
    /// <returns>Its address.</returns>
    protected static nint Slot(nint instance, int slot) => (*(nint**)instance)[slot];

    /// <summary>
    /// Lets go of an object.
    /// </summary>
    /// <param name="pointer">The object; 0 afterwards.</param>
    protected static void Release(ref nint pointer)
    {
        if (pointer != 0)
        {
            Marshal.Release(pointer);
            pointer = 0;
        }
    }

    /// <summary>
    /// Throws when a call failed.
    /// </summary>
    /// <param name="result">HRESULT.</param>
    /// <param name="what">The call.</param>
    protected static void Check(int result, string what)
    {
        if (result < 0)
        {
            throw new COMException(what, result);
        }
    }

    /// <summary>
    /// Lets go of everything.
    /// </summary>
    /// <param name="disposing">Always true.</param>
    protected abstract void Dispose(bool disposing);
}
