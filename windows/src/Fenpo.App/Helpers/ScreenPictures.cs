using System.Runtime.InteropServices;
using DirectN;
using Windows.Graphics;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;
using WinRT;

namespace Fenpo.App.Helpers;

/// <summary>
/// Pictures of one of the PC's screens (Windows.Graphics.Capture) in the size and form the encoder takes. Windows draws
/// its border around the screen meanwhile. A picture comes only when something on the screen changed.
/// </summary>
public sealed unsafe partial class ScreenPictures : IDisposable
{
    private static readonly Guid _videoDeviceId = new("10ec4d5b-975a-4689-b9e4-d0aac30fe333");
    private static readonly Guid _videoContextId = new("61f21c45-3c0e-4a74-9cea-67100d9ad5e4");
    private static readonly Guid _dxgiDeviceId = new("54ec77fa-1377-44e6-8c32-88fd5f44c84c");
    private static readonly Guid _dxgiAccessId = new("A9B3D012-3DF2-4EE3-B8D1-8695F457D3C1");
    private static readonly Guid _texture2DId = new("6f15aaf2-d208-4e89-9ab4-489535d34f9c");
    private static readonly Guid _itemInteropId = new("3628E81B-3CAC-4C60-B7F4-23CE0E0C3356");
    private static readonly Guid _itemId = new("79C3F95B-31F7-4EC2-A464-632EF5D30760");

    private static readonly Guid _sessionWithIntervalId = new("67c0ea62-1f85-5061-925a-239be0ac09cb"); // IGraphicsCaptureSession5

    private readonly AutoResetEvent _arrived = new(false);
    private readonly IDirect3DDevice _winrtDevice;
    private readonly nint _monitor;
    private readonly byte[] _picture;
    private Direct3D11CaptureFramePool? _pool;
    private GraphicsCaptureSession? _session;
    private nint _device;
    private nint _context;
    private nint _video;
    private nint _videoContext;
    private nint _enumerator;
    private nint _processor;
    private nint _target;
    private nint _targetView;
    private nint _readable;
    private nint _given;
    private SizeInt32 _givenSize;
    private SizeInt32 _source;
    private SizeInt32 _prepared;
    private bool _stale;

    /// <summary>
    /// Initializes a new instance of the <see cref="ScreenPictures"/> class and starts capturing.
    /// </summary>
    /// <param name="monitor">HMONITOR.</param>
    /// <param name="width">Width of the pictures, even.</param>
    /// <param name="height">Height, even.</param>
    /// <param name="withPointer">Whether the pointer is in the pictures.</param>
    /// <param name="capture">Whether to begin at once; otherwise <see cref="Capture"/> does.</param>
    /// <exception cref="COMException">This PC cannot capture, e.g. without a graphics card.</exception>
    public ScreenPictures(nint monitor, uint width, uint height, bool withPointer = true, bool capture = true)
    {
        Width = width;
        Height = height;
        _monitor = monitor;
        WithPointer = withPointer;
        _picture = new byte[width * height * 3 / 2];

        try
        {
            // D3D11_CREATE_DEVICE_VIDEO_SUPPORT | D3D11_CREATE_DEVICE_BGRA_SUPPORT
            Check(D3D11CreateDevice(0, 1, 0, 0x800 | 0x20, 0, 0, 7, out _device, out _, out _context), "D3D11CreateDevice");
            Fenpo.Video.H264Decoder.EnableMultithread(_device);
            Check(Marshal.QueryInterface(_device, in _videoDeviceId, out _video), "ID3D11VideoDevice");
            Check(Marshal.QueryInterface(_context, in _videoContextId, out _videoContext), "ID3D11VideoContext");
            _target = Texture(Width, Height, DXGI_FORMAT.DXGI_FORMAT_NV12, bind: 0x20, usage: 0, access: 0); // D3D11_BIND_RENDER_TARGET
            _readable = Texture(Width, Height, DXGI_FORMAT.DXGI_FORMAT_NV12, bind: 0, usage: 3, access: 0x20000); // D3D11_USAGE_STAGING, D3D11_CPU_ACCESS_READ
            _winrtDevice = DeviceOf(_device);
            Capture(capture);
        }
        catch
        {
            End();
            Free();
            throw;
        }
    }

    /// <summary>
    /// Begins or stops looking at the screen. Beginning anew always gives a picture, also of a screen that stands still.
    /// </summary>
    /// <param name="on">True to begin.</param>
    /// <exception cref="COMException">Windows does not let this screen be captured now.</exception>
    public void Capture(bool on)
    {
        End();

        if (!on)
        {
            return;
        }

        var item = ItemOf(_monitor);
        _source = item.Size;
        _pool = Direct3D11CaptureFramePool.CreateFreeThreaded(_winrtDevice, DirectXPixelFormat.B8G8R8A8UIntNormalized, 2, _source);
        _pool.FrameArrived += OnArrived;
        _session = _pool.CreateCaptureSession(item);
        _session.IsCursorCaptureEnabled = WithPointer;
        LiftLimit(_session);
        _session.StartCapture();
    }

