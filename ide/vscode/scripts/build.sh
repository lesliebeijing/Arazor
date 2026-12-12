#!/bin/sh
# Publishes the language server into the extension and packs the extension as a .vsix.
#
#   sh ide/vscode/scripts/build.sh              publish (Release), pack into dist/, and check what was packed
#   sh ide/vscode/scripts/build.sh --no-pack    publish only: what F5 in VS Code and the checks need
#
# Packing uses the official @vscode/vsce through npx, which downloads it; nothing stays in the repository.
set -eu

here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../../.." && pwd)
extension="$root/ide/vscode"
configuration="${CONFIG:-Release}"

cd "$root"
# From nothing: what a build before left in there would be packed too.
rm -rf ide/vscode/server
dotnet publish src/Arazor.LanguageServer -c "$configuration" -o ide/vscode/server --nologo -v:q

if [ "${1:-}" = "--no-pack" ]; then
  exit 0
fi

version=$(node -p "require('$extension/package.json').version")
vsix="$root/dist/arazor-vscode-$version.vsix"
mkdir -p "$root/dist"
cd "$extension"
# The extension has no package of its own from npm, so vsce is not to ask npm where they are: nothing is lost,
# and what npm answers has to be a folder that is there for anything to be found.
npx --yes @vscode/vsce@4.1.1 package --no-dependencies --skip-license --out "$vsix"

# What was packed, unpacked again and run as it is in the package: the extension with the server next to it,
# on a document of the demo project. An ignore file that left something out shows here, before anyone installs.
unpacked=$(mktemp -d)
trap 'rm -rf "$unpacked"' EXIT
unzip -q "$vsix" -d "$unpacked"
node "$extension/scripts/check-extension.mjs" --extension "$unpacked/extension"
echo "packed and checked: dist/arazor-vscode-$version.vsix"
