#Requires -Version 7.0
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$verify = Join-Path $PSScriptRoot 'verify-docs.ps1'
$root = Join-Path $PSScriptRoot ("../artifacts/docs-tests/" + [Guid]::NewGuid().ToString('N'))
$null = [IO.Directory]::CreateDirectory((Join-Path $root 'docs'))
$files = @('README.md', 'docs/README.md', 'docs/sample file.txt')
$source = Join-Path $root 'README.md'
[IO.File]::WriteAllText((Join-Path $root 'docs/sample file.txt'), 'example')
[IO.File]::WriteAllText((Join-Path $root 'ignored.txt'), 'outside the file list')
[IO.File]::WriteAllText((Join-Path $root 'docs/README.md'), @'
# API 1.3.0
## Read `A.B` & *Café*
## Read `A.B` & *Café*
[Back](../README.md#start)
'@)
[IO.File]::WriteAllText($source, @'
# Start
[Section](docs/README.md#api-130) and [directory](docs/#api-130).
[Repeated heading][ref]

[ref]: docs/README.md#read-ab--caf%C3%A9-1

| Example |
| --- |
| [File](docs/sample%20file.txt?raw=true "title") |

[External](https://example.invalid/) and `[literal](absent.md)`.

```text
[example](absent.md)
```
'@)
& $verify -Root $root -Files $files

[IO.File]::WriteAllText($source, @'
# Start
[Wrong case](Docs/README.md)
[Missing heading](#absent)
[Wrong document](docs/README.md#start)
![Missing image](absent.png)
[Ignored](ignored.txt)
[Outside](../outside.md)
'@)
$failure = ''
try {
    & $verify -Root $root -Files $files
} catch {
    $failure = $_.Exception.Message
}
foreach($expected in @(
    'README.md:2 [Docs/README.md] Missing target',
    'README.md:3 [#absent] Missing heading',
    'README.md:4 [docs/README.md#start] Missing heading',
    'README.md:5 [absent.png] Missing target',
    'README.md:6 [ignored.txt] Missing target',
    'README.md:7 [../outside.md] Missing target'
)) {
    if(!$failure.Contains($expected, [StringComparison]::Ordinal)) {
        throw "Expected '$expected' in documentation diagnostics. Received '$failure'."
    }
}
Write-Host 'Documentation link tests passed.'
