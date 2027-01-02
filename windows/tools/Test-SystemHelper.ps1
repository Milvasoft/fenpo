<#
.SYNOPSIS
    Installs the system helper (DECISIONS #102) for a package that stands in for Fenpo, uses it and removes it again.
.DESCRIPTION
    Runs in GitHub Actions. It installs a service and a package, trusts a certificate and LOCKS the PC, so it refuses to
    run anywhere else. Logs and pictures of the lock screen are left in -Out.
#>
param([Parameter(Mandatory = $true)][string]$Out)

$ErrorActionPreference = 'Stop'
if ($env:GITHUB_ACTIONS -ne 'true') { throw 'Only for GitHub Actions: it locks the PC and installs a service.' }

$windows = Split-Path $PSScriptRoot
$work = Join-Path $env:RUNNER_TEMP 'system-helper'
$package = Join-Path $work 'package'
$setup = Join-Path $env:ProgramFiles 'Fenpo\Setup'
New-Item -ItemType Directory -Force $package, $Out, $setup | Out-Null
$Out = (Resolve-Path $Out).Path

function Invoke-Native([scriptblock]$command) { & $command; if ($LASTEXITCODE -ne 0) { throw "$command ended with $LASTEXITCODE" } }

# The same script, started the same way as Services\DriverSetup.cs does.
function Invoke-Setup([string[]]$arguments) {
    Copy-Item (Join-Path $windows 'src\Fenpo.App\Assets\Setup\SystemWindows.ps1') $setup -Force
    & "$env:SystemRoot\System32\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -ExecutionPolicy Bypass -File "$setup\SystemWindows.ps1" @arguments | Out-Host
    $code = $LASTEXITCODE
    Copy-Item "$setup\Setup.log" $Out -Force
    return $code
}

function Wait-Result([string]$name) {
    $file = Join-Path $Out "$name.txt"
    for ($i = 0; $i -lt 90; $i++) {
        $text = if (Test-Path $file) { Get-Content $file -Raw } else { '' }
        if ($text -match '(PASSED|FAILED)\s*$') { break }
        Start-Sleep 1
    }
    Write-Host "--- $name`n$text"
    return $text -match 'PASSED\s*$'
}

Invoke-Native { dotnet publish "$windows\src\Fenpo.SystemWindows" -c Release -r win-x64 -o "$work\helper" -nologo -v q }
Invoke-Native { dotnet publish "$windows\tests\Fenpo.SystemWindows.Probe" -c Release -o $package -nologo -v q }
Copy-Item "$windows\tests\Fenpo.SystemWindows.Probe\AppxManifest.xml" $package
Copy-Item "$windows\src\Fenpo.App\Assets\StoreLogo.scale-100.png" "$package\Logo.png"

$tools = (Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin\10.*\x64\makeappx.exe" | Sort-Object FullName | Select-Object -Last 1).DirectoryName
$certificate = New-SelfSignedCertificate -Type Custom -Subject 'CN=Fenpo Probe' -KeyUsage DigitalSignature -CertStoreLocation Cert:\CurrentUser\My `
    -TextExtension @('2.5.29.37={text}1.3.6.1.5.5.7.3.3', '2.5.29.19={text}')
Export-Certificate -Cert $certificate -FilePath "$work\probe.cer" | Out-Null
Import-Certificate -FilePath "$work\probe.cer" -CertStoreLocation Cert:\LocalMachine\TrustedPeople | Out-Null
Invoke-Native { & "$tools\makeappx.exe" pack /o /d $package /p "$work\probe.msix" | Out-Null }
Invoke-Native { & "$tools\signtool.exe" sign /q /fd SHA256 /sha1 $certificate.Thumbprint "$work\probe.msix" }
Add-AppxPackage "$work\probe.msix"
$family = (Get-AppxPackage Milvasoft.FenpoProbe).PackageFamilyName
$helper = "$work\helper\Fenpo.SystemWindows.exe"
$failed = @()

# A file that was exchanged on the way is not installed.
if ((Invoke-Setup @('-Task', 'install', '-File', $helper, '-Sha256', ('0' * 64), '-Family', $family)) -ne 2) { $failed += 'wrong file' }
if (Get-Service FenpoSystemWindows -ErrorAction SilentlyContinue) { $failed += 'wrong file became a service' }

$hash = (Get-FileHash $helper -Algorithm SHA256).Hash
if ((Invoke-Setup @('-Task', 'install', '-File', $helper, '-Sha256', $hash, '-Family', $family)) -ne 0) { throw 'Not installed' }
Get-CimInstance Win32_Service -Filter "Name='FenpoSystemWindows'" | Format-List Name, State, StartMode, StartName, PathName | Out-Host

# Windows Server asks for Ctrl+Alt+Del before the password box; Windows on a PC does not.
Set-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System' DisableCAD 1 -Type DWord

# The same program outside its package: refused.
Start-Process "$package\Fenpo.exe" -ArgumentList 'refused', "`"$Out`""
if (-not (Wait-Result 'refused')) { $failed += 'refused' }

$before = @(Get-Process Fenpo.SystemWindows).Count
Invoke-CommandInDesktopPackage -PackageFamilyName $family -AppId App -Command "$((Get-AppxPackage Milvasoft.FenpoProbe).InstallLocation)\Fenpo.exe" -Args "use `"$Out`""
if (-not (Wait-Result 'use')) { $failed += 'use' }
Start-Sleep 2
$after = @(Get-Process Fenpo.SystemWindows).Count
Write-Host "processes of the helper before $before, after $after"
if ($after -ne 1) { $failed += 'an agent outlived its connection' }

# Installing over it works, and so does removing.
if ((Invoke-Setup @('-Task', 'install', '-File', $helper, '-Sha256', $hash, '-Family', $family)) -ne 0) { $failed += 'update' }
if ((Get-Service FenpoSystemWindows).Status -ne 'Running') { $failed += 'update does not run' }
if ((Invoke-Setup @('-Task', 'remove')) -ne 0) { $failed += 'remove' }
if (Test-Path "$setup\Fenpo.SystemWindows.exe") { $failed += 'the file stayed' }

# Without its Fenpo the service goes by itself when Windows starts it.
Invoke-Setup @('-Task', 'install', '-File', $helper, '-Sha256', $hash, '-Family', 'Milvasoft.Gone_0000000000000') | Out-Null
for ($i = 0; $i -lt 20 -and (Get-Service FenpoSystemWindows -ErrorAction SilentlyContinue); $i++) { Start-Sleep -Milliseconds 500 }
if (Get-Service FenpoSystemWindows -ErrorAction SilentlyContinue) { $failed += 'stayed without Fenpo' }

Remove-AppxPackage (Get-AppxPackage Milvasoft.FenpoProbe).PackageFullName
foreach ($bmp in Get-ChildItem $Out -Filter *.bmp) {
    Add-Type -AssemblyName System.Drawing
    $image = [System.Drawing.Image]::FromFile($bmp.FullName)
    $image.Save([IO.Path]::ChangeExtension($bmp.FullName, 'png'), [System.Drawing.Imaging.ImageFormat]::Png)
    $image.Dispose()
    Remove-Item $bmp.FullName
}

if ($failed) { throw "Failed: $($failed -join ', ')" }
Write-Host 'The system helper works'
exit 0
