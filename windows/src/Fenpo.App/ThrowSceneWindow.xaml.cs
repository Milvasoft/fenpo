using System.Runtime.InteropServices;
using DirectN;
using DirectN.Extensions;
using DirectN.Extensions.Com;
using Fenpo.App.Helpers;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Windows.Graphics;
using Windows.Graphics.Imaging;
using WinRT.Interop;

namespace Fenpo.App;

/// <summary>
/// The scene around a thrown photo, drawn by the graphics card over the whole screen for the second or two it takes. Bends
/// the desktop by drawing a still of it that is taken when the photo comes and never leaves this window. Clicks go through
/// it and it never takes the focus.
/// </summary>
public sealed partial class ThrowSceneWindow : Window
{
    // More is not seen while everything moves; a card that shares the PC's memory gets less.
    private const double _mostPixels = 3_700_000;
    private const double _mostPixelsShared = 950_000;
    private const ulong _ownMemory = 1UL << 30;

    private static readonly Guid _panelNativeId = new("63aad0b8-7c24-40ff-85a8-640d944cc325");

    private readonly ThrowRenderer _renderer;
    private readonly IComObject<IDXGISwapChain1> _swapChain;
    private readonly IComObject<ID3D11Texture2D> _buffer;
    private readonly IComObject<ID3D11RenderTargetView> _target;
    private readonly int _width;
    private readonly int _height;
    private bool _closed;

    /// <summary>
    /// Initializes a new instance of the <see cref="ThrowSceneWindow"/> class and shows it, empty.
    /// </summary>
    /// <param name="renderer">Draws the scene; belongs to this window from now on.</param>
    /// <param name="area">The part of the screen the photo flies over, in pixels.</param>
    /// <exception cref="COMException">The graphics card cannot show it.</exception>
    public ThrowSceneWindow(ThrowRenderer renderer, RectInt32 area)
    {
        _renderer = renderer;
        InitializeComponent();
        Closed += (sender, e) => Free();

        try
        {
            using var device = renderer.Device.As<IDXGIDevice1>()!;
            using var adapter = device.GetAdapter()!;
            using var factory = adapter.GetParent<IDXGIFactory2>()!;
            adapter.Object.GetDesc(out var card).ThrowOnError();
            var most = card.DedicatedVideoMemory >= (nuint)_ownMemory ? _mostPixels : _mostPixelsShared;
            var scale = Math.Min(1, Math.Sqrt(most / ((double)area.Width * area.Height)));
            _width = Math.Max(1, (int)(area.Width * scale));
            _height = Math.Max(1, (int)(area.Height * scale));
            _swapChain = factory.CreateSwapChainForComposition<IDXGISwapChain1>(device, new DXGI_SWAP_CHAIN_DESC1
            {
                Width = (uint)_width,
                Height = (uint)_height,
                Format = DXGI_FORMAT.DXGI_FORMAT_B8G8R8A8_UNORM,
                SampleDesc = new DXGI_SAMPLE_DESC { Count = 1 },
                BufferUsage = DXGI_USAGE.DXGI_USAGE_RENDER_TARGET_OUTPUT,
                BufferCount = 2,
                Scaling = DXGI_SCALING.DXGI_SCALING_STRETCH,
                SwapEffect = DXGI_SWAP_EFFECT.DXGI_SWAP_EFFECT_FLIP_SEQUENTIAL,
                AlphaMode = DXGI_ALPHA_MODE.DXGI_ALPHA_MODE_PREMULTIPLIED,
            });
            _buffer = _swapChain.GetBuffer<ID3D11Texture2D>(0)!;
            _target = renderer.Device.CreateRenderTargetView(_buffer, null);
            Panel.Width = _width;
            Panel.Height = _height;
            Hang(_swapChain);
        }
        catch
        {
            Close();
            throw;
        }

        var presenter = OverlappedPresenter.CreateForContextMenu();
        presenter.IsAlwaysOnTop = true;
        presenter.SetBorderAndTitleBar(false, false);
        AppWindow.SetPresenter(presenter);
        var hwnd = WindowNative.GetWindowHandle(this);
        NativeMethods.HideFromSwitchers(hwnd);
        NativeMethods.LetClicksThrough(hwnd);
        AppWindow.MoveAndResize(area);
        AppWindow.Show(activateWindow: false);
        NativeMethods.RemoveFrame(hwnd);
    }

