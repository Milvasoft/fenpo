# Installs or removes Fenpo's system helper (DECISIONS #102): the Windows service that lets a phone its user allowed use the
# lock screen, Windows Hello and Windows' question for administrator rights. Services\DriverSetup.cs starts it as
# administrator, after the user said yes, from a folder only administrators can write to, and has checked this file there.
# Exit codes: 0 done, 2 the helper is not the expected file, 4 Windows did not take the service. What went wrong is in
# Setup.log next to it.
param(
    [Parameter(Mandatory = $true)][ValidateSet('install', 'remove')][string]$Task,
    [string]$File,
    [string]$Sha256,
    [ValidatePattern('^$|^[A-Za-z0-9.\-]+_[a-z0-9]+$')][string]$Family
)

$ErrorActionPreference = 'Stop'
$name = 'FenpoSystemWindows'
$program = Join-Path $PSScriptRoot 'Fenpo.SystemWindows.exe'
$log = Join-Path $PSScriptRoot 'Setup.log'

function Write-Note([string]$text) { Add-Content -LiteralPath $log -Value ("{0:s} {1}" -f (Get-Date), $text) -Encoding UTF8 }

function Remove-Helper {
    if (Get-Service $name -ErrorAction SilentlyContinue) {
        Stop-Service $name -Force -ErrorAction SilentlyContinue
        & "$env:SystemRoot\System32\sc.exe" delete $name | Out-Null

        for ($i = 0; $i -lt 50 -and (Get-Service $name -ErrorAction SilentlyContinue); $i++) { Start-Sleep -Milliseconds 100 }
    }

    for ($i = 0; $i -lt 50 -and (Test-Path -LiteralPath $program); $i++) {
        Remove-Item -LiteralPath $program -Force -ErrorAction SilentlyContinue
        if (Test-Path -LiteralPath $program) { Start-Sleep -Milliseconds 100 }
    }
}

try {
    if ($Task -eq 'remove') {
        Remove-Helper
        if ((Test-Path -LiteralPath $program) -or (Get-Service $name -ErrorAction SilentlyContinue)) { throw 'The helper is still there' }
        Write-Note 'System helper removed'
        exit 0
    }

    if (-not $Family) { throw 'No package family' }

    # A copy only administrators can change is checked and used, not the file in the user's folder.
    $new = "$program.new"
    Copy-Item -LiteralPath $File -Destination $new -Force

    if ((Get-FileHash -LiteralPath $new -Algorithm SHA256).Hash -ne $Sha256) {
        Remove-Item -LiteralPath $new -Force
        Write-Note 'The system helper is not the expected file'
        exit 2
    }

    Remove-Helper
    Move-Item -LiteralPath $new -Destination $program -Force
    New-Service -Name $name -BinaryPathName "`"$program`" service $Family" -DisplayName 'Fenpo system windows' -StartupType Automatic `
        -Description 'Lets phones that you allowed in Fenpo use the lock screen, Windows Hello and administrator prompts. Does nothing without Fenpo.' | Out-Null
    & "$env:SystemRoot\System32\sc.exe" failure $name reset= 86400 actions= restart/5000/restart/30000/restart/60000 | Out-Null
    Start-Service $name
    Write-Note "System helper installed for $Family"
    exit 0
}
catch {
    Write-Note "System helper: $($_.Exception.Message)"
    exit 4
}
