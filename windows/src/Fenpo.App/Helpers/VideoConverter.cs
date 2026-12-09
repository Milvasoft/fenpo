using System.Runtime.InteropServices;
using DirectN;
using DirectN.Extensions.Com;
using Fenpo.Video;
using Microsoft.Extensions.Logging;
using ComObject = DirectN.Extensions.Com.ComObject;

namespace Fenpo.App.Helpers;

/// <summary>
/// The graphics card's video processor for the live pictures: turns the decoder's NV12 textures into a BGRA texture
/// at the stream's size, so neither the picture nor a pixel of it goes through the processor. It owns the D3D11
/// device the decoder decodes on and <see cref="Controls.LiveVideoView"/> presents with. On a PC without a graphics
/// card that decodes video (the basic display driver, a virtual machine) <see cref="TryCreate"/> gives null and the
/// player converts on the processor.
/// </summary>
public sealed unsafe partial class VideoConverter : IDisposable
{
    private static readonly Guid IidVideoDevice = new("10ec4d5b-975a-4689-b9e4-d0aac30fe333");
    private static readonly Guid IidVideoContext = new("61f21c45-3c0e-4a74-9cea-67100d9ad5e4");

    private readonly ILogger _logger;
    private readonly Dictionary<(nint Texture, uint Slice), nint> _inputViews = [];
    // Wrappers made by ComObject.FromPointer hold their own reference and are left to the garbage collector:
    // disposing one releases it twice.
    private readonly ID3D11Device _deviceObject;
    private readonly ID3D11VideoDevice _video;
    private readonly ID3D11VideoContext _videoContext;
    private nint _device;
    private IComObject<ID3D11VideoProcessorEnumerator>? _enumerator;
    private IComObject<ID3D11VideoProcessor>? _processor;
    private ID3D11VideoProcessorOutputView? _outputView;
    private nint _output;
    private (int Width, int Height) _input;
    private (uint Width, uint Height) _size;

    private VideoConverter(nint device, ILogger logger)
    {
        _device = device;
        _logger = logger;
        _deviceObject = ComObject.FromPointer<ID3D11Device>(device)?.Object ?? throw new InvalidOperationException("ID3D11Device");
        Check(Marshal.QueryInterface(device, in IidVideoDevice, out var video), "ID3D11VideoDevice");
        _video = ComObject.FromPointer<ID3D11VideoDevice>(video)?.Object ?? throw new InvalidOperationException("ID3D11VideoDevice");
        Marshal.Release(video);

        _deviceObject.GetImmediateContext(out var context);
        using var contextObject = new ComObject<ID3D11DeviceContext>(context);
        nint videoContext = 0;
        ComObject.WithComInstance(contextObject, unknown => Check(Marshal.QueryInterface(unknown, in IidVideoContext, out videoContext), "ID3D11VideoContext"));
        _videoContext = ComObject.FromPointer<ID3D11VideoContext>(videoContext)?.Object ?? throw new InvalidOperationException("ID3D11VideoContext");
        Marshal.Release(videoContext);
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

        Marshal.Release(context);
        H264Decoder.EnableMultithread(device);

        try
        {
            return new VideoConverter(device, logger);
        }
        catch (Exception exception) when (exception is COMException or InvalidOperationException or InvalidCastException)
        {
            logger.LogInformation("The graphics card has no video processor ({Reason}); pictures are converted on the processor", exception.Message);
            Marshal.Release(device);
            return null;
        }
    }

