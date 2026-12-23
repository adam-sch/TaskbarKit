<#
.SYNOPSIS
Installs TaskbarKit for the current Windows account, or updates it.

.DESCRIPTION
Downloads the latest release from GitHub into
%LOCALAPPDATA%\Programs\TaskbarKit, installs the .NET 10 desktop runtime with
winget if it is missing, adds a Start menu shortcut, starts TaskbarKit with
Windows, and starts it now. Settings already there are kept.

After that the app keeps itself up to date from GitHub releases.

Run it from PowerShell:

    irm https://raw.githubusercontent.com/adam-sch/TaskbarKit/main/install.ps1 | iex

.PARAMETER Uninstall
Closes TaskbarKit and removes it, its settings, the shortcut and the start-up entry.
#>
[CmdletBinding()]
param([switch]$Uninstall)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
[Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12

$repo     = 'adam-sch/TaskbarKit'
$dir      = Join-Path $env:LOCALAPPDATA 'Programs\TaskbarKit'
$exe      = Join-Path $dir 'TaskbarKit.exe'
$shortcut = Join-Path ([Environment]::GetFolderPath('Programs')) 'TaskbarKit.lnk'
$runKey   = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'

function Stop-TaskbarKit {
    if (Test-Path -LiteralPath $exe) {
        # Piping makes PowerShell wait for the app, which is a windowed program.
        & $exe --quit | Out-Null
    }
}

if ($Uninstall) {
    Stop-TaskbarKit
    Remove-ItemProperty -Path $runKey -Name 'TaskbarKit' -ErrorAction SilentlyContinue
    Remove-Item -LiteralPath $shortcut -ErrorAction SilentlyContinue
    Remove-Item -LiteralPath $dir -Recurse -Force -ErrorAction SilentlyContinue
    Write-Host 'TaskbarKit was removed.'
    return
}

# The app runs on the shared .NET 10 desktop runtime.
# On an ARM PC, Windows runs the x64 app with an x64 runtime in a folder of its own.
$arm = 'ARM64' -in $env:PROCESSOR_ARCHITECTURE, $env:PROCESSOR_ARCHITEW6432
$runtimes = Join-Path $env:ProgramFiles $(if ($arm) { 'dotnet\x64\shared\Microsoft.WindowsDesktop.App' } else { 'dotnet\shared\Microsoft.WindowsDesktop.App' })
if (-not (Test-Path (Join-Path $runtimes '10.*'))) {
    if (-not (Get-Command winget -ErrorAction SilentlyContinue)) {
        throw 'TaskbarKit needs the .NET 10 Desktop Runtime (x64). Install it from https://dotnet.microsoft.com/download/dotnet/10.0 and run this again.'
    }
    Write-Host 'Installing the .NET 10 Desktop Runtime. Windows may ask for permission.'
    winget install --id Microsoft.DotNet.DesktopRuntime.10 --architecture x64 --exact --silent --accept-package-agreements --accept-source-agreements
    if (-not (Test-Path (Join-Path $runtimes '10.*'))) {
        throw 'The .NET 10 Desktop Runtime did not install. Install it from https://dotnet.microsoft.com/download/dotnet/10.0 and run this again.'
    }
}

$release = Invoke-RestMethod -Uri "https://api.github.com/repos/$repo/releases/latest" -Headers @{ 'User-Agent' = 'TaskbarKit-installer' }
$asset = $release.assets | Where-Object { $_.name -eq 'TaskbarKit.exe' } | Select-Object -First 1
$sums  = $release.assets | Where-Object { $_.name -eq 'TaskbarKit.exe.sha256' } | Select-Object -First 1
if (-not $asset -or -not $sums) { throw "Release $($release.tag_name) is missing TaskbarKit.exe or its checksum." }

New-Item -ItemType Directory -Force -Path $dir | Out-Null
$download = Join-Path $dir 'TaskbarKit.download.tmp'
Invoke-WebRequest -Uri $asset.browser_download_url -OutFile $download -UseBasicParsing
# GitHub serves the checksum file as application/octet-stream, so Content
# comes back as bytes, not text.
$sumsText = (Invoke-WebRequest -Uri $sums.browser_download_url -UseBasicParsing).Content
if ($sumsText -is [byte[]]) { $sumsText = [Text.Encoding]::ASCII.GetString($sumsText) }
$expected = ("$sumsText".Trim() -split '\s+')[0]
if (-not $expected) { $expected = '' }
$actual = (Get-FileHash -LiteralPath $download -Algorithm SHA256).Hash
if ($actual -ne $expected.ToUpperInvariant()) {
    Remove-Item -LiteralPath $download -Force
    throw 'The download did not match its checksum. Nothing was changed.'
}

Stop-TaskbarKit

# A copy still running in another Windows account keeps the file locked, but a
# locked file can be renamed. That copy restarts into the new file by itself.
if (Test-Path -LiteralPath $exe) {
    try {
        Remove-Item -LiteralPath $exe -Force
    } catch {
        Rename-Item -LiteralPath $exe -NewName ('TaskbarKit.old-{0:yyyyMMdd-HHmmss}.exe' -f (Get-Date))
    }
}
Move-Item -LiteralPath $download -Destination $exe

Set-ItemProperty -Path $runKey -Name 'TaskbarKit' -Value "`"$exe`""

$shell = New-Object -ComObject WScript.Shell
$link = $shell.CreateShortcut($shortcut)
$link.TargetPath = $exe
$link.WorkingDirectory = $dir
$link.Save()

# Started through Explorer so that it does not close along with this window.
explorer.exe $exe

Write-Host "TaskbarKit $($release.tag_name) is installed in $dir and starts with Windows."
Write-Host 'Next: right-click its tray icon to pick your two audio devices, and use "Settings..." to set the weather location.'
