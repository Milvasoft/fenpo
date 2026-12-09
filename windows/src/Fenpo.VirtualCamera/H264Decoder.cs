using System.Runtime.InteropServices;
using DirectN;
using DirectN.Extensions;
using DirectN.Extensions.Com;

namespace Fenpo.Video;

/// <summary>
/// Windows' H.264 decoder for the phone's live video, on the graphics card when the PC has one that decodes video and
/// on the processor otherwise (a PC with only the basic display driver, a virtual machine). Used by Fenpo Kamera's
/// media source and by Fenpo.exe's live pictures (the file is linked into Fenpo.App). Samples and buffers are COM
/// pointers released as soon as a picture is handed on, so nothing waits for a garbage collection to give them back.
/// </summary>
public sealed unsafe partial class H264Decoder : IDisposable
{
    private const uint ProvidesSamples = 0x100; // MFT_OUTPUT_STREAM_PROVIDES_SAMPLES
    private const int NeedMoreInput = unchecked((int)0xC00D6D72); // MF_E_TRANSFORM_NEED_MORE_INPUT
    private const int StreamChange = unchecked((int)0xC00D6D61); // MF_E_TRANSFORM_STREAM_CHANGE

    private static readonly Guid IidTransform = new("bf94c121-5b05-4e6f-8000-ba598961414d");
    private static readonly Guid Iid2DBuffer = new("7dc9d5f9-9ed9-44ec-9bbf-0600bb589fbb");
    private static readonly Guid IidDxgiBuffer = new("e7174cfa-1c9e-48b1-8866-626226bfc258");
    private static readonly Guid IidMultithread = new("9b7e4e00-342c-4106-a19f-4f2704f689f0");
    private static readonly Guid IidTexture2D = new("6f15aaf2-d208-4e89-9ab4-489535d34f9c");

    private readonly uint _width;
    private readonly uint _height;
    private readonly bool _useGpu;
    private readonly Action<string> _log;
    private IComObject<IMFTransform>? _decoder;
    private nint _transform;
    private nint _device;
    private nint _manager;
    private uint _token;
    private bool _gpuUnavailable;
    private nint _outputSample;
    private nint _outputBuffer;
    private uint _outputSize;

    /// <summary>
    /// Initializes a new instance of the <see cref="H264Decoder"/> class.
    /// </summary>
    /// <param name="width">Encoded width.</param>
    /// <param name="height">Encoded height.</param>
    /// <param name="device">An ID3D11Device to decode on (made with video support and multithread protection), or 0 to
    /// make one when <paramref name="useGpu"/> is set.</param>
    /// <param name="useGpu">Try the graphics card first.</param>
    /// <param name="log">Writes a line to the caller's log.</param>
    public H264Decoder(uint width, uint height, nint device, bool useGpu, Action<string> log)
    {
        _width = width;
        _height = height;
        _useGpu = useGpu;
        _log = log;

        if (device != 0)
        {
            Marshal.AddRef(device);
            _device = device;
        }
    }

    /// <summary>
    /// Receives a decoded picture; it is valid only during the call.
    /// </summary>
    /// <param name="picture">The picture.</param>
    public delegate void PictureHandler(in Nv12Picture picture);

    /// <summary>
    /// Gets a value indicating whether the graphics card decodes.
    /// </summary>
    public bool UsesGpu { get; private set; }

    /// <summary>
    /// Gets or sets a value indicating whether pictures are wanted in system memory (<see cref="Nv12Picture.Luma"/>);
    /// otherwise a graphics card decoder hands its texture (<see cref="Nv12Picture.Texture"/>) and nothing is copied
    /// back. A processor decoder always hands system memory.
    /// </summary>
    public bool SystemMemory { get; set; } = true;

    /// <summary>
    /// Gets the decoded size; a 1080p stream decodes as 1088 lines, the last ones padding.
    /// </summary>
    public (int Width, int Height) Decoded { get; private set; }

    /// <summary>
    /// Decodes one frame (a key frame with its parameter sets in front) and hands on every picture it gives.
    /// </summary>
    /// <param name="data">Annex B H.264.</param>
    /// <param name="time">Presentation time, 100 ns units.</param>
    /// <param name="handler">Gets each picture.</param>
    public void Decode(ReadOnlySpan<byte> data, long time, PictureHandler handler)
    {
        EnsureDecoder();
        Feed(data, time);
        Drain(handler);
    }

    /// <summary>
    /// Drops what the decoder holds; it starts again at the next key frame.
    /// </summary>
    public void Flush() => _decoder?.Object.ProcessMessage(MFT_MESSAGE_TYPE.MFT_MESSAGE_COMMAND_FLUSH, 0);

