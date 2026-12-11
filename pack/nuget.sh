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
bad=0
for entry in lib/net10.0/Arazor.Runtime.dll analyzers/dotnet/cs/Arazor.Generator.dll \
             buildTransitive/Arazor.props README.md logo.png; do
    if ! unzip -Z1 "$package" | grep -qx "$entry"; then
        echo "not in the package: $entry"
        bad=1
    fi
done
# Roslyn is provided by the compiler of the project that gets the package: it must not be in the package.
if unzip -Z1 "$package" | grep -q '^lib/.*Microsoft\.CodeAnalysis'; then
    echo "Roslyn must not be in the package"
    bad=1
fi
# Nothing in build/. NuGet imports buildTransitive/ into every project that gets the package, the one that references
# it as well, and ignores build/ when the package has buildTransitive/ too: a file there would be carried, never read.
if unzip -Z1 "$package" | grep -q '^build/'; then
    echo "nothing belongs in build/ of this package: $(unzip -Z1 "$package" | grep '^build/' | tr '\n' ' ')"
    bad=1
fi
[ "$bad" = 0 ]

# The two consumer projects keep their packages in tests/Package/obj/packages (tests/Package/NuGet.config), not in
# the global cache of NuGet of the machine: a package packed here for a check must never be what a later restore
# finds, under a version that is published. NuGet keeps every package it has seen once, so what was made here goes
# from that folder before every run. Packed again with the same version, the projects below would otherwise get
# the one of an earlier run instead of what is in dist/nuget now, and the tests would say nothing about it.
# The other packages stay, and are not downloaded again on the next run.
packages=tests/Package/obj/packages
rm -rf "$packages/arazor" "$packages/arazor.package.widgets"

# The library takes Arazor in the version packed above, and from dist/nuget only (tests/Package/NuGet.config): a
# version that is published on nuget.org already must never be what the tests get to see.
dotnet pack tests/Package/Arazor.Package.Widgets/Arazor.Package.Widgets.csproj -c Release -p:Version=0.0.0 \
    -p:ArazorVersion="$version" -o "$out" >/dev/null

echo "=== the packages the way a project gets them ==="
dotnet test tests/Package/Arazor.Package.Tests -nologo
# What the tests got is Arazor in the version of this run: that the package was taken from dist/nuget, that the
# projects keep their packages where the two places that name the folder say, and so that the global cache of the
# machine was left alone.
[ -d "$packages/arazor/$version/lib" ] || {
    echo "the consumer projects did not get Arazor $version from the package just packed (they have: $(ls "$packages/arazor" 2>/dev/null | tr '\n' ' '))"
    exit 1
}
echo "OK: $package"
