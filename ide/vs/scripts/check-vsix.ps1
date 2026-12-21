<#
.SYNOPSIS
Checks a packed Arazor Visual Studio extension (.vsix) the way it will be installed.

.DESCRIPTION
Unpacks the package into a temporary folder and checks what is in it: the manifest and its assets, the MEF
component, both pkgdef files, the TextMate grammar and language configuration, the bundled language server and
that the server can be started from the unpacked copy. Also makes sure Visual Studio's own assemblies were not
packaged along with the extension.

  powershell -ExecutionPolicy Bypass -File ide\vs\scripts\check-vsix.ps1 -Vsix dist\arazor-vs-0.3.0.vsix

Exits 0 when everything is there, 1 otherwise.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$Vsix
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem

$vsixFull = (Resolve-Path -LiteralPath $Vsix).Path
$temp = Join-Path ([IO.Path]::GetTempPath()) ('arazor-vsix-check-' + [Guid]::NewGuid().ToString('N'))
[IO.Compression.ZipFile]::ExtractToDirectory($vsixFull, $temp)

function Require-File {
    param([string]$Relative)
    $path = Join-Path $temp $Relative
    if (-not (Test-Path -LiteralPath $path -PathType Leaf)) { throw "not in the package: $Relative" }
    return $path
}

