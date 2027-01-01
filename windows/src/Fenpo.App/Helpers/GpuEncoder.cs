using System.Collections.Concurrent;
using System.Runtime.InteropServices;

namespace Fenpo.App.Helpers;

/// <summary>
/// The graphics card's H.264 encoder (NVENC, Quick Sync, AMF, through Media Foundation). It takes the pictures where they
/// are, on the card, so nothing of them passes through the processor.
/// </summary>
public sealed unsafe partial class GpuEncoder : ScreenEncoder
{
    private const int _needInput = 601; // METransformNeedInput
    private const int _haveOutput = 602; // METransformHaveOutput
    private const int _streamChange = unchecked((int)0xC00D6D61); // MF_E_TRANSFORM_STREAM_CHANGE

    // A picture takes a few milliseconds. An encoder that keeps one longer than this is broken.
    private static readonly TimeSpan _most = TimeSpan.FromSeconds(1);

    private static readonly Guid _videoEncoders = new("f79eac7d-e545-4387-bdee-d647d7bde42a");
    private static readonly Guid _video = new("73646976-0000-0010-8000-00aa00389b71");
    private static readonly Guid _nv12 = new("3231564e-0000-0010-8000-00aa00389b71");
    private static readonly Guid _h264 = new("34363248-0000-0010-8000-00aa00389b71");
    private static readonly Guid _transformId = new("bf94c121-5b05-4e6f-8000-ba598961414d");
    private static readonly Guid _eventsId = new("2cd0bd52-bcd5-4b89-b62c-eadc0c031e7d");
    private static readonly Guid _shutdownId = new("97ec2ea4-0e42-4937-97ac-9d6d328824e1");
    private static readonly Guid _codecApi = new("901db4c7-31ce-41a2-85dc-8fa0bf41b8da");
    private static readonly Guid _texture2DId = new("6f15aaf2-d208-4e89-9ab4-489535d34f9c");
    private static readonly Guid _dxgiDeviceId = new("54ec77fa-1377-44e6-8c32-88fd5f44c84c");

    private static readonly Guid _adapterLuid = new("1d39518c-e220-4da8-a07f-ba172552d6b1");
    private static readonly Guid _asyncUnlock = new("e5666d6b-3422-4eb6-a421-da7db1f8e207");
    private static readonly Guid _friendlyName = new("314ffbae-5b41-4c95-9c19-4e7d586face3");
    private static readonly Guid _majorType = new("48eba18e-f8c9-4687-bf11-0a74c9f96a8f");
    private static readonly Guid _subtype = new("f7e34c9a-42e8-4714-b74b-cb29d72c35e5");
    private static readonly Guid _frameSize = new("1652c33d-d6b2-4012-b834-72030849a37d");
    private static readonly Guid _frameRate = new("c459a2e8-3d2c-4e44-b132-fee5156c7bb0");
    private static readonly Guid _pixelAspect = new("c6376a1e-8d0a-4027-be45-6d9a0ad39bb6");
    private static readonly Guid _interlace = new("e2724bb8-e676-4806-b4b2-a8d6efb44ccd");
    private static readonly Guid _matrix = new("3e23d450-2c75-4d25-a00e-b91670d12327");
    private static readonly Guid _range = new("c21b8ee5-b956-4071-8daf-325edf5cab11");
    private static readonly Guid _bitrate = new("20332624-fb0d-4d9e-bd0d-cbf6786c102e");
    private static readonly Guid _profile = new("ad76a80b-2d5c-4e0b-b375-64e520137036");

    private static readonly Guid _lowLatency = new("9c27891a-ed7a-40e1-88e8-b22727a024ee");
    private static readonly Guid _rateControl = new("1c0608e9-370c-4710-8a58-cb6181c42423");
    private static readonly Guid _meanBitrate = new("f7222374-2144-4815-b550-a37f8e12ee52");
    private static readonly Guid _keyEvery = new("95f31b26-95a4-41aa-9303-246a7fc6eef1");
    private static readonly Guid _keyNow = new("398c1b98-8353-475a-9ef2-8f265d260345");

    private readonly BlockingCollection<int> _said = [];
    private readonly long _duration;
    private readonly Thread? _listener;
    private int _wanted;
    private nint _transform;
    private nint _events;
    private nint _api;
    private nint _manager;

