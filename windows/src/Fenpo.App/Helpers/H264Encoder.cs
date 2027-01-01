using System.Runtime.InteropServices;
using DirectN;
using DirectN.Extensions.Com;

namespace Fenpo.App.Helpers;

/// <summary>
/// Windows' own H.264 encoder, on the processor, for a picture that is seen while it happens: every picture comes out at once and refers only
/// to earlier ones.
/// </summary>
public sealed unsafe partial class H264Encoder : ScreenEncoder
{
    private const uint _providesSamples = 0x100; // MFT_OUTPUT_STREAM_PROVIDES_SAMPLES
    private const int _needMoreInput = unchecked((int)0xC00D6D72); // MF_E_TRANSFORM_NEED_MORE_INPUT

    // CLSID_CMSH264EncoderMFT and the settings of ICodecAPI.
    private static readonly Guid _encoderClass = new("6ca50344-051a-4ded-9779-a43305165e35");
    private static readonly Guid _codecApi = new("901db4c7-31ce-41a2-85dc-8fa0bf41b8da");
    private static readonly Guid _transformId = new("bf94c121-5b05-4e6f-8000-ba598961414d");
    private static readonly Guid _lowLatency = new("9c27891a-ed7a-40e1-88e8-b22727a024ee");
    private static readonly Guid _rateControl = new("1c0608e9-370c-4710-8a58-cb6181c42423");
    private static readonly Guid _qualityVsSpeed = new("98332df8-03cd-476b-89fa-3f9e442dec9f");
    private static readonly Guid _meanBitrate = new("f7222374-2144-4815-b550-a37f8e12ee52");
    private static readonly Guid _keyEvery = new("95f31b26-95a4-41aa-9303-246a7fc6eef1");
    private static readonly Guid _keyNow = new("398c1b98-8353-475a-9ef2-8f265d260345");

    private static int _started;

    private readonly IComObject<IMFTransform> _encoder;
    private readonly uint _outputSize;
    private nint _transform;
    private nint _api;
    private long _duration;

    /// <summary>
    /// Initializes a new instance of the <see cref="H264Encoder"/> class.
    /// </summary>
    /// <param name="width">Width, even.</param>
    /// <param name="height">Height, even.</param>
    /// <param name="fps">Most pictures a second.</param>
    /// <param name="kbps">Average bitrate while things move.</param>
    public H264Encoder(uint width, uint height, uint fps, uint kbps)
    {
        if (Interlocked.Exchange(ref _started, 1) == 0)
        {
            Functions.MFStartup(0x00020070, 1).ThrowOnError(); // MF_VERSION, MFSTARTUP_LITE
        }

        Width = width;
        Height = height;
        _duration = TimeSpan.TicksPerSecond / fps;
        _outputSize = width * height * 3 / 2;
        _encoder = ComObject.CoCreate<IMFTransform>(_encoderClass) ?? throw new InvalidOperationException("No H.264 encoder");
        ComObject.WithComInstance(_encoder, unknown =>
        {
            Check(Marshal.QueryInterface(unknown, in _transformId, out _transform), "IMFTransform");
            Check(Marshal.QueryInterface(unknown, in _codecApi, out _api), "ICodecAPI");
        });

        Set(_lowLatency, 11, 0xFFFF); // VT_BOOL
        Set(_rateControl, 19, 0); // eAVEncCommonRateControlMode_CBR
        Set(_qualityVsSpeed, 19, 34); // The fastest of its middle settings: below it, scrolled text blurs and stays so
        Set(_meanBitrate, 19, kbps * 1000);
        Set(_keyEvery, 19, fps * 10);

        using var output = Type(Constants.MFVideoFormat_H264, width, height, fps);
        output.Object.SetUINT32(Constants.MF_MT_AVG_BITRATE, kbps * 1000).ThrowOnError();
        output.Object.SetUINT32(Constants.MF_MT_MPEG2_PROFILE, 77).ThrowOnError(); // Main
        _encoder.Object.SetOutputType(0, output.Object, 0).ThrowOnError();
        using var input = Type(Constants.MFVideoFormat_NV12, width, height, fps);
        _encoder.Object.SetInputType(0, input.Object, 0).ThrowOnError();
        _encoder.Object.ProcessMessage(MFT_MESSAGE_TYPE.MFT_MESSAGE_NOTIFY_BEGIN_STREAMING, 0);
        _encoder.Object.ProcessMessage(MFT_MESSAGE_TYPE.MFT_MESSAGE_NOTIFY_START_OF_STREAM, 0);
    }

    /// <summary>
    /// Gets the width.
    /// </summary>
    public uint Width { get; }

    /// <summary>
    /// Gets the height.
    /// </summary>
    public uint Height { get; }

    /// <inheritdoc/>
    public override string Name => "processor";

    /// <inheritdoc/>
    public override byte[] Encode(ScreenPictures screen, TimeSpan time, bool keyFrame) => Encode(screen.Last, time, keyFrame);

