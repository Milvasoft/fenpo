using Fenpo.Core.Camera;
using Fenpo.Video;

namespace Fenpo.VirtualCamera;

/// <summary>
/// The phone's picture for the virtual camera: reads H.264 frames from <see cref="CameraRing"/>, decodes them with
/// Windows' H.264 decoder to NV12 (on the graphics card when there is one, <see cref="H264Decoder"/>) and keeps the
/// newest frame, scaled to fit by cropping or centring. While the phone sends nothing it shows a dark placeholder, and
/// Fenpo.exe sees that an app has the camera open (it then starts the phone's camera).
/// </summary>
public sealed unsafe partial class PhoneFrames : IDisposable
{
    private static readonly TimeSpan _stale = TimeSpan.FromSeconds(2);

    private int _width;
    private int _height;
    private byte[] _latest;
    private readonly byte[] _packet = new byte[CameraRing.MaxFrame];
    private readonly H264Decoder _decoder;
    private readonly H264Decoder.PictureHandler _onPicture;
    private nint _mapping;
    private byte* _memory;
    private long _last;
    private bool _decoding;
    private bool _hasPicture;

    /// <summary>
    /// Initializes a new instance of the <see cref="PhoneFrames"/> class.
    /// </summary>
    /// <param name="width">The camera's width.</param>
    /// <param name="height">The camera's height.</param>
    public PhoneFrames(int width, int height)
    {
        _width = width;
        _height = height;
        _latest = Placeholder(width, height);
        _decoder = new H264Decoder((uint)width, (uint)height, 0, useGpu: true, ComServer.Log);
        _onPicture = OnPicture;
    }

    /// <summary>
    /// Gets the bytes of a frame.
    /// </summary>
    public int Length => _latest.Length;

    /// <summary>
    /// Changes the camera's size.
    /// </summary>
    /// <param name="width">The camera's width.</param>
    /// <param name="height">The camera's height.</param>
    public void Resize(int width, int height)
    {
        if (width == _width && height == _height)
        {
            return;
        }

        _width = width;
        _height = height;
        _latest = Placeholder(width, height);
        _hasPicture = false;
    }

    /// <summary>
    /// An app opened the camera: the ring is opened (created the first time), marked in use and told the size the app
    /// picked.
    /// </summary>
    public void Start()
    {
        Open();

        if (_memory != null)
        {
            CameraRing.SetRequestedSize(_memory, _width, _height);
            CameraRing.SetReader(_memory, active: true);
        }
    }

    /// <summary>
    /// The app closed the camera.
    /// </summary>
    public void Stop()
    {
        if (_memory != null)
        {
            CameraRing.SetReader(_memory, active: false);
        }

        _decoder.Reset();
        _decoding = false;
        _last = 0;
    }

    /// <summary>
    /// Writes the newest frame into a sample buffer (NV12, stride = width), mirrored when Fenpo.exe asks for it.
    /// </summary>
    /// <param name="target">Sample buffer.</param>
    /// <param name="length">Its size.</param>
    public void Fill(nint target, int length)
    {
        var mirrored = false;

        if (_memory != null)
        {
            CameraRing.SetReader(_memory, active: true);
            Decode();

            // The phone stopped: back to the placeholder rather than a frozen last picture.
            if (_hasPicture && !CameraRing.WriterActive(_memory, _stale))
            {
                Placeholder(_latest, _width, _height);
                _hasPicture = false;
            }

            // Only the phone's picture is mirrored, never the placeholder.
            mirrored = _hasPicture && CameraRing.Mirrored(_memory);
        }

        var sample = new Span<byte>((void*)target, length);

        if (mirrored && length >= _latest.Length && ((_width | _height) & 1) == 0)
        {
            Nv12Mirror.Copy(_latest, sample, _width, _height);
            return;
        }

        new ReadOnlySpan<byte>(_latest, 0, Math.Min(length, _latest.Length)).CopyTo(sample);
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        Stop();
        _decoder.Dispose();

        if (_memory != null)
        {
            UnmapViewOfFile((nint)_memory);
            _memory = null;
        }

        if (_mapping != 0)
        {
            CloseHandle(_mapping);
            _mapping = 0;
        }
    }

    // The media source runs as a service and may create Global names; the signed-in user (Fenpo.exe) may write.
    private void Open()
    {
        if (_memory != null)
        {
            return;
        }

        const string access = "D:(A;;GA;;;SY)(A;;GA;;;LS)(A;;GA;;;BA)(A;;GRGW;;;IU)";

        if (!ConvertStringSecurityDescriptorToSecurityDescriptorW(access, 1, out var descriptor, 0))
        {
            ComServer.Log($"Security descriptor failed: {Marshal.GetLastPInvokeError()}");
            return;
        }

        try
        {
            var attributes = new SecurityAttributes { Length = sizeof(SecurityAttributes), Descriptor = descriptor };
            _mapping = CreateFileMappingW(-1, &attributes, 0x04, (uint)(CameraRing.Size >> 32), (uint)CameraRing.Size, CameraRing.Name);

            if (_mapping == 0)
            {
                ComServer.Log($"Creating the shared memory failed: {Marshal.GetLastPInvokeError()}");
                return;
            }

            _memory = (byte*)MapViewOfFile(_mapping, 0xF001F, 0, 0, (nuint)CameraRing.Size);

            if (_memory == null)
            {
                ComServer.Log($"Mapping the shared memory failed: {Marshal.GetLastPInvokeError()}");
                return;
            }

            CameraRing.Initialize(_memory);
        }
        finally
        {
            LocalFree(descriptor);
        }
    }

