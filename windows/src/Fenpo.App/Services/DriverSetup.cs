using System.ComponentModel;
using System.Diagnostics;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Microsoft.Extensions.Logging;
using Windows.Storage;

namespace Fenpo.App.Services;

/// <summary>
/// How setting a driver up ended.
/// </summary>
public enum SetupResult
{
    /// <summary>It is there.</summary>
    Done,

    /// <summary>It is there once Windows was restarted.</summary>
    AfterRestart,

    /// <summary>The user said no when Windows asked.</summary>
    NotApproved,

    /// <summary>It could not be downloaded.</summary>
    NoDownload,

    /// <summary>What was downloaded is not the file Fenpo knows.</summary>
    WrongFile,

    /// <summary>Another program installed it, so Fenpo leaves it alone.</summary>
    Taken,

    /// <summary>Windows did not take it.</summary>
    Failed,
}

/// <summary>
/// A driver of someone else that Fenpo can fetch from its publisher when the user asks for it.
/// </summary>
/// <param name="Task">What Drivers.ps1 calls it.</param>
/// <param name="Name">Its name.</param>
/// <param name="Publisher">Who signed it.</param>
/// <param name="Address">Where it comes from.</param>
/// <param name="Size">How many bytes it has.</param>
/// <param name="Sha256">Its hash; anything else is thrown away.</param>
public sealed record DriverPackage(string Task, string Name, string Publisher, Uri Address, long Size, string Sha256)
{
    /// <summary>Gets the driver of the phone's game controller.</summary>
    public static DriverPackage Controller { get; } = new(
        "controller",
        "ViGEmBus 1.22.0",
        "Nefarius Software Solutions",
        new Uri("https://github.com/nefarius/ViGEmBus/releases/download/v1.22.0/ViGEmBus_1.22.0_x64_x86_arm64.exe"),
        6_278_576,
        "89220A7865076B342892F98865F3499FB7C4CFD673159E89D352C360FD014C6A");

    /// <summary>Gets the driver of the screen that is added for the phone.</summary>
    public static DriverPackage Screen { get; } = RuntimeInformation.OSArchitecture == Architecture.Arm64
        ? new(
            "screen",
            "Virtual Display Driver 25.7.23",
            "SignPath Foundation",
            new Uri("https://github.com/VirtualDrivers/Virtual-Display-Driver/releases/download/25.7.23/VirtualDisplayDriver-ARM64.Driver.Only.zip"),
            129_547,
            "DCD487161469C726BAB60F174A7E7F70EE02AFD437CAD0D5C0E6755953DE5A25")
        : new(
            "screen",
            "Virtual Display Driver 25.7.23",
            "SignPath Foundation",
            new Uri("https://github.com/VirtualDrivers/Virtual-Display-Driver/releases/download/25.7.23/VirtualDisplayDriver-x86.Driver.Only.zip"),
            132_118,
            "E24210692B442B39AF763536330CE78B423F19342B7A7792C26DE3944E418B3A");
}

/// <summary>
/// Sets up the drivers Fenpo can use but does not bring along (DECISIONS #81, #83): downloads them from their publisher when
/// the user asks for it, checks them, and lets Windows ask for administrator rights.
/// </summary>
/// <param name="logger">Logger.</param>
public sealed class DriverSetup(ILogger<DriverSetup> logger)
{
    private readonly ILogger<DriverSetup> _logger = logger;
    private readonly SemaphoreSlim _one = new(1, 1);

    /// <summary>
    /// Downloads and installs a driver.
    /// </summary>
    /// <param name="driver">The driver.</param>
    /// <returns>How it ended.</returns>
    public async Task<SetupResult> InstallAsync(DriverPackage driver)
    {
        await _one.WaitAsync();
        var file = Path.Combine(ApplicationData.Current.TemporaryFolder.Path, $"{Guid.NewGuid():N}.driver");

        try
        {
            try
            {
                await DownloadAsync(driver, file);
            }
            catch (Exception exception) when (exception is HttpRequestException or IOException or OperationCanceledException)
            {
                _logger.LogWarning("{Driver} could not be downloaded: {Reason}", driver.Name, exception.Message);
                return SetupResult.NoDownload;
            }

            // Drivers.ps1 checks its own copy again: this file lies where other programs of the user can change it.
            await using (var written = File.OpenRead(file))
            {
                if (written.Length != driver.Size || Convert.ToHexString(await SHA256.HashDataAsync(written)) != driver.Sha256)
                {
                    _logger.LogWarning("{Driver} is not the file Fenpo knows; thrown away", driver.Name);
                    return SetupResult.WrongFile;
                }
            }

            return await RunAsync(driver.Task, $" -File '{Quoted(file)}' -Sha256 '{driver.Sha256}'");
        }
        finally
        {
            File.Delete(file);
            _one.Release();
        }
    }

