#!/bin/sh
# The NuGet packages of Arazor, then a check of them the way projects get them. Needs the .NET 10 SDK.
# Usage: pack/nuget.sh [version] [release notes URL]
#     -> dist/nuget/Arazor.<version>.nupkg, dist/nuget/Arazor.Testing.<version>.nupkg,
#        dist/nuget/Arazor.LanguageClient.<version>.nupkg and dist/nuget/Arazor.Templates.<version>.nupkg
#
# The workflow runs this with the version of a tag before the packages are published; what it builds otherwise is
# never published. The same script packs a small library that is written with Arazor, so that the check also covers
# a project that gets Arazor only through another package; it packs the test helpers (Arazor.Testing), which take the
# Arazor of this run; it packs the client of the language service for an editor of one's own (Arazor.LanguageClient),
# which takes nothing; and it starts a project from each template the way anyone else would, the application and its
# tests, and runs the test the second one comes with.
set -eu
cd "$(dirname "$0")/.."

# Runs a command with what it prints kept aside, and shows it only when the command fails.
quietly() {
    log="$(mktemp)"
    if "$@" > "$log" 2>&1; then rm -f "$log"; else cat "$log"; rm -f "$log"; exit 1; fi
}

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

# The helpers of the tests of an Arazor application, in the version of this run: a package of their own, since they
# need the headless platform, which an application has no use for. It takes Arazor in the version packed above (dotnet
# pack writes the version it is given into the dependency), and Avalonia.Headless and Avalonia.Skia from nuget.org.
quietly dotnet pack src/Arazor.Testing/Arazor.Testing.csproj -c Release -p:Version="$version" -o "$out"

testing="$out/Arazor.Testing.$version.nupkg"
echo "=== what is in the package of the test helpers ==="
unzip -Z1 "$testing"
bad=0
for entry in lib/net10.0/Arazor.Testing.dll lib/net10.0/Arazor.Testing.xml logo.png; do
    if ! unzip -Z1 "$testing" | grep -qx "$entry"; then
        echo "not in the package: $entry"
        bad=1
    fi
done
# No test framework in it: the helpers fail with the exceptions of the runtime, and the test project brings xUnit.
if unzip -Z1 "$testing" | grep -qi 'xunit'; then
    echo "nothing of xUnit belongs in this package: $(unzip -Z1 "$testing" | grep -i xunit | tr '\n' ' ')"
    bad=1
fi
# It depends on Arazor in the version of this run: never on one that is published, nor on none.
if ! unzip -p "$testing" Arazor.Testing.nuspec | grep -q "<dependency id=\"Arazor\" version=\"$version\""; then
    echo "the package of the test helpers does not depend on Arazor $version:"
    unzip -p "$testing" Arazor.Testing.nuspec | grep '<dependency'; bad=1
fi
[ "$bad" = 0 ]

# The client of the language service for an editor of one's own, in the version of this run. It is the assembly and its
# doc comments and nothing else: it relies on the class library alone, so it brings no package with it, and the server
# it starts is not in it (that is published from src/Arazor.LanguageServer, and the client is told where it is).
quietly dotnet pack src/Arazor.LanguageClient/Arazor.LanguageClient.csproj -c Release -p:Version="$version" \
    ${notes:+-p:PackageReleaseNotes="$notes"} -o "$out"

client="$out/Arazor.LanguageClient.$version.nupkg"
echo "=== what is in the package of the language client ==="
unzip -Z1 "$client"
bad=0
for entry in lib/net8.0/Arazor.LanguageClient.dll lib/net8.0/Arazor.LanguageClient.xml logo.png; do
    if ! unzip -Z1 "$client" | grep -qx "$entry"; then
        echo "not in the package: $entry"
        bad=1
    fi
done
# Only its own assembly in lib/: nothing it uses, and not the server.
if unzip -Z1 "$client" | grep '^lib/' | grep -qv '^lib/net8.0/Arazor\.LanguageClient\.\(dll\|xml\)$'; then
    echo "nothing but its own assembly belongs in lib/ of this package: $(unzip -Z1 "$client" | grep '^lib/' | tr '\n' ' ')"
    bad=1
fi
# It depends on no package: the server is found by where it is said to be, never taken as a dependency.
if unzip -p "$client" Arazor.LanguageClient.nuspec | grep -q '<dependency '; then
    echo "the package of the language client must not depend on anything:"
    unzip -p "$client" Arazor.LanguageClient.nuspec | grep '<dependency '; bad=1
fi
[ "$bad" = 0 ]

# The library takes Arazor in the version packed above, and from dist/nuget only (tests/Package/NuGet.config): a
# version that is published on nuget.org already must never be what the tests get to see.
quietly dotnet pack tests/Package/Arazor.Package.Widgets/Arazor.Package.Widgets.csproj -c Release -p:Version=0.0.0 \
    -p:ArazorVersion="$version" -o "$out"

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

