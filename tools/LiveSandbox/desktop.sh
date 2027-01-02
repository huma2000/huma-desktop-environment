#!/bin/sh
# The volume mixer, flyouts over their dock, and new desktop items, live in Windows Sandbox: desktop.sh <folder>
# Makes <folder>/desktop.wsb; results in <folder>/results/results.txt.
set -e
here=$(cd "$(dirname "$0")" && pwd); root=$(cd "$here/../.." && pwd); out=$(mkdir -p "$1" && cd "$1" && pwd)
w() { cygpath -w "$1"; }
rm -rf "$out/kit" "$out/results"; mkdir -p "$out/kit" "$out/results"
for what in "src/Huma/Huma.csproj publish" "tools/LiveSandbox/Probe/Probe.csproj probe"; do
    dotnet publish "$root/${what% *}" -c Release -r win-x64 --self-contained true \
        -p:DebugType=none -p:DebugSymbols=false -o "$(w "$out/kit/${what#* }")" -nologo -v q
done
cp "$here/desktop.ps1" "$out/kit/"
cat > "$out/desktop.wsb" <<WSB
<Configuration>
  <Networking>Disable</Networking>
  <MappedFolders>
    <MappedFolder><HostFolder>$(w "$out/kit")</HostFolder><SandboxFolder>C:\\Kit</SandboxFolder><ReadOnly>true</ReadOnly></MappedFolder>
    <MappedFolder><HostFolder>$(w "$out/results")</HostFolder><SandboxFolder>C:\\Results</SandboxFolder><ReadOnly>false</ReadOnly></MappedFolder>
  </MappedFolders>
  <LogonCommand><Command>powershell -NoProfile -ExecutionPolicy Bypass -File C:\\Kit\\desktop.ps1</Command></LogonCommand>
</Configuration>
WSB
w "$out/desktop.wsb"
