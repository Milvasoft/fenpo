using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;
using Fenpo.App.Helpers;

// Measures how a screen of this PC is captured and encoded: pictures a second, processor time, latency, size.
// A small window in the corner keeps changing meanwhile. Usage: ScreenEncoderBench [seconds] [width] [height]
var seconds = args.Length > 0 && args[0] != "move" ? int.Parse(args[0]) : 5;
var width = args.Length > 1 ? uint.Parse(args[1]) : 1920;
var height = args.Length > 2 ? uint.Parse(args[2]) : 1080;

if (args is ["move"])
{
    // A process of its own, so that drawing it does not count.
    var ui = new Thread(() => Application.Run(new Moving()));
    ui.SetApartmentState(ApartmentState.STA);
    ui.Start();
    ui.Join();
    return;
}

using var moving = Process.Start(Environment.ProcessPath!, "move");
Thread.Sleep(1500);
var monitor = Native.MonitorFromPoint(default, 1);
Run("baseline", gpu: false, 30, 8000, pace: true);
Run("processor", gpu: false, 30, 8000, pace: false);
Run("processor", gpu: false, 60, 15000, pace: false);
Run("GPU", gpu: true, 30, 8000, pace: false);
Run("GPU", gpu: true, 60, 15000, pace: false);
Run("GPU", gpu: true, 120, 25000, pace: false);
moving.Kill();

void Run(string what, bool gpu, uint fps, uint kbps, bool pace)
{
    try
    {
        using var screen = new ScreenPictures(monitor, width, height);
        using ScreenEncoder encoder = gpu ? GpuEncoder.Open(screen.Device, width, height, fps, kbps) : new H264Encoder(width, height, fps, kbps);
        using var timer = new HighTimer();
        using var file = Environment.GetEnvironmentVariable("SAVE_TO") is { } folder ? File.Create(Path.Combine(folder, $"{what}-{fps}.h264")) : null;
        var clock = Stopwatch.StartNew();
        var between = TimeSpan.FromSeconds(1d / fps);
        var next = TimeSpan.Zero;
        var last = TimeSpan.FromSeconds(-1);
        var times = new List<double>();
        long bytes = 0;
        var cpu = Process.GetCurrentProcess().TotalProcessorTime;

        while (clock.Elapsed.TotalSeconds < seconds)
        {
            TimeSpan from;

            if (pace)
            {
                // As it was: takes the picture, then waits for its turn.
                if (!screen.Wait(TimeSpan.FromMilliseconds(100))) continue;
                from = clock.Elapsed;
                _ = screen.Last;
                if (between - (clock.Elapsed - last) is { Ticks: > 0 } early) Task.Delay(early).Wait();
                last = clock.Elapsed;
            }
            else
            {
                if (next - clock.Elapsed is { Ticks: > 0 } early) timer.Wait(early);
                if (!screen.Wait(TimeSpan.FromMilliseconds(100))) continue;
                from = clock.Elapsed;
                next = next + between > from ? next + between : from;
            }

            // Half way through the bitrate falls to a quarter, as on a slow network.
            if (times.Count == fps * seconds / 2) encoder.SetBitrate(kbps / 4);
            var picture = encoder.Encode(screen, clock.Elapsed, times.Count is 0 or 60);
            file?.Write(picture);
            bytes += picture.Length;
            times.Add((clock.Elapsed - from).TotalMilliseconds);
        }

        var used = (Process.GetCurrentProcess().TotalProcessorTime - cpu).TotalSeconds / clock.Elapsed.TotalSeconds;
        times.Sort();
        Console.WriteLine($"{what,-10} {fps,3} wanted: {times.Count / clock.Elapsed.TotalSeconds,6:F1} fps, picture to bytes {times[times.Count / 2],5:F1} ms median {times[times.Count * 95 / 100],5:F1} ms p95, processor {used * 100,5:F1} % of a core, {bytes * 8 / clock.Elapsed.TotalSeconds / 1000,6:F0} kbps  [{encoder.Name}]");
    }
    catch (Exception exception)
    {
        Console.WriteLine($"{what,-10} {fps,3} failed: {exception.Message} 0x{exception.HResult:X8}");
    }
}

internal sealed class Moving : Form
{
    private int _step;

    public Moving()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        DoubleBuffered = true;
        StartPosition = FormStartPosition.Manual;
        Bounds = new Rectangle(0, 0, 640, 360);
        Paint += (_, e) =>
        {
            _step += 3;
            for (var i = 0; i < 24; i++)
            {
                using var brush = new SolidBrush(Color.FromArgb((i * 40 + _step) % 256, (i * 90) % 256, (255 - i * 10)));
                e.Graphics.FillEllipse(brush, (i * 71 + _step) % 700 - 60, (i * 37 + _step / 2) % 400 - 40, 80, 80);
            }
            BeginInvoke(Invalidate);
        };
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var p = base.CreateParams;
            p.ExStyle |= 0x08000000 | 0x80; // WS_EX_NOACTIVATE, WS_EX_TOOLWINDOW
            return p;
        }
    }
}

internal static partial class Native
{
    [System.Runtime.InteropServices.LibraryImport("user32.dll")] internal static partial nint MonitorFromPoint(long point, uint flags);
}