    /// <summary>
    /// Gets what a scene needs ready: compiled, with the photo and a still of the desktop. Call it away from the UI thread.
    /// </summary>
    /// <param name="scene">Entry point in the shader file.</param>
    /// <param name="cache">Folder where compiled scenes are kept.</param>
    /// <param name="area">The part of the screen, in pixels.</param>
    /// <param name="photo">The photo's preview, or empty.</param>
    /// <param name="longest">The photo's longest side on the screen, in pixels.</param>
    /// <returns>The renderer, and which pictures it has.</returns>
    /// <exception cref="COMException">There is no graphics card.</exception>
    public static async Task<(ThrowRenderer Renderer, bool Desktop, bool Photo)> PrepareAsync(string scene, string cache, RectInt32 area, byte[] photo, int longest)
    {
        var renderer = new ThrowRenderer(scene, cache);

        try
        {
            var desktop = Still(area);

            if (desktop is not null)
            {
                renderer.Show(1, desktop, area.Width, area.Height);
            }

            if (photo.Length == 0)
            {
                return (renderer, desktop is not null, false);
            }

            using var stream = new MemoryStream(photo);
            var decoder = await BitmapDecoder.CreateAsync(stream.AsRandomAccessStream());
            // About as large as it is shown: the graphics card would leave out rows of a larger one.
            var scale = Math.Min(1, longest / (double)Math.Max(decoder.PixelWidth, decoder.PixelHeight));
            var (width, height) = (Math.Max(1, (uint)(decoder.PixelWidth * scale)), Math.Max(1, (uint)(decoder.PixelHeight * scale)));
            var transform = new BitmapTransform { ScaledWidth = width, ScaledHeight = height, InterpolationMode = BitmapInterpolationMode.Fant };
            var pixels = await decoder.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, transform, ExifOrientationMode.RespectExifOrientation, ColorManagementMode.ColorManageToSRgb);

            // A photo taken upright lies on its side in the file.
            var turned = decoder.OrientedPixelWidth != decoder.PixelWidth;
            renderer.Show(0, pixels.DetachPixelData(), (int)(turned ? height : width), (int)(turned ? width : height));
            return (renderer, desktop is not null, true);
        }
        catch
        {
            renderer.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Shows one moment.
    /// </summary>
    /// <param name="moment">The moment, in the area's pixels.</param>
    public void Draw(ThrowMoment moment)
    {
        if (_closed)
        {
            return;
        }

        _renderer.Draw(_target, _width, _height, moment);
        _swapChain.Object.Present(0, 0).ThrowOnError();
    }

    // The desktop as it is now, without the pointer; null where Windows does not give it.
    private static byte[]? Still(RectInt32 area)
    {
        const uint copy = 0x00CC0020; // SRCCOPY
        var screen = GetDC(0);
        var memory = CreateCompatibleDC(screen);
        var info = new BitmapInfo { Size = 40, Width = area.Width, Height = -area.Height, Planes = 1, BitCount = 32 };
        var bitmap = CreateDIBSection(screen, in info, 0, out var bits, 0, 0);

        try
        {
            if (bitmap == 0)
            {
                return null;
            }

            var before = SelectObject(memory, bitmap);
            var done = BitBlt(memory, 0, 0, area.Width, area.Height, screen, area.X, area.Y, copy);
            _ = SelectObject(memory, before);

            if (!done)
            {
                return null;
            }

            var pixels = new byte[area.Width * area.Height * 4];
            Marshal.Copy(bits, pixels, 0, pixels.Length);
            return pixels;
        }
        finally
        {
            _ = DeleteObject(bitmap);
            _ = DeleteDC(memory);
            _ = ReleaseDC(0, screen);
        }
    }

    private unsafe void Hang(IComObject<IDXGISwapChain1>? swapChain)
    {
        Marshal.ThrowExceptionForHR(Marshal.QueryInterface(((WinRT.IWinRTObject)Panel).NativeObject.ThisPtr, in _panelNativeId, out var panel));
        var pointer = swapChain is null ? 0 : ComObject.GetOrCreateComInstance<IDXGISwapChain>(swapChain.Object);

        try
        {
            // ISwapChainPanelNative::SetSwapChain
            Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<nint, nint, int>)(*(nint**)panel)[3])(panel, pointer));
        }
        finally
        {
            Marshal.Release(panel);

            if (pointer != 0)
            {
                Marshal.Release(pointer);
            }
        }
    }

    private void Free()
    {
        if (_closed)
        {
            return;
        }

        _closed = true;

        if (_swapChain is not null)
        {
            Hang(null);
        }

        _target?.Dispose();
        _buffer?.Dispose();
        _swapChain?.Dispose();
        _renderer.Dispose();
    }

    [LibraryImport("user32.dll")]
    private static partial nint GetDC(nint window);

    [LibraryImport("user32.dll")]
    private static partial int ReleaseDC(nint window, nint dc);

    [LibraryImport("gdi32.dll")]
    private static partial nint CreateCompatibleDC(nint dc);

    [LibraryImport("gdi32.dll")]
    private static partial int DeleteDC(nint dc);

    [LibraryImport("gdi32.dll")]
    private static partial nint CreateDIBSection(nint dc, in BitmapInfo info, uint usage, out nint bits, nint section, uint offset);

    [LibraryImport("gdi32.dll")]
    private static partial nint SelectObject(nint dc, nint item);

    [LibraryImport("gdi32.dll")]
    private static partial int DeleteObject(nint item);

    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool BitBlt(nint to, int x, int y, int width, int height, nint from, int fromX, int fromY, uint operation);

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfo
    {
        public uint Size;
        public int Width;
        public int Height;
        public ushort Planes;
        public ushort BitCount;
        public uint Compression;
        public uint SizeImage;
        public int XPelsPerMeter;
        public int YPelsPerMeter;
        public uint ClrUsed;
        public uint ClrImportant;
        public uint Color;
    }
}