    /// <summary>
    /// Takes a picture that somebody else made.
    /// </summary>
    /// <param name="pixels">BGRA without gaps, from the top.</param>
    /// <param name="width">Its width.</param>
    /// <param name="height">Its height.</param>
    public void Take(nint pixels, int width, int height)
    {
        var size = new SizeInt32(width, height);

        if (_given == 0 || size != _givenSize)
        {
            Release(ref _given);
            _given = Texture((uint)width, (uint)height, DXGI_FORMAT.DXGI_FORMAT_B8G8R8A8_UNORM, bind: 0x20, usage: 0, access: 0);
            _givenSize = size;
        }

        // ID3D11DeviceContext::UpdateSubresource
        ((delegate* unmanaged[Stdcall]<nint, nint, uint, nint, nint, uint, uint, void>)Slot(_context, 48))(_context, _given, 0, 0, pixels, (uint)width * 4, 0);

        if (_processor == 0 || size != _prepared)
        {
            Prepare(size);
        }

        Convert(_given);
        _stale = true;
    }

    /// <summary>
    /// Gets or sets a value indicating whether the pointer is in the pictures.
    /// </summary>
    public bool WithPointer
    {
        get;
        set
        {
            if (field != value)
            {
                field = value;
                _session?.IsCursorCaptureEnabled = value;
            }
        }
    }

    /// <summary>
    /// Gets the width of the pictures.
    /// </summary>
    public uint Width { get; }

    /// <summary>
    /// Gets the height of the pictures.
    /// </summary>
    public uint Height { get; }

    /// <summary>
    /// Gets the last picture as NV12 in system memory; black before the first. It is fetched from the graphics card only
    /// when somebody asks for it.
    /// </summary>
    public ReadOnlySpan<byte> Last
    {
        get
        {
            if (_stale)
            {
                Read();
                _stale = false;
            }

            return _picture;
        }
    }

    /// <summary>
    /// Gets the last picture as an NV12 texture (ID3D11Texture2D) on <see cref="Device"/>.
    /// </summary>
    public nint LastTexture => _target;

    /// <summary>
    /// Gets the ID3D11Device the pictures are on.
    /// </summary>
    public nint Device => _device;

    /// <summary>
    /// Waits for the screen to change.
    /// </summary>
    /// <param name="most">Longest wait.</param>
    /// <returns>True when <see cref="Last"/> is new.</returns>
    public bool Wait(TimeSpan most)
    {
        if (!_arrived.WaitOne(most))
        {
            return false;
        }

        Direct3D11CaptureFrame? newest = null;

        while (_pool?.TryGetNextFrame() is { } frame)
        {
            newest?.Dispose();
            newest = frame;
        }

        if (newest is null)
        {
            return false;
        }

        using (newest)
        {
            var size = newest.ContentSize;

            if (_processor == 0 || size != _prepared)
            {
                Prepare(size);
            }

            if (size != _source)
            {
                _source = size;
                _pool!.Recreate(_winrtDevice, DirectXPixelFormat.B8G8R8A8UIntNormalized, 2, size);
            }

            Convert(newest.Surface);
        }

        _stale = true;
        return true;
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        End();
        Free();
        _arrived.Dispose();
    }

    private void End()
    {
        _pool?.FrameArrived -= OnArrived;
        _session?.Dispose();
        _pool?.Dispose();
        _session = null;
        _pool = null;
    }

    private static nint Slot(nint instance, int slot) => (*(nint**)instance)[slot];

    private static void Release(ref nint pointer)
    {
        if (pointer != 0)
        {
            Marshal.Release(pointer);
            pointer = 0;
        }
    }

    private static void Check(int result, string what)
    {
        if (result < 0)
        {
            throw new COMException(what, result);
        }
    }

    private static GraphicsCaptureItem ItemOf(nint monitor)
    {
        using var factory = ActivationFactory.Get("Windows.Graphics.Capture.GraphicsCaptureItem");
        Check(Marshal.QueryInterface(factory.ThisPtr, in _itemInteropId, out var interop), "IGraphicsCaptureItemInterop");

        try
        {
            // IGraphicsCaptureItemInterop::CreateForMonitor
            var iid = _itemId;
            nint item;
            Check(((delegate* unmanaged[Stdcall]<nint, nint, Guid*, nint*, int>)Slot(interop, 4))(interop, monitor, &iid, &item), "CreateForMonitor");

            try
            {
                return GraphicsCaptureItem.FromAbi(item);
            }
            finally
            {
                Marshal.Release(item);
            }
        }
        finally
        {
            Marshal.Release(interop);
        }
    }