    /// <summary>
    /// Takes the added screen's driver off the PC.
    /// </summary>
    /// <returns>How it ended.</returns>
    public async Task<SetupResult> RemoveScreenAsync()
    {
        await _one.WaitAsync();

        try
        {
            return await RunAsync("remove-screen", string.Empty);
        }
        finally
        {
            _one.Release();
        }
    }

    /// <summary>
    /// Installs or updates the system helper (DECISIONS #102), which comes with Fenpo.
    /// </summary>
    /// <param name="family">Package family of this Fenpo, the only program the helper lets in.</param>
    /// <returns>How it ended.</returns>
    public async Task<SetupResult> InstallSystemHelperAsync(string family)
    {
        await _one.WaitAsync();
        var packaged = Path.Combine(AppContext.BaseDirectory, SystemWindowsService.ProgramName);
        var file = Path.Combine(ApplicationData.Current.TemporaryFolder.Path, $"{Guid.NewGuid():N}.helper");

        try
        {
            File.Copy(packaged, file);
            var hash = Convert.ToHexString(SHA256.HashData(await File.ReadAllBytesAsync(packaged)));
            return await RunAsync("install", $" -File '{Quoted(file)}' -Sha256 '{hash}' -Family '{Quoted(family)}'", "SystemWindows.ps1");
        }
        finally
        {
            File.Delete(file);
            _one.Release();
        }
    }

    /// <summary>
    /// Takes the system helper off the PC.
    /// </summary>
    /// <returns>How it ended.</returns>
    public async Task<SetupResult> RemoveSystemHelperAsync()
    {
        await _one.WaitAsync();

        try
        {
            return await RunAsync("remove", string.Empty, "SystemWindows.ps1");
        }
        finally
        {
            _one.Release();
        }
    }

    /// <summary>
    /// Gets the folder of what Fenpo set up, which only administrators can change.
    /// </summary>
    public static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Fenpo", "Setup");

    private static string Quoted(string path) => path.Replace("'", "''", StringComparison.Ordinal);

    private static async Task DownloadAsync(DriverPackage driver, string file)
    {
        using var client = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Fenpo");
        using var response = await client.GetAsync(driver.Address, HttpCompletionOption.ResponseHeadersRead);
        response.EnsureSuccessStatusCode();

        // Never more than the file has.
        await using var from = await response.Content.ReadAsStreamAsync();
        await using var to = File.Create(file);
        var buffer = new byte[81920];
        long total = 0;

        while (await from.ReadAsync(buffer) is > 0 and var read)
        {
            total += read;

            if (total > driver.Size)
            {
                throw new IOException("More came than the file has.");
            }

            await to.WriteAsync(buffer.AsMemory(0, read));
        }
    }

    // An installed package lies where the elevated command may not read, so the script goes through Fenpo's temporary
    // folder; the elevated command runs its own copy, and only when it is the one of this Fenpo (as with Fenpo Kamera).
    private async Task<SetupResult> RunAsync(string task, string arguments, string name = "Drivers.ps1")
    {
        var packaged = Path.Combine(AppContext.BaseDirectory, "Assets", "Setup", name);
        var script = Path.Combine(ApplicationData.Current.TemporaryFolder.Path, $"{Guid.NewGuid():N}.ps1");
        var hash = Convert.ToHexString(SHA256.HashData(await File.ReadAllBytesAsync(packaged)));
        File.Copy(packaged, script);
        var folder = Quoted(Folder);
        var command = $"$ErrorActionPreference='Stop'; $f='{folder}'; [void](New-Item -ItemType Directory -Force -Path $f); $s=Join-Path $f '{name}'; "
            + $"Copy-Item -LiteralPath '{Quoted(script)}' -Destination $s -Force; if ((Get-FileHash -LiteralPath $s -Algorithm SHA256).Hash -ne '{hash}') {{ Remove-Item -LiteralPath $s -Force; exit 2 }}; "
            + $"& $s -Task {task}{arguments}; exit $LASTEXITCODE";

        try
        {
            var shell = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");

            // Not on the window's thread, which would stand still while Windows asks.
            using var process = await Task.Run(() => Process.Start(new ProcessStartInfo(shell, $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -Command \"{command}\"") { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden }));

            if (process is null)
            {
                return SetupResult.Failed;
            }

            await process.WaitForExitAsync();
            _logger.LogInformation("Setting up {Task} ended with {ExitCode}", task, process.ExitCode);
            return process.ExitCode switch
            {
                0 => SetupResult.Done,
                3010 => SetupResult.AfterRestart,
                2 or 3 => SetupResult.WrongFile,
                5 => SetupResult.Taken,
                _ => SetupResult.Failed,
            };
        }
        catch (Win32Exception exception) when (exception.NativeErrorCode == 1223)
        {
            _logger.LogInformation("Setting up {Task} was not approved", task);
            return SetupResult.NotApproved;
        }
        finally
        {
            File.Delete(script);
        }
    }
}
