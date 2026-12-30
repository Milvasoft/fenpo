using System.Runtime.InteropServices;
using DirectN;
using Fenpo.Video;
using Microsoft.Extensions.Logging;

namespace Fenpo.App.Helpers;

/// <summary>
/// The graphics card's video processor for the live pictures: turns the decoder's NV12 textures into a BGRA texture
/// at the stream's size, so neither the picture nor a pixel of it goes through the processor. It owns the D3D11
/// device the decoder decodes on and <see cref="Controls.LiveVideoView"/> presents with. On a PC without a graphics
/// card that decodes video (the basic display driver, a virtual machine) <see cref="TryCreate"/> gives null and the
/// player converts on the processor. Every object is a raw COM pointer released here: managed wrappers of these
/// objects were released again by the finalizer, after the device was gone, and took Fenpo down.
/// </summary>
public sealed unsafe partial class VideoConverter : IDisposable
{
    private static readonly Guid IidVideoDevice = new("10ec4d5b-975a-4689-b9e4-d0aac30fe333");
    private static readonly Guid IidVideoContext = new("61f21c45-3c0e-4a74-9cea-67100d9ad5e4");

    private readonly ILogger _logger;
    private readonly Dictionary<(nint Texture, uint Slice), nint> _inputViews = [];
    private nint _device;
    private nint _video;
    private nint _videoContext;
    private nint _enumerator;
    private nint _processor;
    private nint _output;
    private nint _outputView;
    private (int Width, int Height) _input;
    private (uint Width, uint Height) _size;

    private VideoConverter(nint device, nint video, nint videoContext, ILogger logger)
    {
        _device = device;
        _video = video;
        _videoContext = videoContext;
        _logger = logger;
    }

    /// <summary>
    /// Gets the ID3D11Device (video support, multithread protected) the decoder and the view share.
    /// </summary>
    public nint Device => _device;

    /// <summary>
    /// Gets the BGRA texture (ID3D11Texture2D) the last <see cref="Convert"/> wrote; 0 before the first.
    /// </summary>
    public nint Output => _output;

    /// <summary>
    /// Makes the device and checks it has a video processor.
    /// </summary>
    /// <param name="logger">Logger.</param>
    /// <returns>The converter, or null to convert on the processor.</returns>
    public static VideoConverter? TryCreate(ILogger logger)
    {
        // D3D11_CREATE_DEVICE_VIDEO_SUPPORT | D3D11_CREATE_DEVICE_BGRA_SUPPORT on the graphics card.
        var result = D3D11CreateDevice(0, 1, 0, 0x800 | 0x20, 0, 0, 7, out var device, out _, out var context);

        if (result < 0)
        {
            logger.LogInformation("No graphics card for live video (0x{Result:X8}); pictures are converted on the processor", result);
            return null;
        }

        H264Decoder.EnableMultithread(device);
        nint video = 0, videoContext = 0;

        if (Marshal.QueryInterface(device, in IidVideoDevice, out video) < 0 || Marshal.QueryInterface(context, in IidVideoContext, out videoContext) < 0)
        {
            logger.LogInformation("The graphics card has no video processor; pictures are converted on the processor");
            Release(ref video);
            Release(ref context);
            Release(ref device);
            return null;
        }

        Release(ref context);
        return new VideoConverter(device, video, videoContext, logger);
    }

    /// <summary>
    /// Converts a decoded texture picture to <see cref="Output"/>.
    /// </summary>
    /// <param name="picture">A picture with <see cref="Nv12Picture.Texture"/>.</param>
    /// <param name="width">Output width, the stream's.</param>
    /// <param name="height">Output height; the decoder's padding lines below it are left out.</param>
    public void Convert(in Nv12Picture picture, uint width, uint height)
    {
        if (_processor == 0 || _input != (picture.Width, picture.Height) || _size != (width, height))
        {
            Prepare(picture.Width, picture.Height, width, height);
        }

        var stream = new D3D11_VIDEO_PROCESSOR_STREAM
        {
            Enable = true,
            pInputSurface = InputView(picture.Texture, picture.Subresource),
        };

        // ID3D11VideoContext::VideoProcessorBlt
        Check(((delegate* unmanaged[Stdcall]<nint, nint, nint, uint, uint, D3D11_VIDEO_PROCESSOR_STREAM*, int>)Slot(_videoContext, 53))(_videoContext, _processor, _outputView, 0, 1, &stream), "VideoProcessorBlt");
    }