    private GpuEncoder(nint device, uint width, uint height, uint fps, uint kbps)
    {
        _duration = TimeSpan.TicksPerSecond / fps;

        try
        {
            Check(MFStartup(0x00020070, 1), "MFStartup"); // MF_VERSION, MFSTARTUP_LITE
            Name = Activate(device);
            nint attributes;
            Check(((delegate* unmanaged[Stdcall]<nint, nint*, int>)Slot(_transform, 8))(_transform, &attributes), "GetAttributes");
            SetNumber(attributes, _asyncUnlock, 1);
            Release(ref attributes);
            Check(Marshal.QueryInterface(_transform, in _eventsId, out _events), "IMFMediaEventGenerator");
            Check(Marshal.QueryInterface(_transform, in _codecApi, out _api), "ICodecAPI");
            Check(MFCreateDXGIDeviceManager(out var token, out _manager), "MFCreateDXGIDeviceManager");
            Check(((delegate* unmanaged[Stdcall]<nint, nint, uint, int>)Slot(_manager, 7))(_manager, device, token), "ResetDevice");
            Check(Message(2, _manager), "MFT_MESSAGE_SET_D3D_MANAGER");

            Set(_lowLatency, 11, 0xFFFF); // VT_BOOL
            Set(_rateControl, 19, 0); // eAVEncCommonRateControlMode_CBR: with VBR NVENC does not follow a bitrate that changes
            Set(_meanBitrate, 19, kbps * 1000);
            Set(_keyEvery, 19, fps * 10);
            SetType(16, _h264, width, height, fps, kbps);
            SetType(15, _nv12, width, height, fps, 0);
            Check(Message(0x10000000, 0), "MFT_MESSAGE_NOTIFY_BEGIN_STREAMING");
            Check(Message(0x10000003, 0), "MFT_MESSAGE_NOTIFY_START_OF_STREAM");
        }
        catch
        {
            Free();
            throw;
        }

        _listener = new Thread(Listen) { IsBackground = true, Name = "Fenpo GPU encoder" };
        _listener.Start();
    }

    /// <inheritdoc/>
    public override string Name { get; }

    /// <summary>
    /// Opens the encoder of the graphics card the pictures are on.
    /// </summary>
    /// <param name="device">ID3D11Device of the pictures, with multithread protection.</param>
    /// <param name="width">Width, even.</param>
    /// <param name="height">Height, even.</param>
    /// <param name="fps">Most pictures a second.</param>
    /// <param name="kbps">Average bitrate while things move.</param>
    /// <returns>The encoder.</returns>
    /// <exception cref="COMException">This card has none that can be used.</exception>
    public static GpuEncoder Open(nint device, uint width, uint height, uint fps, uint kbps) => new(device, width, height, fps, kbps);

    /// <inheritdoc/>
    public override byte[] Encode(ScreenPictures screen, TimeSpan time, bool keyFrame)
    {
        if (keyFrame)
        {
            Set(_keyNow, 19, 1);
        }

        // An encoder may ask for several pictures ahead.
        while (_wanted == 0)
        {
            Hear();
        }

        nint buffer = 0, sample = 0;

        try
        {
            var iid = _texture2DId;
            Check(MFCreateDXGISurfaceBuffer(&iid, screen.LastTexture, 0, 0, out buffer), "MFCreateDXGISurfaceBuffer");
            uint length;
            Check(((delegate* unmanaged[Stdcall]<nint, uint*, int>)Slot(buffer, 7))(buffer, &length), "GetMaxLength");
            Check(((delegate* unmanaged[Stdcall]<nint, uint, int>)Slot(buffer, 6))(buffer, length), "SetCurrentLength");
            Check(MFCreateSample(out sample), "MFCreateSample");
            Check(((delegate* unmanaged[Stdcall]<nint, nint, int>)Slot(sample, 42))(sample, buffer), "AddBuffer");
            Check(((delegate* unmanaged[Stdcall]<nint, long, int>)Slot(sample, 36))(sample, time.Ticks), "SetSampleTime");
            Check(((delegate* unmanaged[Stdcall]<nint, long, int>)Slot(sample, 38))(sample, _duration), "SetSampleDuration");
            Check(((delegate* unmanaged[Stdcall]<nint, uint, nint, uint, int>)Slot(_transform, 24))(_transform, 0, sample, 0), "ProcessInput");
            _wanted--;
        }
        finally
        {
            Release(ref sample);
            Release(ref buffer);
        }

        // The texture is written again for the next picture, so this one has to be done first.
        while (true)
        {
            if (Hear() && Take() is { } picture)
            {
                return picture;
            }
        }
    }

    /// <inheritdoc/>
    public override void SetBitrate(uint kbps) => Set(_meanBitrate, 19, kbps * 1000);

    /// <inheritdoc/>
    protected override void Dispose(bool disposing)
    {
        // Ends the listener, which waits for the encoder's next word.
        if (_transform != 0 && Marshal.QueryInterface(_transform, in _shutdownId, out var shutdown) == 0)
        {
            ((delegate* unmanaged[Stdcall]<nint, int>)Slot(shutdown, 3))(shutdown);
            Marshal.Release(shutdown);
        }

        // What it still uses is not taken from under it.
        if (_listener?.Join(_most) != false)
        {
            Free();
            _said.Dispose();
        }
    }