# The templates for `dotnet new` are a package of their own, in the version of this run. The project it starts
# references Arazor in that version: templates/Arazor.Templates.csproj stamps it into the copy of the project file
# that goes into the package, so no version has to be kept in step by hand.
quietly dotnet pack templates/Arazor.Templates.csproj -c Release -p:Version="$version" \
    ${notes:+-p:PackageReleaseNotes="$notes"} -o "$out"

templates="$out/Arazor.Templates.$version.nupkg"
echo "=== what is in the package of the templates ==="
unzip -Z1 "$templates"
bad=0
for entry in content/arazor/.template.config/template.json content/arazor/ArazorApp.csproj content/arazor/Program.cs \
             content/arazor/App.cs content/arazor/MainWindow.cs content/arazor/MainView.arazor \
             content/arazor/app.manifest \
             content/arazor-tests/.template.config/template.json content/arazor-tests/ArazorApp.Tests/ArazorApp.Tests.csproj \
             content/arazor-tests/ArazorApp.Tests/HeadlessApp.cs content/arazor-tests/ArazorApp.Tests/SmokeTests.cs \
             content/arazor-tests/ArazorApp.Tests/TestSupport.cs content/arazor-tests/ArazorApp.Tests/GlobalUsings.cs \
             content/arazor-app/.template.config/template.json content/arazor-app/ArazorApp.csproj content/arazor-app/MainView.arazor \
             content/arazor-app/AppStore.arazor content/arazor-app/HomeView.arazor content/arazor-app/SettingsView.arazor \
             content/arazor-app/tests/ArazorApp.Tests/SmokeTests.cs content/arazor-app/tests/ArazorApp.Tests/ArazorApp.Tests.csproj \
             content/arazor-form/.template.config/template.json content/arazor-form/ArazorApp.csproj content/arazor-form/MainView.arazor \
             content/arazor-form/Contact.cs content/arazor-form/tests/ArazorApp.Tests/SmokeTests.cs \
             content/arazor-form/tests/ArazorApp.Tests/ArazorApp.Tests.csproj \
             README.md logo.png; do
    if ! unzip -Z1 "$templates" | grep -qx "$entry"; then
        echo "not in the package: $entry"
        bad=1
    fi
done
# A template package carries files, and no assembly.
if unzip -Z1 "$templates" | grep -q '^lib/'; then
    echo "a template package has no assemblies in it: $(unzip -Z1 "$templates" | grep '^lib/' | tr '\n' ' ')"
    bad=1
fi
if ! unzip -p "$templates" content/arazor/ArazorApp.csproj | grep -qx "    <PackageReference Include=\"Arazor\" Version=\"$version\" />"; then
    echo "the project the template starts does not reference Arazor $version"
    bad=1
fi
if ! unzip -p "$templates" content/arazor-tests/ArazorApp.Tests/ArazorApp.Tests.csproj | grep -qx "    <PackageReference Include=\"Arazor.Testing\" Version=\"$version\" />"; then
    echo "the test project the other template starts does not reference Arazor.Testing $version"
    bad=1
fi
for folder in arazor-app arazor-form; do
    if ! unzip -p "$templates" "content/$folder/ArazorApp.csproj" | grep -qx "    <PackageReference Include=\"Arazor\" Version=\"$version\" />"; then
        echo "the $folder template does not reference Arazor $version"
        bad=1
    fi
    if ! unzip -p "$templates" "content/$folder/tests/ArazorApp.Tests/ArazorApp.Tests.csproj" | grep -qx "    <PackageReference Include=\"Arazor.Testing\" Version=\"$version\" />"; then
        echo "the $folder test project does not reference Arazor.Testing $version"
        bad=1
    fi
done
[ "$bad" = 0 ]

echo "=== a project started from the template, the way anyone would ==="
# Outside this repository, where Directory.Build.props would set Nullable and ImplicitUsings for it: the project of
# a user has none of that and has to stand on its own. It gets a NuGet.config above it, with the rules of
# tests/Package/NuGet.config: Arazor from dist/nuget and from nowhere else, and its package in a folder of this
# repository, not in the global cache of the machine. The other packages are read from the global cache, where
# Avalonia is already (NuGet calls that a fallback folder), so that a gigabyte is not downloaded twice. What was
# packed here goes from the folder before every run.
# Under Git Bash on Windows NuGet needs the path the way Windows writes it, not the way the shell does.
root="$PWD"
command -v cygpath >/dev/null 2>&1 && root="$(cygpath -m "$PWD")"
global="$(dotnet nuget locals global-packages --list | sed 's/^global-packages: //; s#/*$##')"
scratch="$(mktemp -d)"
trap 'rm -rf "$scratch"' EXIT
cat > "$scratch/NuGet.config" <<EOF
<?xml version="1.0" encoding="utf-8"?>
<configuration>
  <config>
    <add key="globalPackagesFolder" value="$root/templates/obj/packages" />
  </config>
