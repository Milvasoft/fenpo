using System.Runtime.InteropServices;
using Fenpo.Core.Status;
using Fenpo.Protocol.V1;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Fenpo.App.Services;

/// <summary>
/// Tells the phones how busy the PC is while their user looks at it (protocol/README.md, How busy the PC is).
/// </summary>
/// <param name="channel">Channel to the phone.</param>
/// <param name="logger">Logger.</param>
public sealed partial class PcLoadService(PhoneChannel channel, ILogger<PcLoadService> logger) : IHostedService
{
    private static readonly TimeSpan _every = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan _wantedFor = TimeSpan.FromSeconds(40);

    private readonly PhoneChannel _channel = channel;
    private readonly ILogger<PcLoadService> _logger = logger;
    private readonly Lock _lock = new();

    // Phones that look, and until when they said so.
    private readonly Dictionary<string, DateTimeOffset> _until = [];
    private bool _sending;

    /// <inheritdoc/>
    public Task StartAsync(CancellationToken cancellationToken)
    {
        _channel.MessageReceived += (sender, message) =>
        {
            if (message.Envelope.BodyCase == Envelope.BodyOneofCase.PcLoadRequest)
            {
                OnRequest(message.Device.DeviceId, message.Envelope.PcLoadRequest.Stop);
            }
        };
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task StopAsync(CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            _until.Clear();
        }

        return Task.CompletedTask;
    }

    private void OnRequest(string phone, bool stop)
    {
        lock (_lock)
        {
            if (stop)
            {
                _until.Remove(phone);
                return;
            }

            _until[phone] = DateTimeOffset.UtcNow + _wantedFor;

            if (_sending)
            {
                return;
            }

            _sending = true;
        }

        _ = SendAsync();
    }

    private async Task SendAsync()
    {
        var meter = new ProcessorMeter();
        Processor(meter);

        while (true)
        {
            // The first answer comes soon, the others every two seconds.
            await Task.Delay(TimeSpan.FromMilliseconds(400));

            try
            {
                var load = Read(meter);

                foreach (var phone in Looking())
                {
                    await _channel.SendToAsync(phone, new Envelope { PcLoad = load.Clone() });
                }
            }
            catch (Exception exception)
            {
                _logger.LogWarning("Telling how busy the PC is failed: {Reason}", exception.Message);
            }

            await Task.Delay(_every - TimeSpan.FromMilliseconds(400));

            lock (_lock)
            {
                if (Looking().Count == 0)
                {
                    _sending = false;
                    return;
                }
            }
        }
    }

    private List<string> Looking()
    {
        lock (_lock)
        {
            foreach (var phone in _until.Where(p => DateTimeOffset.UtcNow >= p.Value || !_channel.IsPresent(p.Key)).Select(p => p.Key).ToList())
            {
                _until.Remove(phone);
            }

            return [.. _until.Keys];
        }
    }

    private static uint Processor(ProcessorMeter meter) => GetSystemTimes(out var idle, out var kernel, out var user) != 0 ? meter.Read(idle, kernel, user) : 0;

    private static unsafe PcLoad Read(ProcessorMeter meter)
    {
        var load = new PcLoad { ProcessorPercent = Processor(meter), UptimeSeconds = (ulong)(Environment.TickCount64 / 1000) };
        var memory = new MemoryStatus { Length = (uint)sizeof(MemoryStatus) };

        if (GlobalMemoryStatusEx(&memory) != 0)
        {
            load.MemoryTotal = memory.TotalPhysical;
            load.MemoryUsed = memory.TotalPhysical - memory.AvailablePhysical;
        }

        foreach (var drive in DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed))
        {
            try
            {
                load.Drives.Add(new PcDrive { Name = drive.Name.TrimEnd('\\'), Free = (ulong)drive.AvailableFreeSpace, Total = (ulong)drive.TotalSize });
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // Locked with BitLocker or just taken out.
            }
        }

        PowerStatus power;

        // 128: no battery; 255: not known.
        if (GetSystemPowerStatus(&power) != 0 && (power.BatteryFlag & 128) == 0 && power.BatteryPercent <= 100)
        {
            load.BatteryPercent = power.BatteryPercent;
            load.Charging = power.OnMains == 1;
        }

        return load;
    }

    [LibraryImport("kernel32.dll")]
    private static partial int GetSystemTimes(out ulong idle, out ulong kernel, out ulong user);

    [LibraryImport("kernel32.dll")]
    private static unsafe partial int GlobalMemoryStatusEx(MemoryStatus* status);

    [LibraryImport("kernel32.dll")]
    private static unsafe partial int GetSystemPowerStatus(PowerStatus* status);

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatus
    {
        public uint Length;
        public uint Load;
        public ulong TotalPhysical;
        public ulong AvailablePhysical;
        public ulong TotalPage;
        public ulong AvailablePage;
        public ulong TotalVirtual;
        public ulong AvailableVirtual;
        public ulong AvailableExtended;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PowerStatus
    {
        public byte OnMains;
        public byte BatteryFlag;
        public byte BatteryPercent;
        public byte Saver;
        public uint Lifetime;
        public uint FullLifetime;
    }
}
