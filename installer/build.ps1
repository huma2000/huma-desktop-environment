# Builds the Jardines installer: artifacts\Jardines-<version>-x64.msi
#   powershell -File installer\build.ps1
#
# 1. Publishes Jardines self-contained for 64-bit Windows (the .NET runtime is included, so the
#    installer works on any Windows 10/11 x64 without installing .NET first).
# 2. Turns LICENSE into the RTF the license page shows.
# 3. Builds the MSI with the WiX Toolset (restored from NuGet; nothing to install).
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$project = Join-Path $root 'src\Jardines\Jardines.csproj'
$publish = Join-Path $root 'artifacts\publish'
$artifacts = Join-Path $root 'artifacts'

# The version comes from the app project, so the installer always matches the program.
[xml]$csproj = Get-Content $project
$version = ($csproj.Project.PropertyGroup | Where-Object { $_.Version } | Select-Object -First 1).Version
if (-not $version) { throw "No <Version> in $project" }
Write-Host "Jardines $version"

# 1. Publish (a clean folder each time, so nothing stale ends up in the installer).
if (Test-Path $publish) { Remove-Item $publish -Recurse -Force }
dotnet publish $project -c Release -r win-x64 --self-contained true -o $publish -p:DebugType=none -p:DebugSymbols=false
if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed' }

# 2. License page: plain text into a minimal RTF (escaping \ { }).
$license = Get-Content (Join-Path $root 'LICENSE') -Raw
$escaped = $license.Replace('\', '\\').Replace('{', '\{').Replace('}', '\}') -replace "`r?`n", "\par`r`n"
$rtf = "{\rtf1\ansi\deff0{\fonttbl{\f0 Segoe UI;}}\fs18`r`n$escaped`r`n}"
Set-Content -Path (Join-Path $PSScriptRoot 'license.rtf') -Value $rtf -Encoding Ascii

# 3. The MSI. Always a full build: an incremental one skips linking when only the version changed,
#    and then fails to find the new file name (or keeps the previous package's product code).
dotnet build (Join-Path $PSScriptRoot 'Jardines.Installer.wixproj') --no-incremental -c Release `
    "-p:Version=$version" "-p:PublishDir=$publish\" -o $artifacts
if ($LASTEXITCODE -ne 0) { throw 'Building the installer failed' }

$msi = Join-Path $artifacts "Jardines-$version-x64.msi"
$size = '{0:N1} MB' -f ((Get-Item $msi).Length / 1MB)
Write-Host "Installer: $msi ($size)"