EOF
[ -d "$global" ] && cat >> "$scratch/NuGet.config" <<EOF
  <fallbackPackageFolders>
    <add key="already-on-this-machine" value="$global" />
  </fallbackPackageFolders>
EOF
cat >> "$scratch/NuGet.config" <<EOF
  <packageSources>
    <clear />
    <add key="nuget.org" value="https://api.nuget.org/v3/index.json" />
    <add key="just-packed" value="$root/$out" />
  </packageSources>
  <packageSourceMapping>
    <packageSource key="nuget.org">
      <package pattern="*" />
    </packageSource>
    <packageSource key="just-packed">
      <package pattern="Arazor" />
      <package pattern="Arazor.Testing" />
    </packageSource>
  </packageSourceMapping>
</configuration>
EOF
# Arazor in the version of this run goes to that folder first, the way NuGet extracted it from dist/nuget for the
# tests above. NuGet looks in that folder before it looks in the global cache, so a version that is published, and
# happens to be in the cache of the machine already, cannot stand in for the package just packed.
rm -rf templates/obj/packages/arazor templates/obj/packages/arazor.testing
mkdir -p templates/obj/packages/arazor
cp -R "tests/Package/obj/packages/arazor/$version" templates/obj/packages/arazor/

# The template package goes into a template store of its own: the templates installed on this machine stay as
# they are.
export DOTNET_NOLOGO=1 DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1 DOTNET_CLI_TELEMETRY_OPTOUT=1
hive="$scratch/templates"
dotnet new install "$templates" --debug:custom-hive "$hive"

# A dash in the name: the project file keeps it, a namespace cannot.
name="Hello-Arazor"
project="$scratch/$name"
dotnet new arazor -n "$name" -o "$project" --no-update-check --debug:custom-hive "$hive"
for file in "$name.csproj" Program.cs App.cs MainWindow.cs MainView.arazor app.manifest; do
    [ -f "$project/$file" ] || { echo "the template did not make $file"; exit 1; }
done
if ! grep -qx "    <RootNamespace>Hello_Arazor</RootNamespace>" "$project/$name.csproj"; then
    echo "the namespace of the project is not the name made safe:"
    grep -n RootNamespace "$project/$name.csproj"; exit 1
fi
for file in Program.cs App.cs MainWindow.cs; do
    grep -qx "namespace Hello_Arazor;" "$project/$file" || {
        echo "$file does not say: namespace Hello_Arazor;"; exit 1
    }
done
if grep -rq "ArazorApp" "$project"; then
    echo "the template left its own name in the project:"
    grep -rn "ArazorApp" "$project"; exit 1
fi

# Built the way a user builds it, and with nothing to warn about: this is the first build of every Arazor project.
# In English, whatever the language of the machine: lines are read out of what it prints.
log="$scratch/build.log"
DOTNET_CLI_UI_LANGUAGE=en dotnet build "$project" -c Release -nologo > "$log" 2>&1 || { cat "$log"; exit 1; }
if grep -qE "(warning|error) [A-Z]+[0-9]+" "$log"; then
    echo "the project started from the template does not build cleanly:"
    grep -E "(warning|error) [A-Z]+[0-9]+" "$log"; exit 1
fi
grep -E "Warning\(s\)|Error\(s\)" "$log" | sed 's/^ */    /'

# The Arazor it was built with is the one packed in this run. MSBuild says which files it hands to the compiler,
# and the one for Arazor has to be the copy in the folder of this repository, not one from the global cache of the
# machine, where a published version may be. (NuGet looks in that folder first, which is why the copy is put there.)
runtime="$root/templates/obj/packages/arazor/$version/lib/net10.0/Arazor.Runtime.dll"
references="$(dotnet msbuild "$project/$name.csproj" -target:ResolveReferences -getItem:ReferencePath -nologo \
    | tr '\\' '/')"
# (grep without -q: it reads all of it, so that printf does not write into a pipe that was closed.)
if ! printf '%s' "$references" | grep -F "\"$runtime\"" > /dev/null; then
    echo "the project started from the template was not built with the Arazor $version packed in this run:"
    printf '%s' "$references" | grep -o '"[^"]*arazor/[^"]*"' | sed 's/^/    /'; exit 1
fi
grep -q "\"Arazor/$version\"" "$project/obj/project.assets.json" || {
    echo "the project started from the template did not get Arazor $version"; exit 1
}

