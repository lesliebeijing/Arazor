#!/bin/sh
# Self-contained (JIT, not Native AOT) package of the Arazor demo for Windows x64, built on macOS or Linux.
# Native AOT binaries cannot be cross-compiled: for those run pack\win-x64-aot.cmd on a Windows machine.
# Usage: pack/win-x64-jit.sh        -> dist/Arazor.Demo-win-x64-jit.zip
set -eu
cd "$(dirname "$0")/.."

NAME=Arazor.Demo-win-x64-jit
rm -rf "dist/$NAME" "dist/$NAME.zip"

dotnet publish demo/Arazor.Demo/Arazor.Demo.csproj -c Release -r win-x64 --self-contained true -p:ArazorHeadlessCheck=true -o "dist/$NAME"

rm -f dist/"$NAME"/*.pdb
cp pack/README-win-jit.txt "dist/$NAME/README.txt"
(cd dist && zip -qr "$NAME.zip" "$NAME")
echo "OK: dist/$NAME.zip  (built here, but it only runs on Windows)"
