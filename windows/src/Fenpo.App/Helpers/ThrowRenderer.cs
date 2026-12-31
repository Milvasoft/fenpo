using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using DirectN;
using DirectN.Extensions;
using DirectN.Extensions.Com;

namespace Fenpo.App.Helpers;

/// <summary>
/// What a scene around a thrown photo knows at one moment (cbuffer Moment in ThrowScenes.hlsl). Lengths are pixels from the
/// area's top left corner.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct ThrowMoment
{
    /// <summary>Size of the area.</summary>
    public System.Numerics.Vector2 Size;

    /// <summary>Where the photo comes in, on the lower edge.</summary>
    public System.Numerics.Vector2 Entry;

    /// <summary>Where it stays.</summary>
    public System.Numerics.Vector2 Rest;

    /// <summary>Its centre now.</summary>
    public System.Numerics.Vector2 Photo;

    /// <summary>Half its size now.</summary>
    public System.Numerics.Vector2 Half;

    /// <summary>Radians, clockwise.</summary>
    public float Turn;

    /// <summary>0..1.</summary>
    public float Opacity;

    /// <summary>Seconds since it came in.</summary>
    public float Time;

    /// <summary>When it rests.</summary>
    public float Length;

    /// <summary>When everything is gone.</summary>
    public float End;

    /// <summary>Side of the square it turns in.</summary>
    public float Unit;

    /// <summary>1 with a still of the desktop.</summary>
    public float HasDesktop;

    /// <summary>1 with the photo's picture.</summary>
    public float HasPicture;

    /// <summary>The photo's scale now.</summary>
    public float Zoom;

    /// <summary>1 if the picture is a file's icon, which has no card around it.</summary>
    public float Bare;
}

/// <summary>
/// Draws a scene of ThrowScenes.hlsl on the graphics card. Used by one thread at a time.
/// </summary>
public sealed partial class ThrowRenderer : IDisposable
{
    private static readonly ConcurrentDictionary<string, Lazy<byte[]>> _compiled = [];

    private readonly IComObject<ID3D11Device> _device;
    private readonly IComObject<ID3D11DeviceContext> _context;
    private readonly IComObject<ID3D11VertexShader> _corners;
    private readonly IComObject<ID3D11PixelShader> _scene;
    private readonly IComObject<ID3D11Buffer> _moment;
    private readonly IComObject<ID3D11SamplerState> _smooth;
    private readonly List<IDisposable> _pictures = [];

