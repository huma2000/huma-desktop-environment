#!/bin/sh
# HDE's uninstall with Magic dungeons on, in Windows Sandbox: uninstall.sh <folder>
# Builds the real installer (installer/build.ps1) and the test program, then starts the Sandbox, which
# runs uninstall.ps1 and shuts itself down. The results come back in <folder>/results (results.txt first).
set -e
here=$(cd "$(dirname "$0")" && pwd); root=$(cd "$here/../.." && pwd); out=$(mkdir -p "$1" && cd "$1" && pwd)
w() { cygpath -w "$1"; }
rm -rf "$out/kit" "$out/results"; mkdir -p "$out/kit" "$out/results"
powershell -NoProfile -ExecutionPolicy Bypass -File "$(w "$root/installer/build.ps1")"
cp "$(ls -t "$root"/artifacts/HUMA-*-x64.msi | head -1)" "$out/kit/"
csc=/c/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe
MSYS2_ARG_CONV_EXCL='*' $csc /nologo /out:"$(w "$out/kit")\\v1.exe" "$(w "$here/Target.cs")"
cp "$here/uninstall.ps1" "$out/kit/"
cat > "$out/uninstall.wsb" <<EOF
<Configuration>
  <Networking>Disable</Networking>
  <MappedFolders>
    <MappedFolder><HostFolder>$(w "$out/kit")</HostFolder><SandboxFolder>C:\\Kit</SandboxFolder><ReadOnly>true</ReadOnly></MappedFolder>
    <MappedFolder><HostFolder>$(w "$out/results")</HostFolder><SandboxFolder>C:\\Results</SandboxFolder><ReadOnly>false</ReadOnly></MappedFolder>
  </MappedFolders>
  <LogonCommand><Command>powershell -NoProfile -ExecutionPolicy Bypass -File C:\\Kit\\uninstall.ps1</Command></LogonCommand>
</Configuration>
EOF
w "$out/uninstall.wsb"