    // IMFAttributes: SetUINT32, SetUINT64, SetGUID.
    private static void SetNumber(nint attributes, Guid key, uint value) => Check(((delegate* unmanaged[Stdcall]<nint, Guid*, uint, int>)Slot(attributes, 21))(attributes, &key, value), "SetUINT32");

    private static void SetPair(nint attributes, Guid key, uint first, uint second) => Check(((delegate* unmanaged[Stdcall]<nint, Guid*, ulong, int>)Slot(attributes, 22))(attributes, &key, ((ulong)first << 32) | second), "SetUINT64");

    private static void SetId(nint attributes, Guid key, Guid value) => Check(((delegate* unmanaged[Stdcall]<nint, Guid*, Guid*, int>)Slot(attributes, 24))(attributes, &key, &value), "SetGUID");

    // The LUID of the card a device is on.
    private static long AdapterOf(nint device)
    {
        Check(Marshal.QueryInterface(device, in _dxgiDeviceId, out var dxgi), "IDXGIDevice");
        nint adapter = 0;

        try
        {
            Check(((delegate* unmanaged[Stdcall]<nint, nint*, int>)Slot(dxgi, 7))(dxgi, &adapter), "GetAdapter");
            var description = stackalloc byte[312]; // DXGI_ADAPTER_DESC, the LUID behind the name, four numbers and three sizes
            Check(((delegate* unmanaged[Stdcall]<nint, byte*, int>)Slot(adapter, 8))(adapter, description), "GetDesc");
            return *(long*)(description + 296);
        }
        finally
        {
            Release(ref adapter);
            Marshal.Release(dxgi);
        }
    }

    private string Activate(nint device)
    {
        nint attributes = 0;
        nint* found = null;
        uint count = 0;

        try
        {
            Check(MFCreateAttributes(out attributes, 1), "MFCreateAttributes");
            var adapter = AdapterOf(device);
            var key = _adapterLuid;
            Check(((delegate* unmanaged[Stdcall]<nint, Guid*, byte*, uint, int>)Slot(attributes, 26))(attributes, &key, (byte*)&adapter, sizeof(long)), "SetBlob");
            var input = stackalloc Guid[2] { _video, _nv12 };
            var output = stackalloc Guid[2] { _video, _h264 };
            Check(MFTEnum2(_videoEncoders, 0x4 | 0x40, input, output, attributes, &found, &count), "MFTEnum2"); // Hardware, best first

            if (count == 0)
            {
                throw new COMException("This graphics card has no H.264 encoder", unchecked((int)0xC00D5212)); // MF_E_TOPO_CODEC_NOT_FOUND
            }

            var iid = _transformId;
            nint transform;
            Check(((delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)Slot(found[0], 33))(found[0], &iid, &transform), "ActivateObject");
            _transform = transform;
            var name = _friendlyName;
            char* text = null;
            uint length;
            var result = ((delegate* unmanaged[Stdcall]<nint, Guid*, char**, uint*, int>)Slot(found[0], 13))(found[0], &name, &text, &length);
            var shown = result < 0 ? "graphics card" : new string(text);
            Marshal.FreeCoTaskMem((nint)text);
            return shown;
        }
        finally
        {
            for (var i = 0; i < count; i++)
            {
                Marshal.Release(found[i]);
            }

            Marshal.FreeCoTaskMem((nint)found);
            Release(ref attributes);
        }
    }

    // IMFTransform: SetInputType 15, SetOutputType 16.
    private void SetType(int slot, Guid subtype, uint width, uint height, uint fps, uint kbps)
    {
        Check(MFCreateMediaType(out var type), "MFCreateMediaType");

        try
        {
            SetId(type, _majorType, _video);
            SetId(type, _subtype, subtype);
            SetPair(type, _frameSize, width, height);
            SetPair(type, _frameRate, fps, 1);
            SetPair(type, _pixelAspect, 1, 1);
            SetNumber(type, _interlace, 2); // Progressive
            SetNumber(type, _matrix, 1); // BT.709
            SetNumber(type, _range, 2); // 16-235

            if (kbps > 0)
            {
                SetNumber(type, _bitrate, kbps * 1000);
                SetNumber(type, _profile, 77); // Main
            }

            Check(((delegate* unmanaged[Stdcall]<nint, uint, nint, uint, int>)Slot(_transform, slot))(_transform, 0, type, 0), slot == 15 ? "SetInputType" : "SetOutputType");
        }
        finally
        {
            Marshal.Release(type);
        }
    }

