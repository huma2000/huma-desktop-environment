#!/bin/sh
# Builds the prototype into <folder> and runs inside.ps1 in Windows Sandbox: sandbox.sh <folder>
# The tool is published self-contained there, as the Sandbox has no .NET. The results are written to
# <folder>/results, and the Sandbox shuts itself down when it's done (unless <folder>/kit/keep-open exists).
set -e
here=$(cd "$(dirname "$0")" && pwd); out=$(mkdir -p "$1" && cd "$1" && pwd)
sh "$here/../build.sh" "$out"
rm -rf "$out/kit" "$out/results"; mkdir -p "$out/kit" "$out/results"
dotnet publish "$here/../Tool/Tool.csproj" -c Release -r win-x64 --self-contained -o "$(cygpath -w "$out/kit/tool")" -nologo -v q
cp "$out/launcher/Launcher.exe" "$out/kit/tool/"
cp "$out/work/v1.exe" "$out/work/v2.exe" "$here/inside.ps1" "$out/kit/"
cat > "$out/dungeons.wsb" <<EOF
<Configuration>
  <Networking>Disable</Networking>
  <MappedFolders>
    <MappedFolder><HostFolder>$(cygpath -w "$out/kit")</HostFolder><SandboxFolder>C:\\Kit</SandboxFolder><ReadOnly>true</ReadOnly></MappedFolder>
    <MappedFolder><HostFolder>$(cygpath -w "$out/results")</HostFolder><SandboxFolder>C:\\Results</SandboxFolder><ReadOnly>false</ReadOnly></MappedFolder>
  </MappedFolders>
  <LogonCommand><Command>powershell -NoProfile -ExecutionPolicy Bypass -File C:\\Kit\\inside.ps1</Command></LogonCommand>
</Configuration>
EOF
echo "$(cygpath -w "$out/dungeons.wsb")"