    /// <summary>
    /// Ends the decoder after an error; the next frame (a key frame) makes a new one on the same device.
    /// </summary>
    public void Reset()
    {
        Release(ref _outputBuffer);
        Release(ref _outputSample);
        _outputSize = 0;
        Release(ref _transform);
        _decoder?.Dispose();
        _decoder = null;
        UsesGpu = false;
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        Reset();
        Release(ref _manager);
        Release(ref _device);
    }

    private static void Release(ref nint pointer)
    {
        if (pointer != 0)
        {
            Marshal.Release(pointer);
            pointer = 0;
        }
    }

    private static nint Slot(nint instance, int slot) => (*(nint**)instance)[slot];

    private static void Check(int result, string what)
    {
        if (result < 0)
        {
            throw new COMException(what, result);
        }
    }

    private void EnsureDecoder()
    {
        if (_decoder is not null)
        {
            return;
        }

        var decoder = DirectN.Extensions.Com.ComObject.CoCreate<IMFTransform>(Constants.CLSID_MSH264DecoderMFT) ?? throw new InvalidOperationException("No H.264 decoder");
        _decoder = decoder;

        if (decoder.Object.GetAttributes(out var attributes).IsSuccess && attributes is not null)
        {
            attributes.SetUINT32(Constants.MF_LOW_LATENCY, 1);

            if (_useGpu && !_gpuUnavailable)
            {
                UsesGpu = AttachGpu(decoder, attributes);
            }
        }

        Functions.MFCreateMediaType(out var inputObject).ThrowOnError();
        using var input = new ComObject<IMFMediaType>(inputObject);
        input.Set(Constants.MF_MT_MAJOR_TYPE, Constants.MFMediaType_Video);
        input.Set(Constants.MF_MT_SUBTYPE, Constants.MFVideoFormat_H264);
        input.SetSize(Constants.MF_MT_FRAME_SIZE, _width, _height);
        input.SetRatio(Constants.MF_MT_FRAME_RATE, 30, 1);
        decoder.Object.SetInputType(0, input.Object, 0).ThrowOnError();
        SetOutputType();

        DirectN.Extensions.Com.ComObject.WithComInstance(decoder, unknown => Check(Marshal.QueryInterface(unknown, in IidTransform, out _transform), "IMFTransform"));
    }

    // The decoder decodes on the device when it is D3D11 aware and accepts the device manager; otherwise it stays on
    // the processor and the device is not tried again.
    private bool AttachGpu(IComObject<IMFTransform> decoder, IMFAttributes attributes)
    {
        try
        {
            if (!attributes.GetUINT32(Constants.MF_SA_D3D11_AWARE, out var aware).IsSuccess || aware == 0)
            {
                _gpuUnavailable = true;
                _log("The H.264 decoder cannot use the graphics card; decoding on the processor");
                return false;
            }

            if (_manager == 0 && !CreateManager())
            {
                _gpuUnavailable = true;
                return false;
            }

            var result = decoder.Object.ProcessMessage(MFT_MESSAGE_TYPE.MFT_MESSAGE_SET_D3D_MANAGER, (nuint)_manager);

            if (result.IsError)
            {
                _gpuUnavailable = true;
                _log($"The graphics card does not decode this video (0x{result.Value:X8}); decoding on the processor");
                return false;
            }

            _log("Decoding on the graphics card");
            return true;
        }
        catch (Exception exception) when (exception is COMException or InvalidCastException)
        {
            _gpuUnavailable = true;
            _log($"The graphics card could not be used ({exception.Message}); decoding on the processor");
            return false;
        }
    }

    private bool CreateManager()
    {
        if (_device == 0)
        {
            // D3D11_CREATE_DEVICE_VIDEO_SUPPORT | D3D11_CREATE_DEVICE_BGRA_SUPPORT; fails on the basic display driver.
            var result = D3D11CreateDevice(0, 1, 0, 0x800 | 0x20, 0, 0, 7, out var device, out _, out var context);

            if (result < 0)
            {
                _log($"No graphics card for video (0x{result:X8}); decoding on the processor");
                return false;
            }

            Marshal.Release(context);
            _device = device;
            EnableMultithread(_device);
        }

        Check(MFCreateDXGIDeviceManager(out _token, out _manager), "MFCreateDXGIDeviceManager");

        // IMFDXGIDeviceManager::ResetDevice
        Check(((delegate* unmanaged[Stdcall]<nint, nint, uint, int>)Slot(_manager, 7))(_manager, _device, _token), "ResetDevice");
        return true;
    }

    /// <summary>
    /// Turns on ID3D10Multithread protection, which the decoder needs when the device is also used on other threads.
    /// </summary>
    /// <param name="device">An ID3D11Device.</param>
    public static void EnableMultithread(nint device)
    {
        if (Marshal.QueryInterface(device, in IidMultithread, out var multithread) == 0)
        {
            ((delegate* unmanaged[Stdcall]<nint, int, int>)Slot(multithread, 5))(multithread, 1);
            Marshal.Release(multithread);
        }
    }

