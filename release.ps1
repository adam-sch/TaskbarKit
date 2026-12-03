<#
.SYNOPSIS
Publishes the current commit on main as a TaskbarKit release.

.DESCRIPTION
Tags the current commit with the version in TaskbarKit\TaskbarKit.csproj and
pushes main and the tag to GitHub. The tag starts the Release workflow
(.github\workflows\release.yml), which builds TaskbarKit.exe and attaches it
to a GitHub release. Every running copy of the app, on every PC, installs it
within a few hours, or at once from the tray menu's "Check for updates".

Raise <Version> in the .csproj, and commit that, before each release.

.EXAMPLE
powershell -ExecutionPolicy Bypass -File release.ps1
#>
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

function Invoke-Git {
    $output = & git @args
    if ($LASTEXITCODE -ne 0) { throw "git $($args -join ' ') failed." }
    $output
}

$version = ([xml](Get-Content 'TaskbarKit\TaskbarKit.csproj')).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
if (-not $version) { throw 'No <Version> found in TaskbarKit\TaskbarKit.csproj.' }
$tag = "v$version"

if ((Invoke-Git rev-parse --abbrev-ref HEAD) -ne 'main') { throw 'Releases are made from main.' }
if (Invoke-Git status --porcelain) { throw 'There are uncommitted changes. Commit them first.' }

Invoke-Git fetch --tags --quiet origin
if (Invoke-Git tag --list $tag) { throw "$tag already exists. Raise <Version> in TaskbarKit\TaskbarKit.csproj and commit it first." }

Invoke-Git tag -a $tag -m "TaskbarKit $tag"
Invoke-Git push --quiet origin main $tag

Write-Host "Pushed $tag. GitHub is building it: https://github.com/adam-sch/TaskbarKit/actions"
