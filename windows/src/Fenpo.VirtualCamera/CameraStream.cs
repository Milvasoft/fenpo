namespace Fenpo.VirtualCamera;

/// <summary>
/// The virtual camera's video stream: NV12 at 30 fps, 1920x1080 or 1280x720 as the app picks (a smaller picture is
/// less work for every PC, above all one without a graphics card). Every requested sample gets the newest decoded frame
/// from the phone (<see cref="PhoneFrames"/>), or a placeholder while the phone sends nothing.
/// </summary>
[GeneratedComClass]
public unsafe partial class CameraStream : IMFAttributes, IMFMediaStream2, IMFMediaStream, IMFMediaEventGenerator, IKsControl, IDisposable
{
    private const uint _allocatorSamples = 10;

    // The sizes offered, the first the default; the phone is asked for the one the app picks.
    private static readonly (int Width, int Height)[] _sizes = [(1920, 1080), (1280, 720)];

    private readonly Lock _lock = new();
    private readonly CameraSource _source;
    private PhoneFrames _frames = new(_sizes[0].Width, _sizes[0].Height);
    private AllocatorSample.Filler _fill;
    private (int Width, int Height) _size = _sizes[0];
    private MFAttributes _attributes = new(nameof(CameraStream));
    private ComObject<IMFMediaEventQueue>? _queue;
    private ComObject<IMFStreamDescriptor>? _descriptor;
    private nint _rawAllocator;
    private MF_STREAM_STATE _state = MF_STREAM_STATE.MF_STREAM_STATE_STOPPED;

    /// <summary>
    /// Initializes a new instance of the <see cref="CameraStream"/> class.
    /// </summary>
    /// <param name="source">The source it belongs to.</param>
    /// <param name="index">Stream id.</param>
    public CameraStream(CameraSource source, uint index)
    {
        _source = source;
        _fill = _frames.Fill;
        _attributes.Set(Constants.MF_DEVICESTREAM_STREAM_CATEGORY, Constants.PINNAME_VIDEO_CAPTURE);
        _attributes.Set(Constants.MF_DEVICESTREAM_STREAM_ID, index);
        _attributes.Set(Constants.MF_DEVICESTREAM_FRAMESERVER_SHARED, 1u);
        _attributes.Set(Constants.MF_DEVICESTREAM_ATTRIBUTE_FRAMESOURCE_TYPES, (uint)MFFrameSourceTypes.MFFrameSourceTypes_Color);

        Functions.MFCreateEventQueue(out var queue).ThrowOnError();
        _queue = new ComObject<IMFMediaEventQueue>(queue);

        var types = new IMFMediaType[_sizes.Length];

        for (var typeIndex = 0; typeIndex < _sizes.Length; typeIndex++)
        {
            var (width, height) = _sizes[typeIndex];
            Functions.MFCreateMediaType(out var type).ThrowOnError();
            type.SetGUID(Constants.MF_MT_MAJOR_TYPE, Constants.MFMediaType_Video).ThrowOnError();
            type.SetGUID(Constants.MF_MT_SUBTYPE, Constants.MFVideoFormat_NV12).ThrowOnError();
            type.SetUINT64(Constants.MF_MT_FRAME_SIZE, ((ulong)width << 32) | (uint)height).ThrowOnError();
            type.SetUINT32(Constants.MF_MT_DEFAULT_STRIDE, (uint)width).ThrowOnError();
            type.SetUINT32(Constants.MF_MT_INTERLACE_MODE, (uint)MFVideoInterlaceMode.MFVideoInterlace_Progressive).ThrowOnError();
            type.SetUINT32(Constants.MF_MT_ALL_SAMPLES_INDEPENDENT, 1u).ThrowOnError();
            type.SetUINT64(Constants.MF_MT_FRAME_RATE, (30ul << 32) | 1).ThrowOnError();
            type.SetUINT32(Constants.MF_MT_AVG_BITRATE, (uint)(width * height * 12 * 30)).ThrowOnError();
            type.SetUINT64(Constants.MF_MT_PIXEL_ASPECT_RATIO, (1ul << 32) | 1).ThrowOnError();
            types[typeIndex] = type;
        }

        Functions.MFCreateStreamDescriptor(index, (uint)types.Length, types, out var descriptor).ThrowOnError();
        descriptor.GetMediaTypeHandler(out var handlerObject).ThrowOnError();
        using var handler = new ComObject<IMFMediaTypeHandler>(handlerObject);
        handler.Object.SetCurrentMediaType(types[0]).ThrowOnError();
        _descriptor = new ComObject<IMFStreamDescriptor>(descriptor);
    }