    // NV12 out; the size comes from the stream.
    private void SetOutputType()
    {
        for (uint index = 0; _decoder!.Object.GetOutputAvailableType(0, index, out var typeObject).IsSuccess; index++)
        {
            using var type = new ComObject<IMFMediaType>(typeObject);

            if (type.Object.GetGUID(Constants.MF_MT_SUBTYPE, out var subtype).IsSuccess && subtype == Constants.MFVideoFormat_NV12)
            {
                _decoder.Object.SetOutputType(0, type.Object, 0).ThrowOnError();
                type.Object.GetUINT64(Constants.MF_MT_FRAME_SIZE, out var size).ThrowOnError();
                Decoded = ((int)(size >> 32), (int)(size & 0xFFFFFFFF));
                Release(ref _outputBuffer);
                Release(ref _outputSample);
                _outputSize = 0;
                return;
            }
        }

        throw new InvalidOperationException("The decoder offers no NV12 output");
    }

    private void Feed(ReadOnlySpan<byte> data, long time)
    {
        nint buffer = 0, sample = 0;

        try
        {
            Check(MFCreateMemoryBuffer((uint)data.Length, out buffer), "MFCreateMemoryBuffer");
            byte* target;
            Check(((delegate* unmanaged[Stdcall]<nint, byte**, uint*, uint*, int>)Slot(buffer, 3))(buffer, &target, null, null), "Lock");
            data.CopyTo(new Span<byte>(target, data.Length));
            ((delegate* unmanaged[Stdcall]<nint, int>)Slot(buffer, 4))(buffer);
            Check(((delegate* unmanaged[Stdcall]<nint, uint, int>)Slot(buffer, 6))(buffer, (uint)data.Length), "SetCurrentLength");

            Check(MFCreateSample(out sample), "MFCreateSample");
            Check(((delegate* unmanaged[Stdcall]<nint, nint, int>)Slot(sample, 42))(sample, buffer), "AddBuffer");
            Check(((delegate* unmanaged[Stdcall]<nint, long, int>)Slot(sample, 36))(sample, time), "SetSampleTime");

            // IMFTransform::ProcessInput
            Check(((delegate* unmanaged[Stdcall]<nint, uint, nint, uint, int>)Slot(_transform, 24))(_transform, 0, sample, 0), "ProcessInput");
        }
        finally
        {
            Release(ref sample);
            Release(ref buffer);
        }
    }

    private void Drain(PictureHandler handler)
    {
        while (true)
        {
            OutputStreamInfo info;
            Check(((delegate* unmanaged[Stdcall]<nint, uint, OutputStreamInfo*, int>)Slot(_transform, 7))(_transform, 0, &info), "GetOutputStreamInfo");
            var provided = (info.Flags & ProvidesSamples) != 0;
            var output = default(OutputDataBuffer);

            if (!provided)
            {
                PrepareOutputSample(Math.Max(info.Size, (uint)(Decoded.Width * Decoded.Height * 3 / 2)));
                output.Sample = _outputSample;
            }

            uint status;
            var result = ((delegate* unmanaged[Stdcall]<nint, uint, uint, OutputDataBuffer*, uint*, int>)Slot(_transform, 25))(_transform, 0, 1, &output, &status);
            Release(ref output.Events);

            try
            {
                if (result == NeedMoreInput)
                {
                    return;
                }

                if (result == StreamChange)
                {
                    SetOutputType();
                    continue;
                }

                Check(result, "ProcessOutput");
                Hand(output.Sample, handler);
            }
            finally
            {
                if (provided)
                {
                    Release(ref output.Sample);
                }
            }
        }
    }

    // One reusable sample for a processor decoder, which writes into the caller's sample.
    private void PrepareOutputSample(uint size)
    {
        if (_outputSample != 0 && _outputSize >= size)
        {
            ((delegate* unmanaged[Stdcall]<nint, uint, int>)Slot(_outputBuffer, 6))(_outputBuffer, 0);
            return;
        }

        Release(ref _outputBuffer);
        Release(ref _outputSample);
        Check(MFCreateMemoryBuffer(size, out _outputBuffer), "MFCreateMemoryBuffer");
        Check(MFCreateSample(out _outputSample), "MFCreateSample");
        Check(((delegate* unmanaged[Stdcall]<nint, nint, int>)Slot(_outputSample, 42))(_outputSample, _outputBuffer), "AddBuffer");
        _outputSize = size;
    }

