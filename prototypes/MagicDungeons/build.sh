#!/bin/sh
# Builds the prototype and its test programs into the folder given: build.sh <folder>
set -e
here=$(cd "$(dirname "$0")" && pwd); out=$1; mkdir -p "$out/tool" "$out/work"
export PATH="$PATH:/c/Program Files (x86)/Microsoft Visual Studio/Installer" # vswhere, for the native launcher
quiet="-nologo -v q -nodeReuse:false -m:1"
[ -f "$out/launcher/Launcher.exe" ] || dotnet publish "$here/Launcher/Launcher.csproj" -c Release -o "$(cygpath -w "$out/launcher")" $quiet
dotnet build "$here/Tool/Tool.csproj" -c Release -o "$(cygpath -w "$out/tool")" $quiet
cp "$out/launcher/Launcher.exe" "$out/tool/"
csc=/c/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe; target=$(cygpath -w "$here/Target/Target.cs")
MSYS2_ARG_CONV_EXCL='*' $csc /nologo /out:"$(cygpath -w "$out/work")\\v1.exe" "$target"
MSYS2_ARG_CONV_EXCL='*' $csc /nologo /define:V2 /out:"$(cygpath -w "$out/work")\\v2.exe" "$target"