    /// <summary>
    /// Initializes a new instance of the <see cref="ThrowRenderer"/> class. Takes a moment the first time a scene is made;
    /// call it away from the UI thread.
    /// </summary>
    /// <param name="scene">Entry point in the shader file.</param>
    /// <param name="cache">Folder where compiled scenes are kept.</param>
    /// <exception cref="COMException">There is no graphics card, or it cannot do this.</exception>
    public ThrowRenderer(string scene, string cache)
    {
        _device = D3D11Functions.D3D11CreateDevice(null, D3D_DRIVER_TYPE.D3D_DRIVER_TYPE_HARDWARE, D3D11_CREATE_DEVICE_FLAG.D3D11_CREATE_DEVICE_BGRA_SUPPORT, out _context, [D3D_FEATURE_LEVEL.D3D_FEATURE_LEVEL_11_0]);

        try
        {
            _corners = Make(Code("Corner", "vs_5_0", cache), (code, length) => _device.CreateVertexShader(code, length, null));
            _scene = Make(Code(scene, "ps_5_0", cache), (code, length) => _device.CreatePixelShader(code, length, null));
            _moment = _device.CreateBuffer(new D3D11_BUFFER_DESC { ByteWidth = (uint)Marshal.SizeOf<ThrowMoment>(), Usage = D3D11_USAGE.D3D11_USAGE_DEFAULT, BindFlags = (uint)D3D11_BIND_FLAG.D3D11_BIND_CONSTANT_BUFFER });
            _smooth = _device.CreateSamplerState(new D3D11_SAMPLER_DESC
            {
                Filter = D3D11_FILTER.D3D11_FILTER_MIN_MAG_MIP_LINEAR,
                AddressU = D3D11_TEXTURE_ADDRESS_MODE.D3D11_TEXTURE_ADDRESS_CLAMP,
                AddressV = D3D11_TEXTURE_ADDRESS_MODE.D3D11_TEXTURE_ADDRESS_CLAMP,
                AddressW = D3D11_TEXTURE_ADDRESS_MODE.D3D11_TEXTURE_ADDRESS_CLAMP,
            });
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    /// <summary>
    /// Gets the graphics card's device.
    /// </summary>
    public IComObject<ID3D11Device> Device => _device;

    /// <summary>
    /// Gets its context.
    /// </summary>
    public IComObject<ID3D11DeviceContext> Context => _context;

    /// <summary>
    /// Compiles a scene if that was not done yet, so that the first photo does not wait for it.
    /// </summary>
    /// <param name="scene">Entry point in the shader file.</param>
    /// <param name="cache">Folder where compiled scenes are kept.</param>
    public static void Prepare(string scene, string cache)
    {
        Code("Corner", "vs_5_0", cache);
        Code(scene, "ps_5_0", cache);
    }

    /// <summary>
    /// Gives the scene a picture.
    /// </summary>
    /// <param name="slot">0 the photo, 1 the desktop.</param>
    /// <param name="bgra">Pixels, 4 bytes each, premultiplied.</param>
    /// <param name="width">Width.</param>
    /// <param name="height">Height.</param>
    public unsafe void Show(uint slot, ReadOnlySpan<byte> bgra, int width, int height)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(bgra.Length, width * height * 4);

        fixed (byte* pixels = bgra)
        {
            var texture = _device.CreateTexture2D<ID3D11Texture2D>(
                new D3D11_TEXTURE2D_DESC
                {
                    Width = (uint)width,
                    Height = (uint)height,
                    MipLevels = 1,
                    ArraySize = 1,
                    Format = DXGI_FORMAT.DXGI_FORMAT_B8G8R8A8_UNORM,
                    SampleDesc = new DXGI_SAMPLE_DESC { Count = 1 },
                    Usage = D3D11_USAGE.D3D11_USAGE_IMMUTABLE,
                    BindFlags = (uint)D3D11_BIND_FLAG.D3D11_BIND_SHADER_RESOURCE,
                },
                new D3D11_SUBRESOURCE_DATA { pSysMem = (nint)pixels, SysMemPitch = (uint)width * 4 });
            _pictures.Add(texture);
            var view = _device.CreateShaderResourceView(texture, null);
            _pictures.Add(view);
            _context.PSSetShaderResource(slot, view);
        }
    }

    /// <summary>
    /// Draws one moment.
    /// </summary>
    /// <param name="target">Where to.</param>
    /// <param name="width">Its width: the area's, or less for a slower card.</param>
    /// <param name="height">Its height.</param>
    /// <param name="moment">The moment, in the area's pixels.</param>
    public unsafe void Draw(IComObject<ID3D11RenderTargetView> target, int width, int height, ThrowMoment moment)
    {
        // The shader counts in the target's pixels.
        var scale = width / moment.Size.X;
        moment.Size *= scale;
        moment.Entry *= scale;
        moment.Rest *= scale;
        moment.Photo *= scale;
        moment.Half *= scale;
        moment.Unit *= scale;
        _context.Object.UpdateSubresource(_moment.Object, 0, 0, (nint)(&moment), 0, 0);
        _context.OMSetRenderTarget(target);
        _context.RSSetViewport(new D3D11_VIEWPORT { Width = width, Height = height, MaxDepth = 1 });
        _context.IASetPrimitiveTopology(D3D_PRIMITIVE_TOPOLOGY.D3D_PRIMITIVE_TOPOLOGY_TRIANGLELIST);
        _context.VSSetShader(_corners);
        _context.PSSetShader(_scene);
        _context.PSSetConstantBuffer(0, _moment);
        _context.PSSetSampler(0, _smooth);
        _context.Draw(3, 0);
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        foreach (var picture in _pictures)
        {
            picture.Dispose();
        }

        _pictures.Clear();
        _smooth?.Dispose();
        _moment?.Dispose();
        _scene?.Dispose();
        _corners?.Dispose();
        _context?.Dispose();
        _device?.Dispose();
    }

    private static unsafe T Make<T>(byte[] code, Func<nint, nuint, T> make)
    {
        fixed (byte* start = code)
        {
            return make((nint)start, (nuint)code.Length);
        }
    }

    // Making one takes about a second, so it is kept for the next start; a new Fenpo with another source makes it again.
    private static byte[] Code(string entry, string target, string cache) => _compiled.GetOrAdd(entry, _ => new Lazy<byte[]>(() =>
    {
        var source = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Assets", "Throw", "ThrowScenes.hlsl"));
        var file = Path.Combine(cache, $"{entry}-{Convert.ToHexString(SHA256.HashData(source))[..16]}.cso");

        if (File.Exists(file) && File.ReadAllBytes(file) is { Length: > 0 } kept)
        {
            return kept;
        }

        using var blob = D3D11Functions.D3DCompile(source, entry, target);
        var code = new byte[(int)blob.Object.GetBufferSize()];
        Marshal.Copy(blob.Object.GetBufferPointer(), code, 0, code.Length);
        Keep(cache, entry, file, code);
        return code;
    })).Value;

    private static void Keep(string cache, string entry, string file, byte[] code)
    {
        try
        {
            Directory.CreateDirectory(cache);

            foreach (var old in Directory.EnumerateFiles(cache, $"{entry}-*"))
            {
                File.Delete(old);
            }

            // Whole or not at all.
            File.WriteAllBytes(file + ".new", code);
            File.Move(file + ".new", file, overwrite: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Made again next time.
        }
    }
}
