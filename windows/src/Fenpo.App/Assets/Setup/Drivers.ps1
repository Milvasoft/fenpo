# Installs or removes the drivers Fenpo can use (DECISIONS #81, #83). Services\DriverSetup.cs starts it as administrator,
# after the user said yes, from a folder only administrators can write to, and has checked this file there.
# Exit codes: 0 done, 2 the download is not the expected file, 3 its signature is not valid, 4 Windows did not take the
# driver, 5 another program already uses it, 3010 done, but only after a restart. What went wrong is in Setup.log next to it.
param(
    [Parameter(Mandatory = $true)][ValidateSet('controller', 'screen', 'remove-screen')][string]$Task,
    [string]$File,
    [string]$Sha256
)

$ErrorActionPreference = 'Stop'
$home_ = $PSScriptRoot
$log = Join-Path $home_ 'Setup.log'
$hardwareId = 'Root\MttVDD'
$settingsFolder = 'C:\VirtualDisplayDriver'
$mark = Join-Path $settingsFolder 'made-by-fenpo.txt'

# Its presence tells Fenpo that the screen is its own: one that another program installed is left alone.
$own = Join-Path $home_ 'Screen.installed'

function Write-Note([string]$text) { Add-Content -LiteralPath $log -Value ("{0:s} {1}" -f (Get-Date), $text) -Encoding UTF8 }

function Stop-Setup([int]$code, [string]$text) {
    Write-Note $text
    exit $code
}

# A copy only administrators can change is checked and used, not the file in the user's folder.
function Get-Checked([string]$name) {
    $copy = Join-Path $home_ $name
    Copy-Item -LiteralPath $File -Destination $copy -Force

    if ((Get-FileHash -LiteralPath $copy -Algorithm SHA256).Hash -ne $Sha256) {
        Remove-Item -LiteralPath $copy -Force
        Stop-Setup 2 "$name is not the expected file"
    }

    return $copy
}

function Test-Signer([string]$path, [string]$publisher) {
    $signature = Get-AuthenticodeSignature -LiteralPath $path

    if ($signature.Status -ne 'Valid' -or $signature.SignerCertificate.Subject -notmatch [regex]::Escape($publisher)) {
        Stop-Setup 3 "$path is signed by '$($signature.SignerCertificate.Subject)': $($signature.Status)"
    }
}

function Get-Screen { Get-PnpDevice -Class Display -ErrorAction SilentlyContinue | Where-Object { $_.HardwareID -contains $hardwareId } }

$native = @'
using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;

public static class RootDevice
{
    [StructLayout(LayoutKind.Sequential)]
    private struct DeviceData { public int Size; public Guid Class; public uint Instance; public IntPtr Reserved; }

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern IntPtr SetupDiCreateDeviceInfoList(ref Guid kind, IntPtr parent);

    [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool SetupDiCreateDeviceInfoW(IntPtr set, string name, ref Guid kind, string description, IntPtr parent, uint flags, ref DeviceData data);

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern bool SetupDiSetDeviceRegistryPropertyW(IntPtr set, ref DeviceData data, uint property, byte[] value, int length);

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern bool SetupDiCallClassInstaller(uint function, IntPtr set, ref DeviceData data);

    [DllImport("setupapi.dll")]
    private static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);