    // Windows gives at most 60 pictures a second unless told otherwise, which it can be since Windows 11 24H2.
    private static void LiftLimit(GraphicsCaptureSession session)
    {
        var native = ((IWinRTObject)session).NativeObject.ThisPtr;

        if (Marshal.QueryInterface(native, in _sessionWithIntervalId, out var interval) == 0)
        {
            // IGraphicsCaptureSession5::put_MinUpdateInterval
            ((delegate* unmanaged[Stdcall]<nint, long, int>)Slot(interval, 7))(interval, TimeSpan.TicksPerMillisecond);
            Marshal.Release(interval);
        }
    }

    private static IDirect3DDevice DeviceOf(nint device)
    {
        Check(Marshal.QueryInterface(device, in _dxgiDeviceId, out var dxgi), "IDXGIDevice");

        try
        {
            Check(CreateDirect3D11DeviceFromDXGIDevice(dxgi, out var inspectable), "CreateDirect3D11DeviceFromDXGIDevice");

            try
            {
                return MarshalInterface<IDirect3DDevice>.FromAbi(inspectable);
            }
            finally
            {
                Marshal.Release(inspectable);
            }
        }
        finally
        {
            Marshal.Release(dxgi);
        }
    }

    private void OnArrived(Direct3D11CaptureFramePool sender, object args)
    {
        try
        {
            _arrived.Set();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private nint Texture(uint width, uint height, DXGI_FORMAT format, uint bind, int usage, uint access)
    {
        var description = new D3D11_TEXTURE2D_DESC
        {
            Width = width,
            Height = height,
            MipLevels = 1,
            ArraySize = 1,
            Format = format,
            SampleDesc = new DXGI_SAMPLE_DESC { Count = 1 },
            Usage = (D3D11_USAGE)usage,
            BindFlags = bind,
            CPUAccessFlags = access,
        };
        nint texture;
        Check(((delegate* unmanaged[Stdcall]<nint, D3D11_TEXTURE2D_DESC*, nint, nint*, int>)Slot(_device, 5))(_device, &description, 0, &texture), "CreateTexture2D");
        return texture;
    }

    // Screen pixels (RGB, full range) to BT.709 with limited range, scaled, with black bars when the shape changed.
    private void Prepare(SizeInt32 size)
    {
        Release(ref _targetView);
        Release(ref _processor);
        Release(ref _enumerator);
        _prepared = size;
        var content = new D3D11_VIDEO_PROCESSOR_CONTENT_DESC
        {
            InputFrameFormat = D3D11_VIDEO_FRAME_FORMAT.D3D11_VIDEO_FRAME_FORMAT_PROGRESSIVE,
            InputFrameRate = new DXGI_RATIONAL { Numerator = 30, Denominator = 1 },
            InputWidth = (uint)size.Width,
            InputHeight = (uint)size.Height,
            OutputFrameRate = new DXGI_RATIONAL { Numerator = 30, Denominator = 1 },
            OutputWidth = Width,
            OutputHeight = Height,
            Usage = D3D11_VIDEO_USAGE.D3D11_VIDEO_USAGE_PLAYBACK_NORMAL,
        };
        nint enumerator, processor, view;
        Check(((delegate* unmanaged[Stdcall]<nint, D3D11_VIDEO_PROCESSOR_CONTENT_DESC*, nint*, int>)Slot(_video, 10))(_video, &content, &enumerator), "CreateVideoProcessorEnumerator");
        _enumerator = enumerator;
        Check(((delegate* unmanaged[Stdcall]<nint, nint, uint, nint*, int>)Slot(_video, 4))(_video, enumerator, 0, &processor), "CreateVideoProcessor");
        _processor = processor;
        var viewDescription = new D3D11_VIDEO_PROCESSOR_OUTPUT_VIEW_DESC { ViewDimension = D3D11_VPOV_DIMENSION.D3D11_VPOV_DIMENSION_TEXTURE2D };
        Check(((delegate* unmanaged[Stdcall]<nint, nint, nint, D3D11_VIDEO_PROCESSOR_OUTPUT_VIEW_DESC*, nint*, int>)Slot(_video, 9))(_video, _target, enumerator, &viewDescription, &view), "CreateVideoProcessorOutputView");
        _targetView = view;

        // SetStreamFrameFormat, SetStreamColorSpace, SetOutputColorSpace, SetStreamAutoProcessingMode, SetStreamDestRect.
        ((delegate* unmanaged[Stdcall]<nint, nint, uint, D3D11_VIDEO_FRAME_FORMAT, void>)Slot(_videoContext, 27))(_videoContext, processor, 0, D3D11_VIDEO_FRAME_FORMAT.D3D11_VIDEO_FRAME_FORMAT_PROGRESSIVE);
        var rgb = new D3D11_VIDEO_PROCESSOR_COLOR_SPACE { _bitfield = 0 };
        ((delegate* unmanaged[Stdcall]<nint, nint, uint, D3D11_VIDEO_PROCESSOR_COLOR_SPACE*, void>)Slot(_videoContext, 28))(_videoContext, processor, 0, &rgb);
        var yuv = new D3D11_VIDEO_PROCESSOR_COLOR_SPACE { _bitfield = 0b01_0100 }; // BT.709, 16-235
        ((delegate* unmanaged[Stdcall]<nint, nint, D3D11_VIDEO_PROCESSOR_COLOR_SPACE*, void>)Slot(_videoContext, 15))(_videoContext, processor, &yuv);
        ((delegate* unmanaged[Stdcall]<nint, nint, uint, int, void>)Slot(_videoContext, 37))(_videoContext, processor, 0, 0);
        var scale = Math.Min(Width / (double)size.Width, Height / (double)size.Height);
        var (wide, high) = ((int)Math.Round(size.Width * scale), (int)Math.Round(size.Height * scale));
        var place = new Rect { Left = ((int)Width - wide) / 2, Top = ((int)Height - high) / 2 };
        place.Right = place.Left + wide;
        place.Bottom = place.Top + high;
        ((delegate* unmanaged[Stdcall]<nint, nint, uint, int, Rect*, void>)Slot(_videoContext, 31))(_videoContext, processor, 0, 1, &place);
    }

    private void Convert(IDirect3DSurface surface)
    {
        nint access = 0, texture = 0;
        var native = MarshalInterface<IDirect3DSurface>.FromManaged(surface);

        try
        {
            Check(Marshal.QueryInterface(native, in _dxgiAccessId, out access), "IDirect3DDxgiInterfaceAccess");
            var iid = _texture2DId;
            Check(((delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)Slot(access, 3))(access, &iid, &texture), "GetInterface");
            Convert(texture);
        }
        finally
        {
            Release(ref texture);
            Release(ref access);
            Marshal.Release(native);
        }
    }

    private void Convert(nint texture)
    {
        nint view = 0;

        try
        {
            var description = new D3D11_VIDEO_PROCESSOR_INPUT_VIEW_DESC { ViewDimension = D3D11_VPIV_DIMENSION.D3D11_VPIV_DIMENSION_TEXTURE2D };
            Check(((delegate* unmanaged[Stdcall]<nint, nint, nint, D3D11_VIDEO_PROCESSOR_INPUT_VIEW_DESC*, nint*, int>)Slot(_video, 8))(_video, texture, _enumerator, &description, &view), "CreateVideoProcessorInputView");
            var stream = new D3D11_VIDEO_PROCESSOR_STREAM { Enable = true, pInputSurface = view };
            Check(((delegate* unmanaged[Stdcall]<nint, nint, nint, uint, uint, D3D11_VIDEO_PROCESSOR_STREAM*, int>)Slot(_videoContext, 53))(_videoContext, _processor, _targetView, 0, 1, &stream), "VideoProcessorBlt");
        }
        finally
        {
            Release(ref view);
        }
    }

    private void Read()
    {
        // ID3D11DeviceContext: CopyResource, Map, Unmap.
        ((delegate* unmanaged[Stdcall]<nint, nint, nint, void>)Slot(_context, 47))(_context, _readable, _target);
        Mapped mapped;
        Check(((delegate* unmanaged[Stdcall]<nint, nint, uint, int, uint, Mapped*, int>)Slot(_context, 14))(_context, _readable, 0, 1, 0, &mapped), "Map");

        try
        {
            var width = (int)Width;

            for (var row = 0; row < Height * 3 / 2; row++)
            {
                new ReadOnlySpan<byte>(mapped.Data + (row * (long)mapped.Pitch), width).CopyTo(_picture.AsSpan(row * width));
            }
        }
        finally
        {
            ((delegate* unmanaged[Stdcall]<nint, nint, uint, void>)Slot(_context, 15))(_context, _readable, 0);
        }
    }

    private void Free()
    {
        Release(ref _given);
        Release(ref _targetView);
        Release(ref _processor);
        Release(ref _enumerator);
        Release(ref _readable);
        Release(ref _target);
        Release(ref _videoContext);
        Release(ref _video);
        Release(ref _context);
        Release(ref _device);
    }

    [LibraryImport("d3d11.dll")]
    private static partial int D3D11CreateDevice(nint adapter, int driverType, nint software, uint flags, nint featureLevels, uint featureLevelCount, uint sdkVersion, out nint device, out int featureLevel, out nint context);

    [LibraryImport("d3d11.dll")]
    private static partial int CreateDirect3D11DeviceFromDXGIDevice(nint dxgi, out nint device);

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Mapped
    {
        public byte* Data;
        public uint Pitch;
        public uint Depth;
    }
}
