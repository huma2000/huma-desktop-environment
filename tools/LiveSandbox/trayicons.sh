#!/bin/sh
# Whether icons of programs already running reach HDE's notification area, in Windows Sandbox:
#   trayicons.sh <folder> [<another published build, tried first> [<a folder with EarTrumpet.exe>]]
# Makes <folder>/trayicons.wsb; results in <folder>/results/results.txt.
set -e
here=$(cd "$(dirname "$0")" && pwd); root=$(cd "$here/../.." && pwd); out=$(mkdir -p "$1" && cd "$1" && pwd)
w() { cygpath -w "$1"; }
rm -rf "$out/kit" "$out/results"; mkdir -p "$out/kit/builds" "$out/results"
[ -z "$2" ] || cp -r "$2" "$out/kit/builds/1-before"
[ -z "$3" ] || cp -r "$3" "$out/kit/EarTrumpet"
dotnet publish "$root/src/Huma/Huma.csproj" -c Release -r win-x64 --self-contained true \
    -p:DebugType=none -p:DebugSymbols=false -o "$(w "$out/kit/builds/2-now")" -nologo -v q
MSYS2_ARG_CONV_EXCL='/' "$(cygpath "$WINDIR")/Microsoft.NET/Framework/v4.0.30319/csc.exe" /nologo /target:winexe /platform:x86 \
    "/out:$(w "$out/kit/FakeTrumpet.exe")" "$(w "$here/FakeTrumpet.cs")"
cp "$here/trayicons.ps1" "$out/kit/"
cat > "$out/trayicons.wsb" <<WSB
<Configuration>
  <Networking>Disable</Networking>
  <MappedFolders>
    <MappedFolder><HostFolder>$(w "$out/kit")</HostFolder><SandboxFolder>C:\\Kit</SandboxFolder><ReadOnly>true</ReadOnly></MappedFolder>
    <MappedFolder><HostFolder>$(w "$out/results")</HostFolder><SandboxFolder>C:\\Results</SandboxFolder><ReadOnly>false</ReadOnly></MappedFolder>
  </MappedFolders>
  <LogonCommand><Command>powershell -NoProfile -ExecutionPolicy Bypass -File C:\\Kit\\trayicons.ps1</Command></LogonCommand>
</Configuration>
WSB
w "$out/trayicons.wsb"