    [DllImport("newdev.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool UpdateDriverForPlugAndPlayDevicesW(IntPtr parent, string hardwareId, string inf, uint flags, out bool restart);

    // Makes the device the driver belongs to and gives it the driver; takes the device away again when Windows refuses.
    public static bool Add(string inf, string hardwareId)
    {
        Guid display = new Guid("4d36e968-e325-11ce-bfc1-08002be10318");
        IntPtr set = SetupDiCreateDeviceInfoList(ref display, IntPtr.Zero);
        if (set == new IntPtr(-1)) throw new Win32Exception();

        try
        {
            DeviceData data = new DeviceData();
            data.Size = Marshal.SizeOf(typeof(DeviceData));
            if (!SetupDiCreateDeviceInfoW(set, "Display", ref display, null, IntPtr.Zero, 1, ref data)) throw new Win32Exception();
            byte[] id = Encoding.Unicode.GetBytes(hardwareId + "\0\0");
            if (!SetupDiSetDeviceRegistryPropertyW(set, ref data, 1, id, id.Length)) throw new Win32Exception();
            if (!SetupDiCallClassInstaller(0x19, set, ref data)) throw new Win32Exception();

            bool restart;
            if (UpdateDriverForPlugAndPlayDevicesW(IntPtr.Zero, hardwareId, inf, 1, out restart)) return restart;

            int error = Marshal.GetLastWin32Error();
            SetupDiCallClassInstaller(5, set, ref data);
            throw new Win32Exception(error);
        }
        finally
        {
            SetupDiDestroyDeviceInfoList(set);
        }
    }
}
'@

# The driver's own sizes are those of monitors. A phone's screen is longer: these leave no black edges on it.
function Add-Sizes([string]$path) {
    $settings = New-Object System.Xml.XmlDocument
    $settings.PreserveWhitespace = $true
    $settings.Load($path)
    $list = $settings.SelectSingleNode('/vdd_settings/resolutions')

    if ($null -eq $list) { return }

    foreach ($size in '1600x720', '1600x738', '1600x800', '1600x900', '1600x1000', '1600x1200', '1200x1600', '1000x1600', '900x1600', '800x1600', '738x1600', '720x1600') {
        $width, $height = $size -split 'x'

        if ($list.SelectSingleNode("resolution[width='$width' and height='$height']")) { continue }

        $entry = $settings.CreateElement('resolution')

        foreach ($part in @(@('width', $width), @('height', $height), @('refresh_rate', '60'))) {
            $element = $settings.CreateElement($part[0])
            $element.InnerText = $part[1]
            [void]$entry.AppendChild($element)
        }

        [void]$list.AppendChild($entry)
    }

    $settings.Save($path)
}

try {
    switch ($Task) {
        'controller' {
            $setup = Get-Checked 'ViGEmBus.exe'
            Test-Signer $setup 'Nefarius Software Solutions'
            $run = Start-Process -FilePath $setup -ArgumentList '/exenoui', '/qn', '/norestart' -Wait -PassThru
            Remove-Item -LiteralPath $setup -Force -ErrorAction SilentlyContinue

            if ($run.ExitCode -in 1641, 3010) { exit 3010 }
            if ($run.ExitCode -ne 0) { Stop-Setup 4 "ViGEmBus ended with $($run.ExitCode)" }
        }

        'screen' {
            if (Get-Screen) {
                if (Test-Path -LiteralPath $own) { exit 0 }
                Stop-Setup 5 'The driver is there and not from Fenpo'
            }

            $zip = Get-Checked 'Screen.zip'
            $folder = Join-Path $home_ 'Screen'
            if (Test-Path -LiteralPath $folder) { Remove-Item -LiteralPath $folder -Recurse -Force }
            Expand-Archive -LiteralPath $zip -DestinationPath $folder -Force
            Remove-Item -LiteralPath $zip -Force
            $package = Join-Path $folder 'VirtualDisplayDriver'
            Test-Signer (Join-Path $package 'mttvdd.cat') 'SignPath Foundation'

            # Someone else's settings stay as they are.
            if (-not (Test-Path -LiteralPath $settingsFolder)) {
                [void](New-Item -ItemType Directory -Path $settingsFolder)
                Copy-Item -LiteralPath (Join-Path $package 'vdd_settings.xml') -Destination $settingsFolder
                Add-Sizes (Join-Path $settingsFolder 'vdd_settings.xml')
                Set-Content -LiteralPath $mark -Value 'Fenpo made this folder and removes it together with the driver.' -Encoding UTF8
            }

            Add-Type -TypeDefinition $native

            # Windows asks the user whether to trust the publisher; Fenpo does not answer that for them.
            $restart = [RootDevice]::Add((Join-Path $package 'MttVDD.inf'), $hardwareId)
            Set-Content -LiteralPath $own -Value 'The Virtual Display Driver on this PC was installed by Fenpo.' -Encoding UTF8
            if ($restart) { exit 3010 }
        }

        'remove-screen' {
            if (-not (Test-Path -LiteralPath $own)) { Stop-Setup 5 'The driver is not from Fenpo' }

            $drivers = @()

            foreach ($device in @(Get-Screen)) {
                $drivers += (Get-PnpDeviceProperty -InstanceId $device.InstanceId -KeyName 'DEVPKEY_Device_DriverInfPath' -ErrorAction SilentlyContinue).Data
                & "$env:SystemRoot\System32\pnputil.exe" /remove-device $device.InstanceId | Out-Null
                if ($LASTEXITCODE -notin 0, 3010) { Stop-Setup 4 "pnputil could not remove $($device.InstanceId): $LASTEXITCODE" }
            }

            foreach ($driver in $drivers | Where-Object { $_ -like 'oem*.inf' } | Select-Object -Unique) {
                & "$env:SystemRoot\System32\pnputil.exe" /delete-driver $driver /uninstall | Out-Null
            }

            Remove-Item -LiteralPath $own -Force

            if (Test-Path -LiteralPath $mark) {
                foreach ($name in 'vdd_settings.xml', 'made-by-fenpo.txt') { Remove-Item -LiteralPath (Join-Path $settingsFolder $name) -Force -ErrorAction SilentlyContinue }
                Remove-Item -LiteralPath $settingsFolder -ErrorAction SilentlyContinue -Confirm:$false
            }
        }
    }

    exit 0
}
catch {
    Stop-Setup 4 $_.Exception.Message
}
