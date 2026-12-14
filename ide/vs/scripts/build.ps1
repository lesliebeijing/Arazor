<#
.SYNOPSIS
Publishes the Arazor language server into the Visual Studio extension and packs the extension as a .vsix.

.DESCRIPTION
Windows only: a Visual Studio extension is built with the VSSDK build tools and installs only in Visual Studio.
Run from anywhere; paths are resolved from this script.

  powershell -ExecutionPolicy Bypass -File ide\vs\scripts\build.ps1
  powershell -ExecutionPolicy Bypass -File ide\vs\scripts\build.ps1 -NoPack

-NoPack publishes and builds the .vsix in the project's bin folder and copies it to dist\ without running
scripts\check-vsix.ps1 on it. The language server is published into Arazor.VisualStudio\server (not kept in git).

Visual Studio 2026 is needed for its C# TextMate grammar: a copy of csharp.tmLanguage is bundled into the
extension (Grammars\csharp.tmLanguage, scope source.cs.arazor) so that the Arazor grammar can include its rules
inside the same TextMate repository. Set ARAZOR_VS_CSHARP_GRAMMAR to another csharp.tmLanguage to override it.
#>
[CmdletBinding()]
param(
    [string]$Configuration = 'Release',
    [switch]$NoPack
)

$ErrorActionPreference = 'Stop'
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$root = (Resolve-Path (Join-Path $here '..\..\..')).Path
$project = Join-Path $root 'ide\vs\Arazor.VisualStudio'
$server = Join-Path $project 'server'

function Invoke-DotNet {
    param([string[]]$Arguments)
    & dotnet @Arguments
    if ($LASTEXITCODE -ne 0) { throw "dotnet $($Arguments[0]) failed with exit code $LASTEXITCODE" }
}

function Find-CSharpGrammar {
    if ($env:ARAZOR_VS_CSHARP_GRAMMAR) {
        if (Test-Path -LiteralPath $env:ARAZOR_VS_CSHARP_GRAMMAR -PathType Leaf) { return $env:ARAZOR_VS_CSHARP_GRAMMAR }
        throw "ARAZOR_VS_CSHARP_GRAMMAR points at a file that does not exist: $env:ARAZOR_VS_CSHARP_GRAMMAR"
    }

    $relative = 'Common7\IDE\CommonExtensions\Microsoft\TextMate\Starterkit\Extensions\csharp\Syntaxes\csharp.tmLanguage'
    $vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
    if (Test-Path -LiteralPath $vswhere -PathType Leaf) {
        $roots = @(& $vswhere -products * -version '[18.0,19.0)' -property installationPath 2>$null)
        foreach ($vs in $roots) {
            $candidate = Join-Path $vs $relative
            if (Test-Path -LiteralPath $candidate -PathType Leaf) { return $candidate }
        }
    }

    # vswhere is not there (a very unusual install): look in the usual place of the Community edition.
    $usual = Join-Path ${env:ProgramFiles} ('Microsoft Visual Studio\18\Community\' + $relative)
    if (Test-Path -LiteralPath $usual -PathType Leaf) { return $usual }
    return $null
}

function Write-CSharpGrammar {
    param([string]$Source, [string]$Destination)

    $text = [IO.File]::ReadAllText($Source)
    $text = $text.Replace('<string>source.cs</string>', '<string>source.cs.arazor</string>')
    $text = [regex]::Replace($text, '<key>name</key>\s*<string>C#</string>', "<key>name</key>`n    <string>C# (Arazor)</string>")
    # It is not the grammar of .cs files here: it is only included by the Arazor grammar by its scope name.
    $text = [regex]::Replace($text, '<key>fileTypes</key>\s*<array>.*?</array>', '', [Text.RegularExpressions.RegexOptions]::Singleline)
    $text = [regex]::Replace($text, '<key>uuid</key>\s*<string>[^<]+</string>', '', [Text.RegularExpressions.RegexOptions]::Singleline)
    if (-not $text.Contains('<string>source.cs.arazor</string>')) {
        throw "the C# TextMate grammar at $Source has no source.cs scope on the form this script expects"
    }
    if ($text.Contains('<key>fileTypes</key>')) {
        throw "could not take fileTypes out of the C# TextMate grammar at $Source"
    }
    [IO.File]::WriteAllText($Destination, $text, (New-Object Text.UTF8Encoding($false)))
}

Push-Location $root
try {
    if (Test-Path -LiteralPath $server) { Remove-Item -LiteralPath $server -Recurse -Force }

    Write-Host "publishing the language server ($Configuration)..."
    Invoke-DotNet @('publish', 'src\Arazor.LanguageServer', '-c', $Configuration, '-o', $server, '--nologo', '-v:q')
    if (-not (Test-Path -LiteralPath (Join-Path $server 'Arazor.LanguageServer.dll'))) {
        throw "the published language server is missing from $server"
    }

    $csharpGrammar = Find-CSharpGrammar
    if (-not $csharpGrammar) {
        throw "Visual Studio 2026's C# TextMate grammar (csharp.tmLanguage) was not found. Install Visual Studio 2026, or set ARAZOR_VS_CSHARP_GRAMMAR to the file."
    }
    Write-Host "bundling the C# TextMate grammar from $csharpGrammar..."
    Write-CSharpGrammar -Source $csharpGrammar -Destination (Join-Path $project 'Grammars\csharp.tmLanguage')

    Write-Host "building the Visual Studio extension ($Configuration)..."
    Invoke-DotNet @('build', $project, '-c', $Configuration, '--nologo', '-v:q')

    $vsix = Join-Path $project "bin\$Configuration\net472\Arazor.VisualStudio.vsix"
    if (-not (Test-Path -LiteralPath $vsix)) { throw "the build did not produce $vsix" }

    $csproj = [xml](Get-Content -LiteralPath (Join-Path $project 'Arazor.VisualStudio.csproj') -Raw)
    $version = [string]($csproj.Project.PropertyGroup | Where-Object { $_.Version } | Select-Object -First 1).Version
    if (-not $version) { throw 'the version is missing from Arazor.VisualStudio.csproj' }

    $dist = Join-Path $root 'dist'
    New-Item -ItemType Directory -Force -Path $dist | Out-Null
    $target = Join-Path $dist "arazor-vs-$version.vsix"
    Copy-Item -LiteralPath $vsix -Destination $target -Force

    if (-not $NoPack) {
        & (Join-Path $here 'check-vsix.ps1') -Vsix $target
        if ($LASTEXITCODE -ne 0) { throw 'the package check failed' }
    }

    Write-Host "packed: $target"
}
finally {
    Pop-Location
}
