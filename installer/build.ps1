# Builds the HUMA Desktop Environment installer: artifacts\HUMA-<version>-x64.msi
#   powershell -File installer\build.ps1
#
# 1. Publishes HUMA self-contained for 64-bit Windows (the .NET runtime is included, so the
#    installer works on any Windows 10/11 x64 without installing .NET first), and the Command
#    Palette extension next to it.
# 2. Turns LICENSE into the RTF the license page shows.
# 3. Builds the MSI with the WiX Toolset (restored from NuGet; nothing to install).
$ErrorActionPreference = 'Stop'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1' # the .NET SDK's own, about the commands run here (nothing of it is in HDE)
$root = Split-Path $PSScriptRoot -Parent
$project = Join-Path $root 'src\Huma\Huma.csproj'
$publish = Join-Path $root 'artifacts\publish'
$artifacts = Join-Path $root 'artifacts'

# The version comes from the app project, so the installer always matches the program.
[xml]$csproj = Get-Content $project
$version = ($csproj.Project.PropertyGroup | Where-Object { $_.Version } | Select-Object -First 1).Version
if (-not $version) { throw "No <Version> in $project" }
Write-Host "HUMA Desktop Environment $version"

# 1. Publish (a clean folder each time, so nothing stale ends up in the installer). ReadyToRun: compiled
#    here already, so HDE doesn't compile itself again at every start (some 5 MB more).
if (Test-Path $publish) { Remove-Item $publish -Recurse -Force }
dotnet publish $project -c Release -r win-x64 --self-contained true -o $publish -p:PublishReadyToRun=true -p:DebugType=none -p:DebugSymbols=false
if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed' }

# 1b. The Command Palette extension, next to it in CommandPalette\ (Settings installs it from there).
#     Compiled to native code (Native AOT): one small exe that needs no .NET of its own. The native
#     linker is found with vswhere, which Visual Studio's installer puts outside PATH.
$vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer'
if (Test-Path $vswhere) { $env:PATH = "$vswhere;$env:PATH" }
$extension = Join-Path $root 'src\Huma.CommandPalette\Huma.CommandPalette.csproj'
dotnet publish $extension -c Release -r win-x64 -p:PublishAot=true -p:SelfContained=true -o (Join-Path $publish 'CommandPalette') -p:DebugType=none -p:DebugSymbols=false
if ($LASTEXITCODE -ne 0) { throw 'Publishing the Command Palette extension failed (Native AOT needs the "Desktop development with C++" tools)' }
Get-ChildItem (Join-Path $publish 'CommandPalette') -Filter *.pdb | Remove-Item

# 1b'. The extension also as a package (.msix), not signed: HDE signs it on the user's PC when
#      they install it (CommandPalette.InstallSignedHereAsync), so it installs without developer
#      mode. makeappx comes with the Windows SDK (Visual Studio's C++ tools bring it).
$makeappx = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin\*\x64\makeappx.exe" -ErrorAction SilentlyContinue |
    Where-Object { $_.Directory.Parent.Name -as [version] } |
    Sort-Object { [version]$_.Directory.Parent.Name } -Descending | Select-Object -First 1
if ($makeappx) {
    $package = Join-Path ([IO.Path]::GetTempPath()) 'Huma.CommandPalette.unsigned.msix'
    & $makeappx.FullName pack /d (Join-Path $publish 'CommandPalette') /p $package /o | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'Packing the Command Palette extension failed' }
    Move-Item $package (Join-Path $publish 'CommandPalette') -Force
} else {
    Write-Warning 'makeappx.exe (Windows SDK) not found: the extension will only install with developer mode'
}

# 1c. The palette bridge (Start's search asks it for the Command Palette's extensions' commands),
#     in PaletteBridge\, native too.
$bridge = Join-Path $root 'src\Huma.PaletteBridge\Huma.PaletteBridge.csproj'
dotnet publish $bridge -c Release -r win-x64 -p:PublishAot=true -p:SelfContained=true -o (Join-Path $publish 'PaletteBridge') -p:DebugType=none -p:DebugSymbols=false
if ($LASTEXITCODE -ne 0) { throw 'Publishing the palette bridge failed' }
Get-ChildItem (Join-Path $publish 'PaletteBridge') -Filter *.pdb | Remove-Item

# 1d. The administrator helper, in AdminHelper\. Native code is what keeps it safe to run as
#     administrator (see its project file), so anything but a single native exe stops the build.
$adminHelper = Join-Path $root 'src\Huma.AdminHelper\Huma.AdminHelper.csproj'
$adminFolder = Join-Path $publish 'AdminHelper'
dotnet publish $adminHelper -c Release -r win-x64 -p:PublishAot=true -p:SelfContained=true -o $adminFolder -p:DebugType=none -p:DebugSymbols=false
if ($LASTEXITCODE -ne 0) { throw 'Publishing the administrator helper failed' }
Get-ChildItem $adminFolder -Filter *.pdb | Remove-Item
if ((Get-ChildItem $adminFolder).Name -ne 'Huma.AdminHelper.exe') { throw 'The administrator helper was not compiled to a single native program' }

# 1e. Magic dungeons' guard (a service, as SYSTEM) and its launchers' template, in Dungeons\. Native,
#     for the same reason as the administrator helper; nothing else may be in the folder.
$dungeons = Join-Path $publish 'Dungeons'
foreach ($part in 'Huma.DungeonGuard', 'Huma.DungeonLauncher') {
    dotnet publish (Join-Path $root "src\$part\$part.csproj") -c Release -r win-x64 -p:PublishAot=true -p:SelfContained=true -o $dungeons -p:DebugType=none -p:DebugSymbols=false
    if ($LASTEXITCODE -ne 0) { throw "Publishing $part failed" }
}
Get-ChildItem $dungeons -Filter *.pdb | Remove-Item
if (((Get-ChildItem $dungeons).Name -join ',') -ne 'Huma.DungeonGuard.exe,Launcher.exe') { throw "Magic dungeons' folder holds something besides its two native programs" }

# 2. License page: plain text into a minimal RTF (escaping \ { }).
$license = Get-Content (Join-Path $root 'LICENSE') -Raw
$escaped = $license.Replace('\', '\\').Replace('{', '\{').Replace('}', '\}') -replace "`r?`n", "\par`r`n"
$rtf = "{\rtf1\ansi\deff0{\fonttbl{\f0 Segoe UI;}}\fs18`r`n$escaped`r`n}"
Set-Content -Path (Join-Path $PSScriptRoot 'license.rtf') -Value $rtf -Encoding Ascii

# 3. The MSI. Always a full build: an incremental one skips linking when only the version changed,
#    and then fails to find the new file name (or keeps the previous package's product code).
dotnet build (Join-Path $PSScriptRoot 'Huma.Installer.wixproj') --no-incremental -c Release `
    "-p:Version=$version" "-p:PublishDir=$publish\" -o $artifacts
if ($LASTEXITCODE -ne 0) { throw 'Building the installer failed' }

$msi = Join-Path $artifacts "HUMA-$version-x64.msi"
$size = '{0:N1} MB' -f ((Get-Item $msi).Length / 1MB)
Write-Host "Installer: $msi ($size)"