    private void Hand(nint sample, PictureHandler handler)
    {
        nint buffer = 0, view = 0, texture = 0;

        try
        {
            // IMFSample::GetBufferByIndex
            Check(((delegate* unmanaged[Stdcall]<nint, uint, nint*, int>)Slot(sample, 40))(sample, 0, &buffer), "GetBufferByIndex");

            if (UsesGpu && !SystemMemory && Marshal.QueryInterface(buffer, in IidDxgiBuffer, out view) == 0)
            {
                // IMFDXGIBuffer::GetResource, GetSubresourceIndex
                var iid = IidTexture2D;
                Check(((delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)Slot(view, 3))(view, &iid, &texture), "GetResource");
                uint subresource;
                Check(((delegate* unmanaged[Stdcall]<nint, uint*, int>)Slot(view, 4))(view, &subresource), "GetSubresourceIndex");
                handler(new Nv12Picture(null, null, 0, Decoded.Width, Decoded.Height, texture, subresource));
                return;
            }

            if (Marshal.QueryInterface(buffer, in Iid2DBuffer, out view) == 0)
            {
                // IMF2DBuffer::Lock2D gives the pitch; for a texture it copies the picture back to system memory.
                byte* scanline;
                int pitch;
                Check(((delegate* unmanaged[Stdcall]<nint, byte**, int*, int>)Slot(view, 3))(view, &scanline, &pitch), "Lock2D");

                try
                {
                    handler(new Nv12Picture(scanline, scanline + (pitch * Decoded.Height), pitch, Decoded.Width, Decoded.Height, 0, 0));
                }
                finally
                {
                    ((delegate* unmanaged[Stdcall]<nint, int>)Slot(view, 4))(view);
                }

                return;
            }

            byte* data;
            Check(((delegate* unmanaged[Stdcall]<nint, byte**, uint*, uint*, int>)Slot(buffer, 3))(buffer, &data, null, null), "Lock");

            try
            {
                handler(new Nv12Picture(data, data + (Decoded.Width * Decoded.Height), Decoded.Width, Decoded.Width, Decoded.Height, 0, 0));
            }
            finally
            {
                ((delegate* unmanaged[Stdcall]<nint, int>)Slot(buffer, 4))(buffer);
            }
        }
        finally
        {
            Release(ref texture);
            Release(ref view);
            Release(ref buffer);
        }
    }

    [LibraryImport("d3d11.dll")]
    private static partial int D3D11CreateDevice(nint adapter, int driverType, nint software, uint flags, nint featureLevels, uint featureLevelCount, uint sdkVersion, out nint device, out int featureLevel, out nint context);

    [LibraryImport("mfplat.dll")]
    private static partial int MFCreateDXGIDeviceManager(out uint token, out nint manager);

    [LibraryImport("mfplat.dll")]
    private static partial int MFCreateMemoryBuffer(uint maxLength, out nint buffer);

    [LibraryImport("mfplat.dll")]
    private static partial int MFCreateSample(out nint sample);

    [StructLayout(LayoutKind.Sequential)]
    private struct OutputStreamInfo
    {
        public uint Flags;
        public uint Size;
        public uint Alignment;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct OutputDataBuffer
    {
        public uint StreamId;
        public nint Sample;
        public uint Status;
        public nint Events;
    }
}

/// <summary>
/// A decoded NV12 picture: either in system memory (<see cref="Luma"/>, <see cref="Chroma"/>, <see cref="Stride"/>) or
/// as a slice of the decoder's texture array (<see cref="Texture"/>, <see cref="Subresource"/>). Valid only during the
/// handler call.
/// </summary>
/// <param name="luma">First luma row, or null.</param>
/// <param name="chroma">First interleaved chroma row, or null.</param>
/// <param name="stride">Bytes per row, both planes.</param>
/// <param name="width">Decoded width.</param>
/// <param name="height">Decoded height, padding lines included.</param>
/// <param name="texture">ID3D11Texture2D (NV12), or 0.</param>
/// <param name="subresource">The picture's index in <paramref name="texture"/>.</param>
public readonly unsafe struct Nv12Picture(byte* luma, byte* chroma, int stride, int width, int height, nint texture, uint subresource)
{
    /// <summary>Gets the first luma row, or null.</summary>
    public byte* Luma { get; } = luma;

    /// <summary>Gets the first interleaved chroma row, or null.</summary>
    public byte* Chroma { get; } = chroma;

    /// <summary>Gets the bytes per row, both planes.</summary>
    public int Stride { get; } = stride;

    /// <summary>Gets the decoded width.</summary>
    public int Width { get; } = width;

    /// <summary>Gets the decoded height, padding lines included.</summary>
    public int Height { get; } = height;

    /// <summary>Gets the ID3D11Texture2D (NV12), or 0.</summary>
    public nint Texture { get; } = texture;

    /// <summary>Gets the picture's index in <see cref="Texture"/>.</summary>
    public uint Subresource { get; } = subresource;
}
