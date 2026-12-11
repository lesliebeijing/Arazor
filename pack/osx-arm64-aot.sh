#!/bin/sh
# Native AOT package of the Arazor demo for this Mac (Apple Silicon). Needs the .NET 10 SDK.
# Usage: pack/osx-arm64-aot.sh      -> dist/Arazor.Demo-osx-arm64-aot.zip
set -eu
cd "$(dirname "$0")/.."

NAME=Arazor.Demo-osx-arm64-aot
rm -rf "dist/$NAME" "dist/$NAME.zip"

dotnet publish demo/Arazor.Demo/Arazor.Demo.csproj -c Release -r osx-arm64 -p:PublishAot=true -p:ArazorHeadlessCheck=true -o "dist/$NAME"

echo "=== --check: reactive core, expected \"result: OK\" ==="
"dist/$NAME/Arazor.Demo" --check
echo "=== --check-ui: the whole UI without a window, expected 21 x [PASS] and \"result: OK\" ==="
"dist/$NAME/Arazor.Demo" --check-ui

# Native debug symbols and the screenshot of the check are not needed in the package.
rm -rf "dist/$NAME/Arazor.Demo.dSYM" "dist/$NAME/Arazor.Runtime.pdb" "dist/$NAME/arazor-aot.png"
cp pack/README-osx.txt "dist/$NAME/README.txt"
(cd dist && zip -qr "$NAME.zip" "$NAME")
echo "OK: dist/$NAME.zip  (run dist/$NAME/Arazor.Demo for the window)"