try {
    # --- the manifest ---
    $manifestPath = Require-File 'extension.vsixmanifest'
    $manifest = [xml](Get-Content -LiteralPath $manifestPath -Raw)
    $ns = New-Object System.Xml.XmlNamespaceManager($manifest.NameTable)
    $ns.AddNamespace('v', 'http://schemas.microsoft.com/developer/vsx-schema/2011')

    $identity = $manifest.SelectSingleNode('/v:PackageManifest/v:Metadata/v:Identity', $ns)
    if (-not $identity) { throw 'the manifest has no Identity' }
    if (-not $identity.Publisher) { throw 'the manifest has no Publisher' }
    if ($identity.Version -notmatch '^\d+\.\d+\.\d+') { throw "unexpected version '$($identity.Version)' in the manifest" }

    $description = $manifest.SelectSingleNode('/v:PackageManifest/v:Metadata/v:Description', $ns)
    if (-not $description -or $description.InnerText.Length -lt 1 -or $description.InnerText.Length -gt 280) {
        throw 'the manifest Description has to be 1 to 280 characters; VsixPublisher refuses anything else (VsixPub0024)'
    }

    # What VsixPublisher is given on a version tag: the publish manifest names the listing and the overview file.
    $publishPath = Join-Path (Split-Path -Parent $PSScriptRoot) 'vs-publish.json'
    if (-not (Test-Path -LiteralPath $publishPath -PathType Leaf)) { throw "the publish manifest is missing: $publishPath" }
    $publish = Get-Content -LiteralPath $publishPath -Raw | ConvertFrom-Json
    if ($publish.publisher -ne $identity.Publisher) { throw "vs-publish.json is for publisher '$($publish.publisher)', not '$($identity.Publisher)'" }
    if ($publish.identity.internalName -notmatch '^[a-zA-Z0-9][a-zA-Z0-9-]*$' -or $publish.identity.internalName.Length -gt 63) {
        throw "vs-publish.json's identity.internalName '$($publish.identity.internalName)' is not one VsixPublisher accepts"
    }
    if (@($publish.categories).Count -lt 1 -or @($publish.categories).Count -gt 3) { throw 'vs-publish.json needs 1 to 3 categories' }
    $overview = Join-Path (Split-Path -Parent $publishPath) $publish.overview
    if (-not (Test-Path -LiteralPath $overview -PathType Leaf)) { throw "vs-publish.json's overview is not there: $($publish.overview)" }

    $targets = @($manifest.SelectNodes('/v:PackageManifest/v:Installation/v:InstallationTarget', $ns) | ForEach-Object { $_ })
    if ($targets.Count -eq 0) { throw 'the manifest has no InstallationTarget' }
    foreach ($target in $targets) {
        # 17.0 is the Visual Studio 2022 SDK the extension is built against; Visual Studio 2026 loads 17.x API
        # versions and evaluates the lower bound only.
        if ($target.Version -ne '[17.0,18.0)') { throw "an installation target is '$($target.Version)', not Visual Studio 2022 (17.0)" }
    }
    $skus = @($targets | ForEach-Object { $_.Id } | Sort-Object -Unique)
    foreach ($wanted in 'Microsoft.VisualStudio.Community', 'Microsoft.VisualStudio.Pro', 'Microsoft.VisualStudio.Enterprise') {
        if ($skus -notcontains $wanted) { throw "the manifest does not target $wanted" }
    }
    $architectures = @($targets | ForEach-Object { $_.ProductArchitecture } | Where-Object { $_ } | Sort-Object -Unique)
    foreach ($wanted in 'amd64', 'arm64') {
        if ($architectures -notcontains $wanted) { throw "the manifest does not target the $wanted architecture" }
    }

    $assets = @($manifest.SelectNodes('/v:PackageManifest/v:Assets/v:Asset', $ns) | ForEach-Object { $_ })
    $mef = @($assets | Where-Object { $_.Type -eq 'Microsoft.VisualStudio.MefComponent' })
    if ($mef.Count -ne 1) { throw "expected one MefComponent asset, found $($mef.Count)" }
    if ((Split-Path -Leaf $mef[0].Path) -ne 'Arazor.VisualStudio.dll') { throw "the MefComponent asset points at '$($mef[0].Path)'" }

    $packages = @($assets | Where-Object { $_.Type -eq 'Microsoft.VisualStudio.VsPackage' } | ForEach-Object { $_.Path })
    foreach ($expected in 'Arazor.VisualStudio.pkgdef', 'Arazor.pkgdef') {
        if ($packages -notcontains $expected) { throw "the manifest does not register $expected as a VsPackage asset" }
        Require-File $expected | Out-Null
    }
    foreach ($asset in ($assets | Where-Object { $_.Type -eq 'Microsoft.VisualStudio.VsPackage' })) {
        if ($asset.Path -notmatch '\.pkgdef$') { throw "a VsPackage asset is not a pkgdef: $($asset.Path)" }
    }

    # --- the MEF component and what it needs ---
    Require-File 'Arazor.VisualStudio.dll' | Out-Null
    Require-File 'arazor-language-configuration.json' | Out-Null
    Require-File 'Grammars\arazor.tmLanguage.json' | Out-Null
    Require-File 'Grammars\csharp.tmLanguage' | Out-Null
    Require-File 'LICENSE.txt' | Out-Null
    Require-File 'licenses\ICSharpCode.Decompiler.txt' | Out-Null

    # Visual Studio provides its own assemblies. A copy in the package can load in their place and break the editor.
    $rootAssemblies = @(Get-ChildItem -LiteralPath $temp -Filter '*.dll' -File | ForEach-Object { $_.Name })
    if ($rootAssemblies.Count -ne 1 -or $rootAssemblies[0] -ne 'Arazor.VisualStudio.dll') {
        throw "the package root holds other assemblies than the extension's own: $($rootAssemblies -join ', ')"
    }

    # --- the pkgdef files ---
    $textmate = Get-Content -LiteralPath (Join-Path $temp 'Arazor.pkgdef') -Raw
    foreach ($entry in @(
            '[$RootKey$\TextMate\Repositories]',
            '"Arazor"="$PackageFolder$\Grammars"',
            '[$RootKey$\Editors\{8B382828-6202-11d1-8870-0000f87579d2}\Extensions]',
            '"arazor"=dword:00000028',
            '[$RootKey$\TextMate\LanguageConfiguration\GrammarMapping]',
            '"source.arazor"="$PackageFolder$\arazor-language-configuration.json"',
            '[$RootKey$\TextMate\LanguageConfiguration\ContentTypeMapping]',
            '"arazor"="$PackageFolder$\arazor-language-configuration.json"'
        )) {
        if (-not $textmate.Contains($entry)) { throw "Arazor.pkgdef does not contain: $entry" }
    }
    $packageDef = Get-Content -LiteralPath (Join-Path $temp 'Arazor.VisualStudio.pkgdef') -Raw
    if (-not $packageDef.Contains('Arazor.VisualStudio.ArazorPackage')) { throw 'the generated pkgdef does not hold the Arazor package' }
    if (-not $packageDef.Contains('[$RootKey$\Menus]') -or -not $packageDef.Contains('Menus.ctmenu')) {
        throw 'the generated pkgdef does not register the command table (Menus.ctmenu)'
    }
    if (-not $packageDef.Contains('ToolsOptionsPages\Arazor\General')) {
        throw 'the generated pkgdef does not register the Arazor options page'
    }

    # --- the TextMate grammar and language configuration ---
    $grammar = Get-Content -LiteralPath (Join-Path $temp 'Grammars\arazor.tmLanguage.json') -Raw | ConvertFrom-Json
    if ($grammar.scopeName -ne 'source.arazor') { throw "the grammar's scope is '$($grammar.scopeName)', not source.arazor" }
    if (@($grammar.fileTypes) -notcontains 'arazor') { throw "the grammar's fileTypes does not hold arazor" }
    if (-not $grammar.patterns -or -not $grammar.repository) { throw 'the grammar has no patterns or no repository' }

    # The C# grammar of the editor is in another TextMate repository, which Visual Studio cannot include rules
    # from. The package bundles a copy under its own scope; every source.cs.arazor#rule the Arazor grammar
    # includes has to exist in that copy.
    $grammarText = Get-Content -LiteralPath (Join-Path $temp 'Grammars\arazor.tmLanguage.json') -Raw
    if ($grammarText -match 'source\.cs#') { throw "a rule of the grammar is included from the editor's source.cs, outside this package" }
    $csharpPath = Join-Path $temp 'Grammars\csharp.tmLanguage'
    $csharpText = Get-Content -LiteralPath $csharpPath -Raw
    if (-not $csharpText.Contains('<string>source.cs.arazor</string>')) { throw 'the bundled C# grammar is not named source.cs.arazor' }
    if ($csharpText.Contains('<key>fileTypes</key>')) { throw 'the bundled C# grammar claims file types (it is only for embedding)' }
    [xml]$csharp = $csharpText
    $dict = $csharp.plist.dict
    $repository = $null
    for ($i = 0; $i -lt $dict.ChildNodes.Count; $i += 2) {
        if ($dict.ChildNodes[$i].Name -eq 'key' -and $dict.ChildNodes[$i].InnerText -eq 'repository') {
            $repository = $dict.ChildNodes[$i + 1]
            break
        }
    }
    if (-not $repository) { throw 'the bundled C# grammar has no repository' }
    $rules = @()
    for ($i = 0; $i -lt $repository.ChildNodes.Count; $i += 2) { $rules += $repository.ChildNodes[$i].InnerText }
    $included = [regex]::Matches($grammarText, 'source\.cs\.arazor#([A-Za-z0-9_-]+)') | ForEach-Object { $_.Groups[1].Value } | Sort-Object -Unique
    if (@($included).Count -eq 0) { throw 'the Arazor grammar includes no rule of the bundled C# grammar' }
    foreach ($rule in $included) {
        if ($rules -notcontains $rule) { throw "the Arazor grammar includes source.cs.arazor#$rule, which the bundled C# grammar does not have" }
    }

    $configuration = Get-Content -LiteralPath (Join-Path $temp 'arazor-language-configuration.json') -Raw | ConvertFrom-Json
    if (-not $configuration.brackets -or -not $configuration.autoClosingPairs) { throw 'the language configuration has no brackets or no autoClosingPairs' }

    # --- the server, run from the unpacked package itself ---
    Require-File 'server\Arazor.LanguageServer.dll' | Out-Null
    Require-File 'server\Arazor.LanguageServer.runtimeconfig.json' | Out-Null
    $runtime = Get-Content -LiteralPath (Join-Path $temp 'server\Arazor.LanguageServer.runtimeconfig.json') -Raw | ConvertFrom-Json
    # The server is built for .NET 10 or newer (and rolls forward to whatever newer runtime is installed).
    if ($runtime.runtimeOptions.tfm -notmatch '^net(\d+)\.0$') { throw "unexpected language server target framework: $($runtime.runtimeOptions.tfm)" }
    if ([int]$Matches[1] -lt 10) { throw "the packaged language server targets $($runtime.runtimeOptions.tfm), not .NET 10 or newer" }

    $serverVersion = & dotnet (Join-Path $temp 'server\Arazor.LanguageServer.dll') --version 2>&1
    if ($LASTEXITCODE -ne 0) { throw "the packaged language server did not start: $serverVersion" }
    if (-not ($serverVersion -match '^\d+\.\d+')) { throw "the packaged language server printed no version: $serverVersion" }

    Write-Host "checked: $vsixFull"
    Write-Host "  version $($identity.Version), $($rootAssemblies.Count) root assembly, $($assets.Count) assets, language server $serverVersion"
}
finally {
    if (Test-Path -LiteralPath $temp) { Remove-Item -LiteralPath $temp -Recurse -Force }
}