    /// <summary>
    /// Gets the stream's attributes, for the source.
    /// </summary>
    public IMFAttributes Attributes => _attributes;

    /// <summary>
    /// Starts delivering samples. Start, stop and the sample requests hold one lock, so the decoder is never ended
    /// while a request uses it.
    /// </summary>
    /// <param name="type">The media type picked; null to resume.</param>
    /// <returns>The result.</returns>
    public HRESULT Start(IComObject<IMFMediaType>? type)
    {
        lock (_lock)
        {
            if (_queue is not { } queue || _rawAllocator == 0)
            {
                return Constants.MF_E_SHUTDOWN;
            }

            if (type is not null)
            {
                UseSize(type.Object);

                // IMFVideoSampleAllocator::InitializeSampleAllocator
                var result = 0;
                ComObject.WithComInstance(type, pointer => result = ((delegate* unmanaged[Stdcall]<nint, uint, nint, int>)Slot(_rawAllocator, 5))(_rawAllocator, _allocatorSamples, pointer));

                if (result < 0)
                {
                    return result;
                }
            }

            _frames.Start();
            queue.Object.QueueEventParamVar((uint)MF_EVENT_TYPE.MEStreamStarted, Guid.Empty, Constants.S_OK, 0).ThrowOnError();
            _state = MF_STREAM_STATE.MF_STREAM_STATE_RUNNING;
            return Constants.S_OK;
        }
    }

    /// <summary>
    /// Stops delivering samples.
    /// </summary>
    /// <returns>The result.</returns>
    public HRESULT Stop()
    {
        lock (_lock)
        {
            if (_queue is not { } queue || _rawAllocator == 0)
            {
                return Constants.MF_E_SHUTDOWN;
            }

            _frames.Stop();

            // IMFVideoSampleAllocator::UninitializeSampleAllocator
            ((delegate* unmanaged[Stdcall]<nint, int>)Slot(_rawAllocator, 4))(_rawAllocator);
            queue.Object.QueueEventParamVar((uint)MF_EVENT_TYPE.MEStreamStopped, Guid.Empty, Constants.S_OK, 0).ThrowOnError();
            _state = MF_STREAM_STATE.MF_STREAM_STATE_STOPPED;
            return Constants.S_OK;
        }
    }

    /// <summary>
    /// Ends the stream for good.
    /// </summary>
    public void Shutdown()
    {
        lock (_lock)
        {
            _frames.Stop();
            _queue?.Object.Shutdown();
        }
    }

    private static nint Slot(nint instance, int slot) => (*(nint**)instance)[slot];

    // The app picked a size: the frames are made at that size from now on. Called with the lock held.
    private void UseSize(IMFMediaType type)
    {
        if (!type.GetUINT64(Constants.MF_MT_FRAME_SIZE, out var packed).IsSuccess)
        {
            return;
        }

        var size = ((int)(packed >> 32), (int)(packed & 0xFFFFFFFF));

        if (size == _size)
        {
            return;
        }

        _frames.Dispose();
        _frames = new PhoneFrames(size.Item1, size.Item2);
        _fill = _frames.Fill;
        _size = size;
        ComServer.Log($"The app picked {size.Item1}x{size.Item2}");
    }