    /// <summary>
    /// Drops the views of the decoder's textures; called when the decoder is made again, as its textures change.
    /// </summary>
    public void ForgetInputs()
    {
        foreach (var view in _inputViews.Values)
        {
            Marshal.Release(view);
        }

        _inputViews.Clear();
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        DropProcessor();
        Release(ref _videoContext);
        Release(ref _video);
        Release(ref _device);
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

    // The processor, its BGRA target and the colour spaces: BT.709 limited range in (the phones' HD default), full
    // range RGB out, and only the stream's own lines (a 1080p stream decodes as 1088).
    private void Prepare(int inputWidth, int inputHeight, uint width, uint height)
    {
        DropProcessor();

        var content = new D3D11_VIDEO_PROCESSOR_CONTENT_DESC
        {
            InputFrameFormat = D3D11_VIDEO_FRAME_FORMAT.D3D11_VIDEO_FRAME_FORMAT_PROGRESSIVE,
            InputFrameRate = new DXGI_RATIONAL { Numerator = 30, Denominator = 1 },
            InputWidth = (uint)inputWidth,
            InputHeight = (uint)inputHeight,
            OutputFrameRate = new DXGI_RATIONAL { Numerator = 30, Denominator = 1 },
            OutputWidth = width,
            OutputHeight = height,
            Usage = D3D11_VIDEO_USAGE.D3D11_VIDEO_USAGE_OPTIMAL_SPEED,
        };

        // ID3D11VideoDevice::CreateVideoProcessorEnumerator, CreateVideoProcessor
        nint enumerator, processor;
        Check(((delegate* unmanaged[Stdcall]<nint, D3D11_VIDEO_PROCESSOR_CONTENT_DESC*, nint*, int>)Slot(_video, 10))(_video, &content, &enumerator), "CreateVideoProcessorEnumerator");
        _enumerator = enumerator;
        Check(((delegate* unmanaged[Stdcall]<nint, nint, uint, nint*, int>)Slot(_video, 4))(_video, enumerator, 0, &processor), "CreateVideoProcessor");
        _processor = processor;

        // ID3D11Device::CreateTexture2D: the BGRA target, a render target.
        var texture = new D3D11_TEXTURE2D_DESC
        {
            Width = width,
            Height = height,
            MipLevels = 1,
            ArraySize = 1,
            Format = DXGI_FORMAT.DXGI_FORMAT_B8G8R8A8_UNORM,
            SampleDesc = new DXGI_SAMPLE_DESC { Count = 1 },
            Usage = D3D11_USAGE.D3D11_USAGE_DEFAULT,
            BindFlags = 0x20, // D3D11_BIND_RENDER_TARGET
        };
        nint output;
        Check(((delegate* unmanaged[Stdcall]<nint, D3D11_TEXTURE2D_DESC*, nint, nint*, int>)Slot(_device, 5))(_device, &texture, 0, &output), "CreateTexture2D");
        _output = output;

        // ID3D11VideoDevice::CreateVideoProcessorOutputView
        var viewDescription = new D3D11_VIDEO_PROCESSOR_OUTPUT_VIEW_DESC { ViewDimension = D3D11_VPOV_DIMENSION.D3D11_VPOV_DIMENSION_TEXTURE2D };
        nint outputView;
        Check(((delegate* unmanaged[Stdcall]<nint, nint, nint, D3D11_VIDEO_PROCESSOR_OUTPUT_VIEW_DESC*, nint*, int>)Slot(_video, 9))(_video, output, enumerator, &viewDescription, &outputView), "CreateVideoProcessorOutputView");
        _outputView = outputView;

        // ID3D11VideoContext: SetStreamFrameFormat, SetStreamColorSpace, SetOutputColorSpace,
        // SetStreamAutoProcessingMode, SetStreamSourceRect.
        ((delegate* unmanaged[Stdcall]<nint, nint, uint, D3D11_VIDEO_FRAME_FORMAT, void>)Slot(_videoContext, 27))(_videoContext, processor, 0, D3D11_VIDEO_FRAME_FORMAT.D3D11_VIDEO_FRAME_FORMAT_PROGRESSIVE);
        var streamSpace = new D3D11_VIDEO_PROCESSOR_COLOR_SPACE { _bitfield = 0b01_0100 }; // BT.709, 16-235
        ((delegate* unmanaged[Stdcall]<nint, nint, uint, D3D11_VIDEO_PROCESSOR_COLOR_SPACE*, void>)Slot(_videoContext, 28))(_videoContext, processor, 0, &streamSpace);
        var outputSpace = new D3D11_VIDEO_PROCESSOR_COLOR_SPACE { _bitfield = 0 }; // RGB 0-255
        ((delegate* unmanaged[Stdcall]<nint, nint, D3D11_VIDEO_PROCESSOR_COLOR_SPACE*, void>)Slot(_videoContext, 15))(_videoContext, processor, &outputSpace);
        ((delegate* unmanaged[Stdcall]<nint, nint, uint, int, void>)Slot(_videoContext, 37))(_videoContext, processor, 0, 0);
        var source = new Rect { Right = Math.Min(inputWidth, (int)width), Bottom = Math.Min(inputHeight, (int)height) };
        ((delegate* unmanaged[Stdcall]<nint, nint, uint, int, Rect*, void>)Slot(_videoContext, 30))(_videoContext, processor, 0, 1, &source);

        _input = (inputWidth, inputHeight);
        _size = (width, height);
        _logger.LogInformation("Live pictures are converted on the graphics card: {InWidth}x{InHeight} to {Width}x{Height}", inputWidth, inputHeight, width, height);
    }

    // The decoder hands slices of a few texture arrays; a view is made once for each.
    private nint InputView(nint texture, uint slice)
    {
        if (_inputViews.TryGetValue((texture, slice), out var view))
        {
            return view;
        }

        // ID3D11VideoDevice::CreateVideoProcessorInputView; the view holds its texture, so the pointer stays a valid key.
        var description = new D3D11_VIDEO_PROCESSOR_INPUT_VIEW_DESC { ViewDimension = D3D11_VPIV_DIMENSION.D3D11_VPIV_DIMENSION_TEXTURE2D };
        description.Anonymous.Texture2D.ArraySlice = slice;
        Check(((delegate* unmanaged[Stdcall]<nint, nint, nint, D3D11_VIDEO_PROCESSOR_INPUT_VIEW_DESC*, nint*, int>)Slot(_video, 8))(_video, texture, _enumerator, &description, &view), "CreateVideoProcessorInputView");
        _inputViews[(texture, slice)] = view;
        return view;
    }

    private void DropProcessor()
    {
        ForgetInputs();
        Release(ref _outputView);
        Release(ref _output);
        Release(ref _processor);
        Release(ref _enumerator);
    }

    [LibraryImport("d3d11.dll")]
    private static partial int D3D11CreateDevice(nint adapter, int driverType, nint software, uint flags, nint featureLevels, uint featureLevelCount, uint sdkVersion, out nint device, out int featureLevel, out nint context);

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }
}
