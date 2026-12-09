namespace Fenpo.VirtualCamera;

/// <summary>
/// Takes a sample from Frame Server's sample allocator and fills it, as raw COM pointers. A sample goes back to the
/// allocator when its last reference is released; with managed wrappers that happened only at a garbage collection,
/// which had to be forced several times a second. Here the caller releases the sample right after queueing it.
/// </summary>
internal static unsafe class AllocatorSample
{
    private static readonly Guid IidAllocatorEx = new("545b3a48-3283-4f62-866f-a62d8f598f9f");

    /// <summary>
    /// Writes into a sample buffer: its address and size.
    /// </summary>
    /// <param name="data">Buffer address.</param>
    /// <param name="length">Buffer size.</param>
    public delegate void Filler(nint data, int length);

    /// <summary>
    /// Gets the allocator interface from the pointer Frame Server hands the stream.
    /// </summary>
    /// <param name="allocator">IUnknown of the allocator.</param>
    /// <returns>IMFVideoSampleAllocatorEx, with a reference the caller releases; 0 when it has none.</returns>
    public static nint Query(nint allocator) => Marshal.QueryInterface(allocator, in IidAllocatorEx, out var result) == 0 ? result : 0;

    /// <summary>
    /// Allocates a sample and fills it.
    /// </summary>
    /// <param name="allocator">IMFVideoSampleAllocatorEx.</param>
    /// <param name="time">Sample time, 100 ns units.</param>
    /// <param name="duration">Sample duration, 100 ns units.</param>
    /// <param name="length">Bytes of picture written.</param>
    /// <param name="token">Frame Server's request token, or 0.</param>
    /// <param name="fill">Writes the picture.</param>
    /// <returns>The IMFSample, with a reference the caller releases once it is queued.</returns>
    public static nint Make(nint allocator, long time, long duration, int length, nint token, Filler fill)
    {
        nint sample = 0, buffer = 0;

        try
        {
            // IMFVideoSampleAllocator::AllocateSample
            Check(((delegate* unmanaged[Stdcall]<nint, nint*, int>)Slot(allocator, 6))(allocator, &sample));

            // IMFSample::SetSampleTime, SetSampleDuration, GetBufferByIndex
            Check(((delegate* unmanaged[Stdcall]<nint, long, int>)Slot(sample, 36))(sample, time));
            Check(((delegate* unmanaged[Stdcall]<nint, long, int>)Slot(sample, 38))(sample, duration));
            Check(((delegate* unmanaged[Stdcall]<nint, uint, nint*, int>)Slot(sample, 40))(sample, 0, &buffer));

            // IMFMediaBuffer::Lock, Unlock, SetCurrentLength
            byte* data;
            uint max;
            Check(((delegate* unmanaged[Stdcall]<nint, byte**, uint*, uint*, int>)Slot(buffer, 3))(buffer, &data, &max, null));

            try
            {
                fill((nint)data, (int)max);
            }
            finally
            {
                ((delegate* unmanaged[Stdcall]<nint, int>)Slot(buffer, 4))(buffer);
            }

            Check(((delegate* unmanaged[Stdcall]<nint, uint, int>)Slot(buffer, 6))(buffer, (uint)length));

            if (token != 0)
            {
                // IMFAttributes::SetUnknown
                var key = Constants.MFSampleExtension_Token;
                Check(((delegate* unmanaged[Stdcall]<nint, Guid*, nint, int>)Slot(sample, 27))(sample, &key, token));
            }

            var made = sample;
            sample = 0;
            return made;
        }
        finally
        {
            if (buffer != 0)
            {
                Marshal.Release(buffer);
            }

            if (sample != 0)
            {
                Marshal.Release(sample);
            }
        }
    }

    private static nint Slot(nint instance, int slot) => (*(nint**)instance)[slot];

    private static void Check(int result)
    {
        if (result < 0)
        {
            throw new COMException("Sample", result);
        }
    }
}
