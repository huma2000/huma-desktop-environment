#!/bin/sh
# Magic dungeons' guard as a real service, in Windows Sandbox: sandbox.sh <folder>
# Builds the guard, the launcher and the administrator helper as the installer does (native), the test program in two versions
# and a stand-in for HDE's prompt, then starts the Sandbox, which runs inside.ps1 and shuts itself
# down. The results come back in <folder>/results (results.txt first).
set -e
here=$(cd "$(dirname "$0")" && pwd); root=$(cd "$here/../.." && pwd); out=$(mkdir -p "$1" && cd "$1" && pwd)
export PATH="$PATH:/c/Program Files (x86)/Microsoft Visual Studio/Installer" # vswhere, for native code
rm -rf "$out/kit" "$out/results"; mkdir -p "$out/kit/Dungeons" "$out/kit/AdminHelper" "$out/results"
for part in Huma.DungeonGuard:Dungeons Huma.DungeonLauncher:Dungeons Huma.AdminHelper:AdminHelper; do
    dotnet publish "$root/src/${part%%:*}/${part%%:*}.csproj" -c Release -r win-x64 -p:PublishAot=true -p:SelfContained=true \
        -o "$(cygpath -w "$out/kit/${part##*:}")" -p:DebugType=none -p:DebugSymbols=false -nologo -v q
done
rm -f "$out/kit/Dungeons"/*.pdb "$out/kit/AdminHelper"/*.pdb
csc=/c/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe
w() { cygpath -w "$1"; }
MSYS2_ARG_CONV_EXCL='*' $csc /nologo /out:"$(w "$out/kit")\\v1.exe" "$(w "$here/Target.cs")"
MSYS2_ARG_CONV_EXCL='*' $csc /nologo /define:V2 /out:"$(w "$out/kit")\\v2.exe" "$(w "$here/Target.cs")"
MSYS2_ARG_CONV_EXCL='*' $csc /nologo /out:"$(w "$out/kit")\\Huma.exe" "$(w "$here/FakePrompt.cs")"
cp "$here/inside.ps1" "$out/kit/"
cat > "$out/dungeons.wsb" <<EOF
<Configuration>
  <Networking>Disable</Networking>
  <MappedFolders>
    <MappedFolder><HostFolder>$(w "$out/kit")</HostFolder><SandboxFolder>C:\\Kit</SandboxFolder><ReadOnly>true</ReadOnly></MappedFolder>
    <MappedFolder><HostFolder>$(w "$out/results")</HostFolder><SandboxFolder>C:\\Results</SandboxFolder><ReadOnly>false</ReadOnly></MappedFolder>
  </MappedFolders>
  <LogonCommand><Command>powershell -NoProfile -ExecutionPolicy Bypass -File C:\\Kit\\inside.ps1</Command></LogonCommand>
</Configuration>
EOF
w "$out/dungeons.wsb"