    /// <summary>
    /// Takes Frame Server's sample allocator, as a raw pointer: a managed wrapper of it was released again by the
    /// finalizer.
    /// </summary>
    /// <param name="allocator">IMFVideoSampleAllocatorEx.</param>
    /// <returns>The result.</returns>
    public HRESULT SetAllocator(nint allocator)
    {
        if (allocator == 0)
        {
            return Constants.E_POINTER;
        }

        var raw = AllocatorSample.Query(allocator);

        lock (_lock)
        {
            if (Interlocked.Exchange(ref _rawAllocator, raw) is var old and not 0)
            {
                Marshal.Release(old);
            }
        }

        return raw == 0 ? Constants.E_NOINTERFACE : Constants.S_OK;
    }

    /// <summary>
    /// Frames are made in system memory: the D3D manager is not given to the allocator.
    /// </summary>
    /// <param name="manager">IMFDXGIDeviceManager.</param>
    /// <returns>S_OK.</returns>
    public HRESULT SetD3DManager(nint manager) => Constants.S_OK;

    /// <inheritdoc/>
    public HRESULT RequestSample(nint token)
    {
        try
        {
            lock (_lock)
            {
                if (_rawAllocator == 0 || _queue is not { } queue)
                {
                    return Constants.MF_E_SHUTDOWN;
                }

                var sample = AllocatorSample.Make(_rawAllocator, Functions.MFGetSystemTime(), 333333, _size.Width * _size.Height * 3 / 2, token, _fill);

                try
                {
                    queue.Object.QueueEventParamUnk((uint)MF_EVENT_TYPE.MEMediaSample, Guid.Empty, Constants.S_OK, sample).ThrowOnError();
                }
                finally
                {
                    // The queue holds its own reference; this one goes now, so the sample returns to the allocator as
                    // soon as the app is done with it.
                    Marshal.Release(sample);
                }

                return Constants.S_OK;
            }
        }
        catch (Exception exception)
        {
            ComServer.Log($"Delivering a frame failed: {exception}");
            return exception.HResult;
        }
    }

    /// <inheritdoc/>
    public HRESULT SetStreamState(MF_STREAM_STATE value)
    {
        if (_state == value)
        {
            return Constants.S_OK;
        }

        switch (value)
        {
            case MF_STREAM_STATE.MF_STREAM_STATE_STOPPED:
                return Stop();
            case MF_STREAM_STATE.MF_STREAM_STATE_RUNNING:
                return Start(null);
            case MF_STREAM_STATE.MF_STREAM_STATE_PAUSED when _state == MF_STREAM_STATE.MF_STREAM_STATE_RUNNING:
                _state = value;
                return Constants.S_OK;
            default:
                return Constants.MF_E_INVALID_STATE_TRANSITION;
        }
    }

    /// <inheritdoc/>
    public HRESULT GetStreamState(out MF_STREAM_STATE value)
    {
        value = _state;
        return Constants.S_OK;
    }

    /// <inheritdoc/>
    public HRESULT BeginGetEvent(IMFAsyncCallback callback, nint state)
    {
        lock (_lock)
        {
            return _queue is { } queue ? queue.Object.BeginGetEvent(callback, state) : Constants.MF_E_SHUTDOWN;
        }
    }

    /// <inheritdoc/>
    public HRESULT EndGetEvent(IMFAsyncResult result, out IMFMediaEvent evt)
    {
        lock (_lock)
        {
            if (_queue is not { } queue)
            {
                evt = null!;
                return Constants.MF_E_SHUTDOWN;
            }

            return queue.Object.EndGetEvent(result, out evt);
        }
    }

    /// <inheritdoc/>
    public HRESULT GetEvent(MEDIA_EVENT_GENERATOR_GET_EVENT_FLAGS flags, out IMFMediaEvent evt)
    {
        lock (_lock)
        {
            if (_queue is not { } queue)
            {
                evt = null!;
                return Constants.MF_E_SHUTDOWN;
            }

            return queue.Object.GetEvent((uint)flags, out evt);
        }
    }

