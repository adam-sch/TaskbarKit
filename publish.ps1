<#
.SYNOPSIS
Builds TaskbarKit and installs it into TaskbarKit\dist.

.DESCRIPTION
The build goes to a staging folder first, so a failed build leaves the
installed app untouched.

It works while the app is running, in this Windows account or in another one.
A running program's file cannot be overwritten, but it can be renamed, so a
locked TaskbarKit.exe is moved aside and the new build is written in its
place. Every running copy watches its own path and restarts into the new build
within a few seconds (see TaskbarKit\SelfUpdate.cs).

This account's copy is closed before the swap and started again after it.

.PARAMETER KeepRunning
Leaves this account's copy alone, so that it restarts itself the way a copy in
another account does. Useful for testing that hand-over.

.EXAMPLE
powershell -ExecutionPolicy Bypass -File publish.ps1
#>
[CmdletBinding()]
param([switch]$KeepRunning)

$ErrorActionPreference = 'Stop'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'

$project = Join-Path $PSScriptRoot 'TaskbarKit\TaskbarKit.csproj'
$dist    = Join-Path $PSScriptRoot 'TaskbarKit\dist'
$stage   = Join-Path $PSScriptRoot 'TaskbarKit\obj\stage'
$exe     = Join-Path $dist 'TaskbarKit.exe'
$binExe  = Join-Path $PSScriptRoot 'TaskbarKit\bin\Release\net10.0-windows\win-x64\TaskbarKit.exe'

function Test-FileLocked([string]$Path) {
    if (-not (Test-Path -LiteralPath $Path)) { return $false }
    try {
        [IO.File]::Open($Path, 'Open', 'ReadWrite', 'None').Dispose()
        return $false
    } catch {
        return $true
    }
}

$buildArgs = @(
    'publish', $project, '-c', 'Release', '-r', 'win-x64', '--self-contained', 'false',
    '-p:PublishSingleFile=true', '-o', $stage, '--nologo', '-v', 'q'
)

# On its way to the single-file app the build also writes an exe into bin. That
# leftover is not the installed app, but if someone is running it the build
# cannot replace it, so the build's own output goes elsewhere.
if (Test-FileLocked $binExe) {
    $elsewhere = Join-Path ([IO.Path]::GetTempPath()) 'TaskbarKit-build'
    $buildArgs += '-p:BaseOutputPath=' + ($elsewhere -replace '\\', '/') + '/'
    Write-Host "A copy is running from the build folder (bin), so this build's output goes to $elsewhere."
}

& dotnet @buildArgs
if ($LASTEXITCODE -ne 0) { throw 'The build failed. The installed app was not changed.' }

# Piping makes PowerShell wait for the app, which is a windowed program.
if (-not $KeepRunning -and (Test-Path -LiteralPath $exe)) {
    & $exe --quit | Out-Null
}

# Remove builds moved aside by earlier runs, where nothing is running them now.
Get-ChildItem -LiteralPath $dist -Filter 'TaskbarKit.old-*.exe' | ForEach-Object {
    try { Remove-Item -LiteralPath $_.FullName -Force } catch { }
}

if (Test-FileLocked $exe) {
    $aside = 'TaskbarKit.old-{0:yyyyMMdd-HHmmss}.exe' -f (Get-Date)
    Rename-Item -LiteralPath $exe -NewName $aside
    Write-Host "TaskbarKit is running, so its file was moved aside as $aside."
    Write-Host 'Running copies restart into the new build by themselves.'
}

Copy-Item -LiteralPath (Join-Path $stage 'TaskbarKit.exe') -Destination $exe -Force
Copy-Item -LiteralPath (Join-Path $stage 'TaskbarKit.pdb') -Destination (Join-Path $dist 'TaskbarKit.pdb') -Force

if (-not $KeepRunning) {
    # Started through Explorer so that the app does not close along with the
    # terminal or tool that ran this script.
    explorer.exe $exe
}

Write-Host "Installed $((Get-Item -LiteralPath $exe).VersionInfo.ProductVersion) to $dist."
$global:LASTEXITCODE = 0
