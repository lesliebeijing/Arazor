#!/bin/sh
# The NuGet package of Arazor, then a check of it the way projects get it. Needs the .NET 10 SDK.
# Usage: pack/nuget.sh [version] [release notes URL]   -> dist/nuget/Arazor.<version>.nupkg
#
# The workflow runs this with the version of a tag before the package is published; what it builds otherwise is
# never published. The same script packs a small library that is written with Arazor, so that the check also covers
# a project that gets Arazor only through another package.
set -eu
cd "$(dirname "$0")/.."

version="${1:-0.0.0}"
notes="${2:-}"
out=dist/nuget

rm -rf "$out"
dotnet pack src/Arazor.Runtime/Arazor.Runtime.csproj -c Release -p:Version="$version" -p:ContinuousIntegrationBuild=true \
    ${notes:+-p:PackageReleaseNotes="$notes"} -o "$out"

package="$out/Arazor.$version.nupkg"
echo "=== what is in the package ==="
unzip -Z1 "$package"
missing=0
for entry in lib/net10.0/Arazor.Runtime.dll analyzers/dotnet/cs/Arazor.Generator.dll \
             build/Arazor.props buildTransitive/Arazor.props README.md logo.png; do
    if ! unzip -Z1 "$package" | grep -qx "$entry"; then
        echo "not in the package: $entry"
        missing=1
    fi
done
# Roslyn is provided by the compiler of the project that gets the package: it must not be in the package.
if unzip -Z1 "$package" | grep -q '^lib/.*Microsoft\.CodeAnalysis'; then
    echo "Roslyn must not be in the package"
    missing=1
fi
[ "$missing" = 0 ]

dotnet pack tests/Package/Arazor.Package.Widgets/Arazor.Package.Widgets.csproj -c Release -p:Version=0.0.0 -o "$out" >/dev/null

# NuGet keeps every package it has seen once. Packed again with the same version, the projects below would get the
# one of an earlier run instead of what is in dist/nuget now, and the tests would say nothing about it. Only these
# two folders of the global cache go, for the versions this run is about.
cache="$(dotnet nuget locals global-packages --list | sed 's/^global-packages: //')"
[ -d "$cache" ] || { echo "cannot find the global packages folder: '$cache'"; exit 1; }
rm -rf "$cache/arazor/$version" "$cache/arazor.package.widgets/0.0.0"

echo "=== the packages the way a project gets them ==="
dotnet test tests/Package/Arazor.Package.Tests -nologo
echo "OK: $package"