# The tests of that application, started from the other template in the folder the application leaves for them
# (its project file leaves tests/ out of the application). They get Arazor.Testing from dist/nuget, the way the
# mapping above says, and Arazor with it: never what is published.
dotnet new arazor-tests -n "$name" -o "$project/tests" --no-update-check --debug:custom-hive "$hive"
for file in "$name.Tests/$name.Tests.csproj" "$name.Tests/HeadlessApp.cs" "$name.Tests/SmokeTests.cs"; do
    [ -f "$project/tests/$file" ] || { echo "the template did not make $file"; exit 1; }
done
grep -qx "namespace Hello_Arazor.Tests;" "$project/tests/$name.Tests/SmokeTests.cs" || {
    echo "the namespace of the tests is not the name made safe:"; grep -n namespace "$project/tests/$name.Tests/SmokeTests.cs"; exit 1
}
if grep -rq "ArazorApp" "$project/tests"; then
    echo "the template left its own name in the tests:"
    grep -rn "ArazorApp" "$project/tests"; exit 1
fi
# Run the way a user runs them: nothing to warn about, and the one test there is passes.
log="$scratch/tests.log"
DOTNET_CLI_UI_LANGUAGE=en dotnet test "$project/tests/$name.Tests/$name.Tests.csproj" > "$log" 2>&1 || { cat "$log"; exit 1; }
if grep -qE "(warning|error) [A-Z]+[0-9]+" "$log"; then
    echo "the tests started from the template do not run cleanly:"
    grep -E "(warning|error) [A-Z]+[0-9]+" "$log"; exit 1
fi
grep -q "\"Arazor.Testing/$version\"" "$project/tests/$name.Tests/obj/project.assets.json" || {
    echo "the tests started from the template did not get Arazor.Testing $version"; exit 1
}
if ! grep -q "Passed!" "$log"; then
    echo "the test the template comes with did not pass:"; tail -20 "$log"; exit 1
fi
echo "OK: $templates (and its tests)"

# The two application templates: a shell and a form. Each is started with a name containing a dash (the namespace has to
# be made safe), built with nothing to warn about, and its own test project is run.
check_template_app() {
    short="$1"; name="$2"; shift 2
    project="$scratch/$name"
    dotnet new "$short" -n "$name" -o "$project" --no-update-check --debug:custom-hive "$hive"
    for file in "$@"; do
        [ -f "$project/$file" ] || { echo "the $short template did not make $file"; exit 1; }
    done
    [ -f "$project/$name.csproj" ] || { echo "the $short template did not make $name.csproj"; exit 1; }
    testdir="$project/tests/$name.Tests"
    for file in "$testdir/$name.Tests.csproj" "$testdir/HeadlessApp.cs" "$testdir/SmokeTests.cs"; do
        [ -f "$file" ] || { echo "the $short template did not make $file"; exit 1; }
    done
    safe="$(printf '%s' "$name" | tr '-' '_')"
    grep -qx "namespace $safe;" "$project/App.cs" || { echo "$short: App.cs has no namespace $safe;"; exit 1; }
    grep -qx "namespace $safe.Tests;" "$project/tests/$name.Tests/SmokeTests.cs" || { echo "$short: the test namespace is not $safe.Tests;"; exit 1; }
    if grep -rq "ArazorApp" "$project"; then
        echo "the $short template left its own name in the project:"
        grep -rn "ArazorApp" "$project"; exit 1
    fi
    log="$scratch/$short-build.log"
    DOTNET_CLI_UI_LANGUAGE=en dotnet build "$project" -c Release -nologo > "$log" 2>&1 || { cat "$log"; exit 1; }
    if grep -qE "(warning|error) [A-Z]+[0-9]+" "$log"; then
        echo "the $short template does not build cleanly:"
        grep -E "(warning|error) [A-Z]+[0-9]+" "$log"; exit 1
    fi
    log="$scratch/$short-tests.log"
    DOTNET_CLI_UI_LANGUAGE=en dotnet test "$project/tests/$name.Tests/$name.Tests.csproj" > "$log" 2>&1 || { cat "$log"; exit 1; }
    if grep -qE "(warning|error) [A-Z]+[0-9]+" "$log"; then
        echo "the tests of $short do not run cleanly:"
        grep -E "(warning|error) [A-Z]+[0-9]+" "$log"; exit 1
    fi
    grep -q "Passed!" "$log" || { echo "the test of $short did not pass:"; tail -20 "$log"; exit 1; }
    grep -q "\"Arazor.Testing/$version\"" "$project/tests/$name.Tests/obj/project.assets.json" || {
        echo "the tests of $short did not get Arazor.Testing $version"; exit 1
    }
    echo "OK: $short ($name)"
}
check_template_app arazor-app "Hello-Shell" App.cs AppStore.arazor HomeView.arazor SettingsView.arazor MainView.arazor
check_template_app arazor-form "Hello-Form" App.cs Contact.cs AppStyles.arazor MainView.arazor
