#!/bin/sh
# HDE's memory and idle processor time, measured in Windows Sandbox: measure.sh <folder>
# Publishes HDE as the installer does (Release, self-contained, ReadyToRun), then starts the Sandbox,
# which runs inside.ps1 and shuts itself down. The results come back in <folder>/results/results.txt.
# The Sandbox has one screen and no other programs: compare its numbers with each other, run to run.
set -e
here=$(cd "$(dirname "$0")" && pwd); root=$(cd "$here/../.." && pwd); out=$(mkdir -p "$1" && cd "$1" && pwd)
w() { cygpath -w "$1"; }
rm -rf "$out/kit" "$out/results"; mkdir -p "$out/kit" "$out/results"
dotnet publish "$root/src/Huma/Huma.csproj" -c Release -r win-x64 --self-contained true -p:PublishReadyToRun=true \
    -p:DebugType=none -p:DebugSymbols=false -o "$(w "$out/kit/publish")" -nologo -v q
cp "$here/inside.ps1" "$out/kit/"
cat > "$out/measure.wsb" <<EOF
<Configuration>
  <Networking>Disable</Networking>
  <MappedFolders>
    <MappedFolder><HostFolder>$(w "$out/kit")</HostFolder><SandboxFolder>C:\\Kit</SandboxFolder><ReadOnly>true</ReadOnly></MappedFolder>
    <MappedFolder><HostFolder>$(w "$out/results")</HostFolder><SandboxFolder>C:\\Results</SandboxFolder><ReadOnly>false</ReadOnly></MappedFolder>
  </MappedFolders>
  <LogonCommand><Command>powershell -NoProfile -ExecutionPolicy Bypass -File C:\\Kit\\inside.ps1</Command></LogonCommand>
</Configuration>
EOF
w "$out/measure.wsb"
