using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.Advertisement;
using Windows.Devices.Enumeration;

// S9: can Fenpo pair a phone in its own window, without Windows Settings?
//   --probe    what the adapter can do; reads this PC only
//   --solicit  tries to advertise the PC as an accessory that asks for ANCS, for three seconds
//   (nothing)  lists phones that can be paired and pairs the chosen one
Guid ancs = new("7905F431-B5CE-4E99-A40F-4B1E122D00D0");

if (args.Contains("--probe"))
{
    await ProbeAsync();
}
else if (args.Contains("--solicit"))
{
    await SolicitAsync();
}
else
{
    await PairAsync();
}

static async Task ProbeAsync()
{
    if (await BluetoothAdapter.GetDefaultAsync() is not { } adapter)
    {
        Console.WriteLine("No Bluetooth adapter");
        return;
    }

    Console.WriteLine($"Classic {adapter.IsClassicSupported}, LE {adapter.IsLowEnergySupported}, peripheral {adapter.IsPeripheralRoleSupported}, central {adapter.IsCentralRoleSupported}");
    Console.WriteLine($"Secure connections: classic {adapter.AreClassicSecureConnectionsSupported}, LE {adapter.AreLowEnergySecureConnectionsSupported}; extended advertising {adapter.IsExtendedAdvertisingSupported}");
    Console.WriteLine($"Radio {(await adapter.GetRadioAsync())?.State}");
}

async Task SolicitAsync()
{
    // Section 0x15: list of 128-bit service solicitation UUIDs, little endian.
    var bytes = ancs.ToByteArray(bigEndian: true);
    Array.Reverse(bytes);
    BluetoothLEAdvertisement advertisement = new();

    try
    {
        advertisement.DataSections.Add(new BluetoothLEAdvertisementDataSection(0x15, bytes.AsBuffer()));
        BluetoothLEAdvertisementPublisher publisher = new(advertisement);
        publisher.StatusChanged += (_, e) => Console.WriteLine($"Status {e.Status}, error {e.Error}");
        publisher.Start();
        await Task.Delay(TimeSpan.FromSeconds(3));
        publisher.Stop();
        Console.WriteLine("Windows took the solicitation. Does the iPhone list this PC now?");
    }
    catch (Exception exception)
    {
        Console.WriteLine($"Refused: {exception.GetType().Name} 0x{exception.HResult:X8} {exception.Message.Trim()}");
    }
}

static async Task PairAsync()
{
    List<DeviceInformation> found = [];
    var classic = DeviceInformation.CreateWatcher(BluetoothDevice.GetDeviceSelectorFromPairingState(false), null, DeviceInformationKind.AssociationEndpoint);
    var le = DeviceInformation.CreateWatcher(BluetoothLEDevice.GetDeviceSelectorFromPairingState(false), null, DeviceInformationKind.AssociationEndpoint);

    foreach (var (watcher, kind) in new[] { (classic, "classic"), (le, "LE") })
    {
        watcher.Added += (_, device) =>
        {
            lock (found)
            {
                if (device.Name.Length > 0)
                {
                    found.Add(device);
                    Console.WriteLine($"[{found.Count}] {kind,-7} {device.Name}  can pair: {device.Pairing.CanPair}");
                }
            }
        };
        watcher.Updated += (_, _) => { };
        watcher.Start();
    }

    Console.WriteLine("Open Settings > Bluetooth on the phone. Number to pair, q to quit.");

    while (Console.ReadLine() is { } line && line != "q")
    {
        if (!int.TryParse(line, out var number) || number < 1 || number > found.Count)
        {
            continue;
        }

        var pairing = found[number - 1].Pairing.Custom;
        pairing.PairingRequested += (_, e) =>
        {
            using var deferral = e.GetDeferral();
            Console.Write($"{e.PairingKind} {e.Pin}. Same number on the phone? y/n ");

            if (Console.ReadLine() == "y")
            {
                e.Accept();
            }
        };

        var started = DateTimeOffset.Now;
        var result = await pairing.PairAsync(DevicePairingKinds.ConfirmOnly | DevicePairingKinds.ConfirmPinMatch, DevicePairingProtectionLevel.EncryptionAndAuthentication);
        Console.WriteLine($"{result.Status}, protection {result.ProtectionLevelUsed}, {(DateTimeOffset.Now - started).TotalSeconds:0.0} s");

        // ANCS and MAP need both records; Windows Settings creates them in one go (S1).
        await Task.Delay(TimeSpan.FromSeconds(10));
        Console.WriteLine($"Paired records: classic {await CountAsync(BluetoothDevice.GetDeviceSelectorFromPairingState(true))}, LE {await CountAsync(BluetoothLEDevice.GetDeviceSelectorFromPairingState(true))}");
    }

    classic.Stop();
    le.Stop();
}

static async Task<int> CountAsync(string selector) => (await DeviceInformation.FindAllAsync(selector)).Count;
