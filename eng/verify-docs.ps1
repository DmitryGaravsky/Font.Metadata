#Requires -Version 7.0
[CmdletBinding()]
param(
    [string] $Root = (Split-Path $PSScriptRoot -Parent),
    [string[]] $Files
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$Root = (Resolve-Path -LiteralPath $Root).ProviderPath
if(!$PSBoundParameters.ContainsKey('Files')) {
    # Include new documents during local review, but never satisfy links with ignored build output.
    $Files = git -C $Root -c core.quotePath=false ls-files --cached --others --exclude-standard
    if($LASTEXITCODE -ne 0) {
        throw 'Cannot enumerate repository files.'
    }
}

# Load PowerShell's Markdown parser and select GitHub heading IDs instead of the cmdlet defaults.
$null = ConvertFrom-Markdown -InputObject 'load'
$builder = [Markdig.MarkdownPipelineBuilder]::new()
$null = [Markdig.MarkdownExtensions]::UsePipeTables($builder)
$null = [Markdig.MarkdownExtensions]::UseAutoIdentifiers($builder, 'GitHub')
$pipeline = $builder.Build()
$paths = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
$anchors = [Collections.Generic.Dictionary[string,object]]::new([StringComparer]::Ordinal)
$links = [Collections.Generic.List[object]]::new()
foreach($file in $Files) {
    $fullPath = Join-Path $Root $file
    if(![IO.File]::Exists($fullPath)) {
        continue
    }
    $path = $file
    while($paths.Add($path) -and $path.Contains('/')) {
        $path = $path.Substring(0, $path.LastIndexOf('/'))
    }
    if(!$file.EndsWith('.md', [StringComparison]::OrdinalIgnoreCase)) {
        continue
    }
    $ids = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    $anchors[$file] = $ids
    $document = [Markdig.Markdown]::Parse([IO.File]::ReadAllText($fullPath), $pipeline, $null)
    foreach($node in [Markdig.Syntax.MarkdownObjectExtensions]::Descendants($document)) {
        if($node -is [Markdig.Syntax.HeadingBlock]) {
            $null = $ids.Add([Markdig.Renderers.Html.HtmlAttributesExtensions]::GetAttributes($node).Id)
        } elseif($node -is [Markdig.Syntax.Inlines.LinkInline] -and $node.Url -notmatch '^([a-z][a-z0-9+.-]*:|//)') {
            $links.Add([pscustomobject]@{ File = $file; Line = $node.Line + 1; Url = $node.Url })
        }
    }
}
if(!$anchors.Count) {
    throw 'No Markdown documents found.'
}

$errorsFound = [Collections.Generic.List[string]]::new()
foreach($link in $links) {
    $location = "$($link.File):$($link.Line) [$($link.Url)]"
    $parts = $link.Url.Split('#', 2)
    $path = [Uri]::UnescapeDataString($parts[0].Split('?', 2)[0])
    $target = $link.File
    if($path) {
        if($path.StartsWith('/') -or $path.Contains('\')) {
            $errorsFound.Add("$location Use a repository-relative path with forward slashes.")
            continue
        }
        # Resolve URL segments ordinally on every host, including case-insensitive Windows.
        $segments = [Collections.Generic.List[string]]::new()
        $relative = $link.File.Substring(0, $link.File.LastIndexOf('/') + 1) + $path
        foreach($segment in $relative.Split('/')) {
            if($segment -eq '' -or $segment -eq '.') {
                continue
            }
            if($segment -eq '..' -and $segments.Count -gt 0 -and $segments[-1] -ne '..') {
                $segments.RemoveAt($segments.Count - 1)
            } else {
                $segments.Add($segment)
            }
        }
        $target = if($segments.Count) { $segments -join '/' } else { '.' }
    }
    if($target -ne '.' -and !$paths.Contains($target)) {
        $errorsFound.Add("$location Missing target or incorrect case: $target")
        continue
    }
    if($parts.Length -eq 2 -and $parts[1]) {
        $readme = if($target -eq '.') { 'README.md' } else { "$target/README.md" }
        if($anchors.ContainsKey($readme)) {
            $target = $readme
        }
        if(!$anchors.ContainsKey($target)) {
            continue
        }
        $id = [Uri]::UnescapeDataString($parts[1])
        if(!$anchors[$target].Contains($id)) {
            $errorsFound.Add("$location Missing heading in $target")
        }
    }
}
if($errorsFound.Count) {
    throw ($errorsFound -join [Environment]::NewLine)
}
Write-Host "Checked $($links.Count) local links in $($anchors.Count) Markdown files."