    /// <inheritdoc/>
    public HRESULT QueueEvent(uint type, in Guid extendedType, HRESULT hrStatus, nint value)
    {
        lock (_lock)
        {
            return _queue is { } queue ? queue.Object.QueueEventParamVar(type, extendedType, hrStatus, value) : Constants.MF_E_SHUTDOWN;
        }
    }

    /// <inheritdoc/>
    public HRESULT GetMediaSource(out IMFMediaSource mediaSource)
    {
        mediaSource = _source;
        return Constants.S_OK;
    }

    /// <inheritdoc/>
    public HRESULT GetStreamDescriptor(out IMFStreamDescriptor streamDescriptor)
    {
        if (_descriptor is not { } descriptor)
        {
            streamDescriptor = null!;
            return Constants.MF_E_SHUTDOWN;
        }

        streamDescriptor = descriptor.Object;
        return Constants.S_OK;
    }

    /// <inheritdoc/>
    public HRESULT KsEvent(in KSIDENTIFIER Event, uint EventLength, nint EventData, uint DataLength, out uint BytesReturned)
    {
        BytesReturned = 0;
        return HRESULT.FromWin32(WIN32_ERROR.ERROR_SET_NOT_FOUND);
    }

    /// <inheritdoc/>
    public HRESULT KsMethod(in KSIDENTIFIER Method, uint MethodLength, nint MethodData, uint DataLength, out uint BytesReturned)
    {
        BytesReturned = 0;
        return HRESULT.FromWin32(WIN32_ERROR.ERROR_SET_NOT_FOUND);
    }

    /// <inheritdoc/>
    public HRESULT KsProperty(in KSIDENTIFIER Property, uint PropertyLength, nint PropertyData, uint DataLength, out uint BytesReturned)
    {
        BytesReturned = 0;
        return HRESULT.FromWin32(WIN32_ERROR.ERROR_SET_NOT_FOUND);
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        _frames.Dispose();
        Interlocked.Exchange(ref _attributes!, null)?.Dispose();
        Interlocked.Exchange(ref _descriptor, null)?.Dispose();
        Interlocked.Exchange(ref _queue, null)?.Dispose();

        if (Interlocked.Exchange(ref _rawAllocator, 0) is var raw and not 0)
        {
            Marshal.Release(raw);
        }

        GC.SuppressFinalize(this);
    }