    /// <summary>
    /// Encodes one picture.
    /// </summary>
    /// <param name="nv12">Luma, then chroma, without padding.</param>
    /// <param name="time">Its time.</param>
    /// <param name="keyFrame">Whether a decoder has to be able to start here.</param>
    /// <returns>H.264 with start codes; empty when the encoder keeps it for now.</returns>
    public byte[] Encode(ReadOnlySpan<byte> nv12, TimeSpan time, bool keyFrame)
    {
        if (keyFrame)
        {
            Set(_keyNow, 19, 1);
        }

        nint buffer = 0, sample = 0;

        try
        {
            Check(MFCreateMemoryBuffer((uint)nv12.Length, out buffer), "MFCreateMemoryBuffer");
            byte* target;
            Check(((delegate* unmanaged[Stdcall]<nint, byte**, uint*, uint*, int>)Slot(buffer, 3))(buffer, &target, null, null), "Lock");
            nv12.CopyTo(new Span<byte>(target, nv12.Length));
            ((delegate* unmanaged[Stdcall]<nint, int>)Slot(buffer, 4))(buffer);
            Check(((delegate* unmanaged[Stdcall]<nint, uint, int>)Slot(buffer, 6))(buffer, (uint)nv12.Length), "SetCurrentLength");
            Check(MFCreateSample(out sample), "MFCreateSample");
            Check(((delegate* unmanaged[Stdcall]<nint, nint, int>)Slot(sample, 42))(sample, buffer), "AddBuffer");
            Check(((delegate* unmanaged[Stdcall]<nint, long, int>)Slot(sample, 36))(sample, time.Ticks), "SetSampleTime");
            Check(((delegate* unmanaged[Stdcall]<nint, long, int>)Slot(sample, 38))(sample, _duration), "SetSampleDuration");
            Check(((delegate* unmanaged[Stdcall]<nint, uint, nint, uint, int>)Slot(_transform, 24))(_transform, 0, sample, 0), "ProcessInput");
        }
        finally
        {
            Release(ref sample);
            Release(ref buffer);
        }

        return Take();
    }

    /// <inheritdoc/>
    public override void SetBitrate(uint kbps) => Set(_meanBitrate, 19, kbps * 1000);

    /// <inheritdoc/>
    protected override void Dispose(bool disposing)
    {
        Release(ref _api);
        Release(ref _transform);
        _encoder.Dispose();
    }

    private static ComObject<IMFMediaType> Type(Guid subtype, uint width, uint height, uint fps)
    {
        Functions.MFCreateMediaType(out var created).ThrowOnError();
        var type = new ComObject<IMFMediaType>(created);
        type.Object.SetGUID(Constants.MF_MT_MAJOR_TYPE, Constants.MFMediaType_Video).ThrowOnError();
        type.Object.SetGUID(Constants.MF_MT_SUBTYPE, subtype).ThrowOnError();
        type.Object.SetUINT64(Constants.MF_MT_FRAME_SIZE, ((ulong)width << 32) | height).ThrowOnError();
        type.Object.SetUINT64(Constants.MF_MT_FRAME_RATE, ((ulong)fps << 32) | 1).ThrowOnError();
        type.Object.SetUINT64(Constants.MF_MT_PIXEL_ASPECT_RATIO, (1ul << 32) | 1).ThrowOnError();
        type.Object.SetUINT32(Constants.MF_MT_INTERLACE_MODE, 2).ThrowOnError(); // Progressive
        type.Object.SetUINT32(Constants.MF_MT_YUV_MATRIX, 1).ThrowOnError(); // BT.709
        type.Object.SetUINT32(Constants.MF_MT_VIDEO_NOMINAL_RANGE, 2).ThrowOnError(); // 16-235
        return type;
    }

    // ICodecAPI::SetValue. A setting this encoder does not know is no reason to give up.
    private void Set(Guid setting, ushort kind, uint value)
    {
        var variant = stackalloc ulong[3];
        variant[0] = kind;
        variant[1] = value;
        variant[2] = 0;
        ((delegate* unmanaged[Stdcall]<nint, Guid*, void*, int>)Slot(_api, 9))(_api, &setting, variant);
    }

    private byte[] Take()
    {
        var pictures = new List<byte>();

        while (true)
        {
            StreamInfo info;
            Check(((delegate* unmanaged[Stdcall]<nint, uint, StreamInfo*, int>)Slot(_transform, 7))(_transform, 0, &info), "GetOutputStreamInfo");
            var provided = (info.Flags & _providesSamples) != 0;
            var output = default(DataBuffer);
            nint buffer = 0;

            try
            {
                if (!provided)
                {
                    Check(MFCreateMemoryBuffer(Math.Max(info.Size, _outputSize), out buffer), "MFCreateMemoryBuffer");
                    Check(MFCreateSample(out output.Sample), "MFCreateSample");
                    Check(((delegate* unmanaged[Stdcall]<nint, nint, int>)Slot(output.Sample, 42))(output.Sample, buffer), "AddBuffer");
                }

                uint status;
                var result = ((delegate* unmanaged[Stdcall]<nint, uint, uint, DataBuffer*, uint*, int>)Slot(_transform, 25))(_transform, 0, 1, &output, &status);
                Release(ref output.Events);

                if (result == _needMoreInput)
                {
                    return [.. pictures];
                }

                Check(result, "ProcessOutput");
                Release(ref buffer);
                Check(((delegate* unmanaged[Stdcall]<nint, nint*, int>)Slot(output.Sample, 41))(output.Sample, &buffer), "ConvertToContiguousBuffer");
                byte* data;
                uint length;
                Check(((delegate* unmanaged[Stdcall]<nint, byte**, uint*, uint*, int>)Slot(buffer, 3))(buffer, &data, null, &length), "Lock");
                pictures.AddRange(new ReadOnlySpan<byte>(data, (int)length));
                ((delegate* unmanaged[Stdcall]<nint, int>)Slot(buffer, 4))(buffer);
            }
            finally
            {
                Release(ref buffer);
                Release(ref output.Sample);
            }
        }
    }

    [LibraryImport("mfplat.dll")]
    private static partial int MFCreateMemoryBuffer(uint length, out nint buffer);

    [LibraryImport("mfplat.dll")]
    private static partial int MFCreateSample(out nint sample);

    [StructLayout(LayoutKind.Sequential)]
    private struct StreamInfo
    {
        public uint Flags;
        public uint Size;
        public uint Alignment;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DataBuffer
    {
        public uint StreamId;
        public nint Sample;
        public uint Status;
        public nint Events;
    }
}