    private void Decode()
    {
        while (CameraRing.TryRead(_memory, _last, _packet, out var frame))
        {
            // A jump means frames were skipped: the decoder starts again at the key frame.
            if (frame.Sequence != _last + 1 && _decoding)
            {
                _decoder.Flush();
            }

            _last = frame.Sequence;

            if (!_decoding && !frame.KeyFrame)
            {
                continue;
            }

            try
            {
                _decoder.Decode(new ReadOnlySpan<byte>(_packet, 0, frame.Length), frame.PtsMicroseconds * 10, _onPicture);
                _decoding = true;
            }
            catch (Exception exception)
            {
                ComServer.Log($"Decoding failed: {exception.Message}");
                _decoder.Reset();
                _decoding = false;
            }
        }
    }

    private void OnPicture(in Nv12Picture picture)
    {
        Copy(picture.Luma, picture.Chroma, picture.Stride, picture.Width, picture.Height);
        _hasPicture = true;
    }

    // Decoded NV12 (decoder's size and stride) into the camera's frame. A picture of the same shape is scaled; any other
    // is centred: a larger one cropped, a smaller one with dark borders. The decoder's padding lines (1088 for 1080) are at
    // the bottom and left out.
    private void Copy(byte* luma, byte* chroma, int stride, int decodedWidth, int decodedHeight)
    {
        decodedHeight = decodedHeight switch
        {
            1088 => 1080,
            _ when decodedHeight > _height && decodedHeight - _height < 16 => _height,
            _ => decodedHeight,
        };

        if (decodedWidth != _width && Nv12Scale.SameShape(decodedWidth, decodedHeight, _width, _height))
        {
            fixed (byte* frame = _latest)
            {
                Nv12Scale.Copy(luma, chroma, stride, decodedWidth & ~1, decodedHeight & ~1, frame, _width, _height);
            }

            return;
        }

        var copyWidth = Math.Min(_width, decodedWidth) & ~1;
        var copyHeight = Math.Min(_height, decodedHeight) & ~1;
        var sourceX = ((decodedWidth - copyWidth) / 2) & ~1;
        var sourceY = ((decodedHeight - copyHeight) / 2) & ~1;
        var targetX = ((_width - copyWidth) / 2) & ~1;
        var targetY = ((_height - copyHeight) / 2) & ~1;

        if (copyWidth < _width || copyHeight < _height)
        {
            Placeholder(_latest, _width, _height);
        }

        fixed (byte* target = _latest)
        {
            for (var row = 0; row < copyHeight; row++)
            {
                Buffer.MemoryCopy(luma + ((sourceY + row) * stride) + sourceX, target + ((targetY + row) * _width) + targetX, copyWidth, copyWidth);
            }

            var targetChroma = target + (_width * _height);

            for (var row = 0; row < copyHeight / 2; row++)
            {
                Buffer.MemoryCopy(chroma + (((sourceY / 2) + row) * stride) + sourceX, targetChroma + (((targetY / 2) + row) * _width) + targetX, copyWidth, copyWidth);
            }
        }
    }

    private static byte[] Placeholder(int width, int height)
    {
        var frame = new byte[width * height * 3 / 2];
        Placeholder(frame, width, height);
        return frame;
    }

    // Fenpo's ink colour (#1B1F3B) in NV12: dark, slightly blue.
    private static void Placeholder(byte[] frame, int width, int height)
    {
        frame.AsSpan(0, width * height).Fill(32);

        for (var index = width * height; index + 1 < frame.Length; index += 2)
        {
            frame[index] = 140;
            frame[index + 1] = 124;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SecurityAttributes
    {
        public int Length;
        public nint Descriptor;
        public int Inherit;
    }

    [LibraryImport("advapi32", EntryPoint = "ConvertStringSecurityDescriptorToSecurityDescriptorW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ConvertStringSecurityDescriptorToSecurityDescriptorW(string descriptor, uint revision, out nint result, nint size);

    [LibraryImport("kernel32", EntryPoint = "CreateFileMappingW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    private static partial nint CreateFileMappingW(nint file, SecurityAttributes* attributes, uint protect, uint sizeHigh, uint sizeLow, string name);

    [LibraryImport("kernel32", SetLastError = true)]
    private static partial nint MapViewOfFile(nint mapping, uint access, uint offsetHigh, uint offsetLow, nuint bytes);

    [LibraryImport("kernel32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool UnmapViewOfFile(nint address);

    [LibraryImport("kernel32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseHandle(nint handle);

    [LibraryImport("kernel32")]
    private static partial nint LocalFree(nint memory);
}