    /// <summary>
    /// Converts a decoded texture picture to <see cref="Output"/>.
    /// </summary>
    /// <param name="picture">A picture with <see cref="Nv12Picture.Texture"/>.</param>
    /// <param name="width">Output width, the stream's.</param>
    /// <param name="height">Output height; the decoder's padding lines below it are left out.</param>
    public void Convert(in Nv12Picture picture, uint width, uint height)
    {
        if (_processor is null || _input != (picture.Width, picture.Height) || _size != (width, height))
        {
            Prepare(picture.Width, picture.Height, width, height);
        }

        var stream = new D3D11_VIDEO_PROCESSOR_STREAM
        {
            Enable = true,
            pInputSurface = InputView(picture.Texture, picture.Subresource),
        };

        _videoContext.VideoProcessorBlt(_processor!.Object, _outputView!, 0, 1, [stream]).ThrowOnError();
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        DropProcessor();

        if (_device != 0)
        {
            Marshal.Release(_device);
            _device = 0;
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
        _video.CreateVideoProcessorEnumerator(content, out var enumerator).ThrowOnError();
        _enumerator = new ComObject<ID3D11VideoProcessorEnumerator>(enumerator);
        _video.CreateVideoProcessor(enumerator, 0, out var processor).ThrowOnError();
        _processor = new ComObject<ID3D11VideoProcessor>(processor);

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
        _deviceObject.CreateTexture2D(texture, 0, (nint)(&output)).ThrowOnError();
        _output = output;

        var outputResource = ComObject.FromPointer<ID3D11Resource>(output)?.Object ?? throw new InvalidOperationException("ID3D11Resource");
        var viewDescription = new D3D11_VIDEO_PROCESSOR_OUTPUT_VIEW_DESC { ViewDimension = D3D11_VPOV_DIMENSION.D3D11_VPOV_DIMENSION_TEXTURE2D };
        nint view;
        _video.CreateVideoProcessorOutputView(outputResource, enumerator, viewDescription, (nint)(&view)).ThrowOnError();
        _outputView = ComObject.FromPointer<ID3D11VideoProcessorOutputView>(view)?.Object ?? throw new InvalidOperationException("ID3D11VideoProcessorOutputView");
        Marshal.Release(view);

        var context = _videoContext;
        context.VideoProcessorSetStreamFrameFormat(processor, 0, D3D11_VIDEO_FRAME_FORMAT.D3D11_VIDEO_FRAME_FORMAT_PROGRESSIVE);
        context.VideoProcessorSetStreamColorSpace(processor, 0, new D3D11_VIDEO_PROCESSOR_COLOR_SPACE { _bitfield = 0b01_0100 }); // BT.709, 16-235
        context.VideoProcessorSetOutputColorSpace(processor, new D3D11_VIDEO_PROCESSOR_COLOR_SPACE { _bitfield = 0 }); // RGB 0-255
        context.VideoProcessorSetStreamAutoProcessingMode(processor, 0, false);

        var source = new Rect { Right = Math.Min(inputWidth, (int)width), Bottom = Math.Min(inputHeight, (int)height) };
        context.VideoProcessorSetStreamSourceRect(processor, 0, true, (nint)(&source));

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

        var resource = ComObject.FromPointer<ID3D11Resource>(texture)?.Object ?? throw new InvalidOperationException("ID3D11Resource");
        var description = new D3D11_VIDEO_PROCESSOR_INPUT_VIEW_DESC { ViewDimension = D3D11_VPIV_DIMENSION.D3D11_VPIV_DIMENSION_TEXTURE2D };
        description.Anonymous.Texture2D.ArraySlice = slice;
        _video.CreateVideoProcessorInputView(resource, _enumerator!.Object, description, (nint)(&view)).ThrowOnError();

        // The view holds its texture; the texture's pointer stays a valid key while the view lives.
        _inputViews[(texture, slice)] = view;
        return view;
    }

    private void DropProcessor()
    {
        foreach (var view in _inputViews.Values)
        {
            Marshal.Release(view);
        }

        _inputViews.Clear();
        _outputView = null;

        if (_output != 0)
        {
            Marshal.Release(_output);
            _output = 0;
        }

        _processor?.Dispose();
        _processor = null;
        _enumerator?.Dispose();
        _enumerator = null;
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