    private int Message(uint message, nint value) => ((delegate* unmanaged[Stdcall]<nint, uint, nint, int>)Slot(_transform, 23))(_transform, message, value);

    // ICodecAPI::SetValue. A setting this encoder does not know is no reason to give up.
    private void Set(Guid setting, ushort kind, uint value)
    {
        var variant = stackalloc ulong[3];
        variant[0] = kind;
        variant[1] = value;
        variant[2] = 0;
        ((delegate* unmanaged[Stdcall]<nint, Guid*, void*, int>)Slot(_api, 9))(_api, &setting, variant);
    }

    // The encoder says on a queue of its own when it wants a picture and when it has one done.
    private void Listen()
    {
        while (true)
        {
            nint said;
            var result = ((delegate* unmanaged[Stdcall]<nint, uint, nint*, int>)Slot(_events, 3))(_events, 0, &said);

            if (result < 0)
            {
                _said.CompleteAdding();
                return;
            }

            int kind;
            result = ((delegate* unmanaged[Stdcall]<nint, int*, int>)Slot(said, 33))(said, &kind);
            Marshal.Release(said);

            if (result >= 0)
            {
                _said.Add(kind);
            }
        }
    }

    // Waits for its next word; true when a picture is done.
    private bool Hear()
    {
        int kind;

        try
        {
            if (!_said.TryTake(out kind, _most))
            {
                throw new COMException("The graphics card's encoder does not answer", unchecked((int)0x800705B4)); // ERROR_TIMEOUT
            }
        }
        catch (InvalidOperationException)
        {
            throw new COMException("The graphics card's encoder ended", unchecked((int)0xC00D3E85)); // MF_E_SHUTDOWN
        }

        if (kind == _needInput)
        {
            _wanted++;
        }

        return kind == _haveOutput;
    }

    private byte[]? Take()
    {
        var output = default(DataBuffer);
        nint buffer = 0;

        try
        {
            uint status;
            var result = ((delegate* unmanaged[Stdcall]<nint, uint, uint, DataBuffer*, uint*, int>)Slot(_transform, 25))(_transform, 0, 1, &output, &status);

            if (result == _streamChange)
            {
                nint type;
                Check(((delegate* unmanaged[Stdcall]<nint, uint, uint, nint*, int>)Slot(_transform, 14))(_transform, 0, 0, &type), "GetOutputAvailableType");
                result = ((delegate* unmanaged[Stdcall]<nint, uint, nint, uint, int>)Slot(_transform, 16))(_transform, 0, type, 0);
                Marshal.Release(type);
                Check(result, "SetOutputType");
                return null;
            }

            Check(result, "ProcessOutput");
            Check(((delegate* unmanaged[Stdcall]<nint, nint*, int>)Slot(output.Sample, 41))(output.Sample, &buffer), "ConvertToContiguousBuffer");
            byte* data;
            uint length;
            Check(((delegate* unmanaged[Stdcall]<nint, byte**, uint*, uint*, int>)Slot(buffer, 3))(buffer, &data, null, &length), "Lock");
            var picture = new ReadOnlySpan<byte>(data, (int)length).ToArray();
            ((delegate* unmanaged[Stdcall]<nint, int>)Slot(buffer, 4))(buffer);
            return picture;
        }
        finally
        {
            Release(ref buffer);
            Release(ref output.Events);
            Release(ref output.Sample);
        }
    }

    private void Free()
    {
        Release(ref _api);
        Release(ref _events);
        Release(ref _transform);
        Release(ref _manager);
    }

    [LibraryImport("mfplat.dll")]
    private static partial int MFStartup(uint version, uint flags);

    [LibraryImport("mfplat.dll")]
    private static partial int MFCreateSample(out nint sample);

    [LibraryImport("mfplat.dll")]
    private static partial int MFCreateMediaType(out nint type);

    [LibraryImport("mfplat.dll")]
    private static partial int MFCreateAttributes(out nint attributes, uint size);

    [LibraryImport("mfplat.dll")]
    private static partial int MFCreateDXGIDeviceManager(out uint token, out nint manager);

    [LibraryImport("mfplat.dll")]
    private static partial int MFCreateDXGISurfaceBuffer(Guid* iid, nint surface, uint index, int bottomUp, out nint buffer);

    [LibraryImport("mfplat.dll")]
    private static partial int MFTEnum2(Guid category, uint flags, Guid* input, Guid* output, nint attributes, nint** found, uint* count);

    [StructLayout(LayoutKind.Sequential)]
    private struct DataBuffer
    {
        public uint StreamId;
        public nint Sample;
        public uint Status;
        public nint Events;
    }
}
