#!/bin/sh
# HDE's live checks in Windows Sandbox: checks.sh <folder>
# Publishes HDE as the installer does (Release, self-contained), then makes <folder>/checks.wsb, which
# runs inside.ps1 at sign-in and shuts the Sandbox down when done. Results: <folder>/results/results.txt.
set -e
here=$(cd "$(dirname "$0")" && pwd); root=$(cd "$here/../.." && pwd); out=$(mkdir -p "$1" && cd "$1" && pwd)
w() { cygpath -w "$1"; }
rm -rf "$out/kit" "$out/results"; mkdir -p "$out/kit" "$out/results"
dotnet publish "$root/src/Huma/Huma.csproj" -c Release -r win-x64 --self-contained true \
    -p:DebugType=none -p:DebugSymbols=false -o "$(w "$out/kit/publish")" -nologo -v q
cp "$here"/*.ps1 "$out/kit/"
cat > "$out/checks.wsb" <<WSB
<Configuration>
  <Networking>Disable</Networking>
  <MappedFolders>
    <MappedFolder><HostFolder>$(w "$out/kit")</HostFolder><SandboxFolder>C:\\Kit</SandboxFolder><ReadOnly>true</ReadOnly></MappedFolder>
    <MappedFolder><HostFolder>$(w "$out/results")</HostFolder><SandboxFolder>C:\\Results</SandboxFolder><ReadOnly>false</ReadOnly></MappedFolder>
  </MappedFolders>
  <LogonCommand><Command>powershell -NoProfile -ExecutionPolicy Bypass -File C:\\Kit\\inside.ps1</Command></LogonCommand>
</Configuration>
WSB
w "$out/checks.wsb"