    HRESULT IMFAttributes.Compare(IMFAttributes? pTheirs, MF_ATTRIBUTES_MATCH_TYPE MatchType, out BOOL pbResult) => ((IMFAttributes)_attributes).Compare(pTheirs, MatchType, out pbResult);
    HRESULT IMFAttributes.CompareItem(in Guid guidKey, in PROPVARIANT Value, out BOOL pbResult) => ((IMFAttributes)_attributes).CompareItem(guidKey, Value, out pbResult);
    HRESULT IMFAttributes.CopyAllItems(IMFAttributes? pDest) => ((IMFAttributes)_attributes).CopyAllItems(pDest);
    HRESULT IMFAttributes.DeleteAllItems() => ((IMFAttributes)_attributes).DeleteAllItems();
    HRESULT IMFAttributes.DeleteItem(in Guid guidKey) => ((IMFAttributes)_attributes).DeleteItem(guidKey);
    HRESULT IMFAttributes.GetAllocatedBlob(in Guid guidKey, out nint ppBuf, out uint pcbSize) => ((IMFAttributes)_attributes).GetAllocatedBlob(guidKey, out ppBuf, out pcbSize);
    HRESULT IMFAttributes.GetAllocatedString(in Guid guidKey, out PWSTR ppwszValue, out uint pcchLength) => ((IMFAttributes)_attributes).GetAllocatedString(guidKey, out ppwszValue, out pcchLength);
    HRESULT IMFAttributes.GetBlob(in Guid guidKey, nint pBuf, uint cbBufSize, nint pcbBlobSize) => ((IMFAttributes)_attributes).GetBlob(guidKey, pBuf, cbBufSize, pcbBlobSize);
    HRESULT IMFAttributes.GetBlobSize(in Guid guidKey, out uint pcbBlobSize) => ((IMFAttributes)_attributes).GetBlobSize(guidKey, out pcbBlobSize);
    HRESULT IMFAttributes.GetCount(out uint pcItems) => ((IMFAttributes)_attributes).GetCount(out pcItems);
    HRESULT IMFAttributes.GetDouble(in Guid guidKey, out double pfValue) => ((IMFAttributes)_attributes).GetDouble(guidKey, out pfValue);
    HRESULT IMFAttributes.GetGUID(in Guid guidKey, out Guid pguidValue) => ((IMFAttributes)_attributes).GetGUID(guidKey, out pguidValue);
    HRESULT IMFAttributes.GetItem(in Guid guidKey, nint pValue) => ((IMFAttributes)_attributes).GetItem(guidKey, pValue);
    HRESULT IMFAttributes.GetItemByIndex(uint unIndex, out Guid pguidKey, nint pValue) => ((IMFAttributes)_attributes).GetItemByIndex(unIndex, out pguidKey, pValue);
    HRESULT IMFAttributes.GetItemType(in Guid guidKey, out MF_ATTRIBUTE_TYPE pType) => ((IMFAttributes)_attributes).GetItemType(guidKey, out pType);
    HRESULT IMFAttributes.GetString(in Guid guidKey, PWSTR pwszValue, uint cchBufSize, nint pcchLength) => ((IMFAttributes)_attributes).GetString(guidKey, pwszValue, cchBufSize, pcchLength);
    HRESULT IMFAttributes.GetStringLength(in Guid guidKey, out uint pcchLength) => ((IMFAttributes)_attributes).GetStringLength(guidKey, out pcchLength);
    HRESULT IMFAttributes.GetUINT32(in Guid guidKey, out uint punValue) => ((IMFAttributes)_attributes).GetUINT32(guidKey, out punValue);
    HRESULT IMFAttributes.GetUINT64(in Guid guidKey, out ulong punValue) => ((IMFAttributes)_attributes).GetUINT64(guidKey, out punValue);
    HRESULT IMFAttributes.GetUnknown(in Guid guidKey, in Guid riid, out nint ppv) => ((IMFAttributes)_attributes).GetUnknown(guidKey, riid, out ppv);
    HRESULT IMFAttributes.LockStore() => ((IMFAttributes)_attributes).LockStore();
    HRESULT IMFAttributes.SetBlob(in Guid guidKey, nint pBuf, uint cbBufSize) => ((IMFAttributes)_attributes).SetBlob(guidKey, pBuf, cbBufSize);
    HRESULT IMFAttributes.SetDouble(in Guid guidKey, double fValue) => ((IMFAttributes)_attributes).SetDouble(guidKey, fValue);
    HRESULT IMFAttributes.SetGUID(in Guid guidKey, in Guid guidValue) => ((IMFAttributes)_attributes).SetGUID(guidKey, guidValue);
    HRESULT IMFAttributes.SetItem(in Guid guidKey, in PROPVARIANT Value) => ((IMFAttributes)_attributes).SetItem(guidKey, Value);
    HRESULT IMFAttributes.SetString(in Guid guidKey, PWSTR wszValue) => ((IMFAttributes)_attributes).SetString(guidKey, wszValue);
    HRESULT IMFAttributes.SetUINT32(in Guid guidKey, uint unValue) => ((IMFAttributes)_attributes).SetUINT32(guidKey, unValue);
    HRESULT IMFAttributes.SetUINT64(in Guid guidKey, ulong unValue) => ((IMFAttributes)_attributes).SetUINT64(guidKey, unValue);
    HRESULT IMFAttributes.SetUnknown(in Guid guidKey, nint pUnknown) => ((IMFAttributes)_attributes).SetUnknown(guidKey, pUnknown);
    HRESULT IMFAttributes.UnlockStore() => ((IMFAttributes)_attributes).UnlockStore();
}
