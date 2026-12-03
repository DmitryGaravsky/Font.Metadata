#Requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $RunDirectory,
    [Parameter(Mandatory)] [string] $Version
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$root = Split-Path $PSScriptRoot -Parent
$run = (Resolve-Path -LiteralPath $RunDirectory).ProviderPath
$work = Join-Path $run ('examples-' + [Guid]::NewGuid().ToString('N'))
$snippets = Join-Path $work 'snippets'
$example = Join-Path $work 'font-sca'
$null = [IO.Directory]::CreateDirectory($snippets)
$null = [IO.Directory]::CreateDirectory($example)

# Keep each fence intact. Map compiler errors back to the first line after its opening fence.
$count = 0
foreach($file in (& (Join-Path $PSScriptRoot 'get-repository-files.ps1') -Root $root)) {
    $path = Join-Path $root $file
    if(!$file.EndsWith('.md', [StringComparison]::OrdinalIgnoreCase) -or ![IO.File]::Exists($path)) {
        continue
    }
    $markdown = ConvertFrom-Markdown -LiteralPath $path
    $before = $count
    foreach($node in [Markdig.Syntax.MarkdownObjectExtensions]::Descendants($markdown.Tokens)) {
        if($node -isnot [Markdig.Syntax.FencedCodeBlock] -or $node.Info -notin @('csharp', 'cs', 'c#')) {
            continue
        }
        $line = $node.Line + 2
        $count++
        $source = "#line $line `"$path`"`n" + $node.Lines.ToString() + "`n"
        [IO.File]::WriteAllText((Join-Path $snippets "Example$count.cs"), $source)
    }
    if($count -gt $before) {
        Write-Host "Found $($count - $before) C# examples in $file."
    }
}
if(!$count) {
    throw 'No fenced C# examples found in repository Markdown.'
}

# Keep the standalone example's bin, obj and package selection untouched.
$original = Join-Path $root 'docs/examples/font-sca'
Copy-Item -Path (Join-Path $original '*.cs') -Destination $example
$project = Join-Path $example 'FontSca.csproj'
[xml] $candidate = Get-Content -LiteralPath (Join-Path $original 'FontSca.csproj') -Raw
foreach($reference in $candidate.Project.ItemGroup.PackageReference) {
    if($reference.Include -in 'Font.Metadata', 'Font.Metadata.Spdx') {
        $reference.Version = "[$Version]"
    }
}
$candidate.Save($project)
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'MarkdownExamples.targets') -Destination (Join-Path $example 'Directory.Build.targets')
$config = Join-Path $run 'NuGet.Config'
$packages = Join-Path $run 'packages'
& dotnet restore $project --configfile $config --packages $packages
if($LASTEXITCODE -ne 0) {
    throw 'Example restore from the isolated package feed failed.'
}
& dotnet build $project -c Release --no-restore
if($LASTEXITCODE -ne 0) {
    throw 'CycloneDX or Markdown example compilation failed.'
}
foreach($index in 1..$count) {
    if(![IO.File]::Exists((Join-Path $example "obj/Release/net10.0/Example$index.dll"))) {
        throw "Missing compiler output for Markdown example $index."
    }
}
$output = Join-Path $example 'bin/Release/net10.0'
$deps = Get-Content -LiteralPath (Join-Path $output 'FontSca.deps.json') -Raw | ConvertFrom-Json -AsHashtable
foreach($id in 'Font.Metadata', 'Font.Metadata.Spdx') {
    $key = "$id/$Version"
    $package = [IO.File]::OpenRead((Join-Path $run "feed/$id.$Version.nupkg"))
    try {
        $expected = 'sha512-' + [Convert]::ToBase64String([Security.Cryptography.SHA512]::HashData($package))
    } finally {
        $package.Dispose()
    }
    if(!$deps.libraries.ContainsKey($key) -or $deps.libraries[$key].sha512 -cne $expected) {
        throw "The example did not resolve the local $key package."
    }
}
Write-Host "Compiled $count independent Markdown examples against local packages $Version."

function Read-Property($Component, [string] $Name) {
    $values = @($Component.properties | Where-Object name -CEQ "font-metadata:sca:v1:$Name")
    if($values.Count -ne 1) {
        throw "Expected one $Name property on $($Component.'bom-ref')."
    }
    return ($values[0].value | ConvertFrom-Json -AsHashtable)
}
function Assert-FileHash($Component, [string] $Path) {
    $hash = (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash
    if($Component.hashes.Count -ne 1 -or $Component.hashes[0].alg -cne 'SHA-256' -or $Component.hashes[0].content -ine $hash) {
        throw "Incorrect CycloneDX file hash for $Path."
    }
}

# Exercise partial recovery and an explicitly face-bound document without downloading fonts.
$font = Join-Path $root 'docs/examples/Recovery.eot'
$license = Join-Path $work 'LICENSE.txt'
$manifest = Join-Path $work 'manifest.json'
[IO.File]::WriteAllText($license, "SPDX-License-Identifier: MIT`n")
[IO.File]::WriteAllText($manifest, @'
{
  "fontIdentity": "Recovery.eot",
  "documents": [{
    "path": "LICENSE.txt",
    "kind": "license",
    "bindings": [{ "scope": "face", "faceSource": "eotEudc", "faceIndex": 1 }]
  }]
}
'@)
$json = & dotnet (Join-Path $output 'FontSca.dll') $font $manifest
if($LASTEXITCODE -ne 0) {
    throw "CycloneDX example exited with code $LASTEXITCODE."
}
$text = $json -join "`n"
[IO.File]::WriteAllText((Join-Path $work 'recovery.bom.json'), $text)
$bom = $text | ConvertFrom-Json -AsHashtable
if($bom.bomFormat -cne 'CycloneDX' -or $bom.specVersion -cne '1.6' -or $bom.version -ne 1 -or
    $bom.'$schema' -cne 'https://cyclonedx.org/schema/bom-1.6.schema.json' -or $bom.components.Count -ne 2) {
    throw 'Expected a CycloneDX 1.6 BOM with a font and a document.'
}
$container, $document = $bom.components
Assert-FileHash $container $font
Assert-FileHash $document $license
$inspection = Read-Property $container 'inspection'
if($container.type -cne 'file' -or $container.'bom-ref' -cne 'font' -or $container.components.Count -ne 2 -or $inspection.status -cne 'partial' -or
    $inspection.diagnostics[0].code -cne 'FM_INVALID_DIRECTORY' -or $inspection.diagnostics[0].faceIndex -ne 0) {
    throw 'The CycloneDX example lost the partial inspection or its diagnostic.'
}
$main, $recovered = $container.components
$names = Read-Property $recovered 'name-source'
if($main.type -cne 'data' -or $main.'bom-ref' -cne 'font:face:eotMain:0' -or (Read-Property $main 'name-source').nameTableStatus -cne 'notRead' -or
    $recovered.type -cne 'data' -or $recovered.'bom-ref' -cne 'font:face:eotEudc:1' -or $names.nameTableStatus -cne 'complete') {
    throw 'The CycloneDX example lost the main placeholder or recovered name evidence.'
}
if($names.records.Count -ne 1 -or $names.records[0].index -ne 1 -or $names.records[0].nameId -ne 13 -or
    $names.records[0].value -cne 'MIT' -or $names.hints[0].identifier -cne 'MIT' -or $names.hints[0].recordIndex -ne 1) {
    throw 'The MIT hint must refer to the original license record.'
}
$source = Read-Property $document 'document-source'
$binding = $source.bindings[0]
$finding = $source.evidence[0]
if($document.type -cne 'file' -or $document.'bom-ref' -cne 'document:0' -or $binding.targetRef -cne $recovered.'bom-ref' -or
    $binding.scope.kind -cne 'face' -or $binding.scope.faceSource -cne 'eotEudc' -or $binding.scope.faceIndex -ne 1 -or
    $finding.bindingIndexes.Count -ne 1 -or $finding.bindingIndexes[0] -ne 0) {
    throw 'The CycloneDX document evidence does not resolve to the recovered face.'
}
if($source.text -cne [IO.File]::ReadAllText($license) -or $finding.expressionText -cne 'MIT' -or
    $source.text.Substring($finding.expressionStart, $finding.expressionLength) -cne 'MIT') {
    throw 'The SPDX expression must match its span in the original document.'
}
foreach($component in @($container, $main, $recovered, $document)) {
    if($component.ContainsKey('licenses') -or ($component.ContainsKey('evidence') -and $component.evidence.ContainsKey('licenses'))) {
        throw 'The example must keep source claims separate from license conclusions.'
    }
}
Write-Host "CycloneDX recovery and document evidence verified in $work."
