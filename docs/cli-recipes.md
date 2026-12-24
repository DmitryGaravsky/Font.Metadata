# CLI recipes

Use `Font.Metadata.Tool` to inspect font files from a terminal, a script or CI. The command is `font-metadata`; the supported containers are TrueType/OpenType, TTC/OTC, WOFF, WOFF2 and EOT. See the [CLI reference](cli.md) for the exact argument and report contracts.

Inspection runs offline without installing fonts or loading a rendering engine. The tool uses the same parser as the library, preserving readable metadata from damaged inputs and linking license hints to their source records.

| Task | Recipe |
| --- | --- |
| Identify fonts and collection faces | [Names and attribution](#inspect-names-and-attribution) |
| Collect declared licenses for review | [License evidence](#collect-license-evidence) |
| Read embedding flags from their original sources | [Inspect raw fsType](#inspect-raw-fstype) |
| Inventory font assets in a repository | [Directory inventory](#inventory-a-directory-with-powershell) |
| Integrate extracted facts into another system | [Read JSON](#read-a-json-report-in-powershell) |
| Investigate incomplete metadata | [Damaged inputs](#inspect-damaged-or-unrecognized-inputs) |
| Check extraction in a build pipeline | [CI](#use-a-pinned-tool-in-ci) |

Replace sample filenames with your files. Shell-neutral command blocks use ordinary arguments; the directory/report recipes require PowerShell 7 and the stdin/CI recipes use Bash. Replace `<version>` and `<feed>` placeholders before running commands.

## Install the tool

Use the .NET 10 SDK for `dotnet tool` installation and restore. Execution requires the .NET 10 runtime, which the SDK includes. The package supports Windows, Linux and macOS and includes the reader, SPDX adapter and offline SPDX runtime dependency.

In the published-package examples, replace `<version>` with an available release version, including its prerelease suffix when applicable. For 1.3.1 distribution status, check the [tool registry](https://www.nuget.org/packages/Font.Metadata.Tool/) and [GitHub Releases](https://github.com/DmitryGaravsky/Font.Metadata/releases). Use the source-build recipe to try a checkout.

### Global command

```shell
dotnet tool install --global Font.Metadata.Tool --version <version>
font-metadata --version
font-metadata inspect Example.ttf
```

The .NET global tools directory must be on `PATH`. To change the installed version:

```shell
dotnet tool update --global Font.Metadata.Tool --version <version>
```

### Repository-local command

Run in the consuming repository. Create a manifest only if it does not already have one:

```shell
dotnet new tool-manifest --output .config
dotnet tool install --local Font.Metadata.Tool --version <version>
dotnet tool run font-metadata -- inspect Example.ttf
```

Include `.config/dotnet-tools.json` in version control to share the selected version. On another checkout or in CI, restore it and run from within the manifest's scope:

```shell
dotnet tool restore
dotnet tool run font-metadata -- inspect Example.ttf --format json
```

For a private or local package feed, add `--add-source <feed>` to install/restore, or configure the source in the consuming repository's `NuGet.Config`. A manifest records the package version, not the feed contents; that version must remain available to other machines.

### Build and install from source

Run these commands in PowerShell 7 from the Font.Metadata repository root. Start with new package and tool directories. The [version script](../eng/get-version.ps1) reads the version from [Directory.Build.props](../Directory.Build.props) so the build and installation use the same version.

```powershell
$version = & ./eng/get-version.ps1
& ./eng/verify.ps1 -Version $version -PackageDirectory artifacts/local-packages
dotnet tool install Font.Metadata.Tool --tool-path artifacts/local-tool --source artifacts/local-packages --version $version
./artifacts/local-tool/font-metadata --version
./artifacts/local-tool/font-metadata inspect Example.woff2 --format json
```

The version before any `+` in the CLI output should match `$version`. A source build can append the Git commit after `+`. The .NET 10 SDK's `--source` option selects the local feed exclusively. Use a fresh NuGet package cache when comparing builds that share a version.

To install from a downloaded tool `.nupkg`, put it in a directory and pass that directory to `--source`. For a manifest-installed tool, use `dotnet tool run font-metadata --` in place of `font-metadata` in the recipes below. For a custom tool directory, use its absolute executable path so it resolves when a recipe changes directories.

Source builds restore Spdx.Expressions 1.2.0 from nuget.org. See [SPDX dependency verification](spdx.md#build-and-verification).

See Microsoft's documentation for [tool installation](https://learn.microsoft.com/en-us/dotnet/core/tools/dotnet-tool-install) and [local tool invocation](https://learn.microsoft.com/en-us/dotnet/core/tools/dotnet-tool-run).

## Reproduce the Liberation Sans report

Use PowerShell 7.4 or later for byte-preserving native stdout redirection and `font-metadata` 1.3.1. The example uses Liberation Sans Regular as distributed in [Apache PDFBox 3.0.3 on Maven Central](https://central.sonatype.com/artifact/org.apache.pdfbox/pdfbox/3.0.3). It extracts the published JAR member as-is and checks the SHA-256 of both the archive and the font. The CLI receives the basename so `source.path` in the [reference report](examples/cli-liberation-sans.json) is independent of the working directory. The final step normalizes line endings to match the repository copy.

```powershell
$work = New-Item -ItemType Directory -Force artifacts/inspect-liberation-sans
$jar = Join-Path $work.FullName 'pdfbox-3.0.3.jar'
Invoke-WebRequest 'https://repo.maven.apache.org/maven2/org/apache/pdfbox/pdfbox/3.0.3/pdfbox-3.0.3.jar' -OutFile $jar -ErrorAction Stop
if ((Get-FileHash $jar -Algorithm SHA256).Hash -ne '5BE38D2EC81691B05D535EB720DE4DC566C5D07E5A04731FA00668D153A8B4A6') {
    throw 'Unexpected PDFBox archive SHA-256.'
}
$font = Join-Path $work.FullName 'LiberationSans-Regular.ttf'
$zip = [IO.Compression.ZipFile]::OpenRead($jar)
try {
    $member = $zip.GetEntry('org/apache/pdfbox/resources/ttf/LiberationSans-Regular.ttf')
    [IO.Compression.ZipFileExtensions]::ExtractToFile($member, $font, $true)
} finally {
    $zip.Dispose()
}
if ((Get-FileHash $font -Algorithm SHA256).Hash -ne '76D04C18EA243F426B7DE1F3AD208E927008F961DC5945E5AAD352D0DFDE8EE8') {
    throw 'Unexpected Liberation Sans SHA-256.'
}
Push-Location $work.FullName
try {
    font-metadata inspect LiberationSans-Regular.ttf --format json --include-name-records --include-table-inventory --include-variation-axes --include-unicode-coverage --license-evidence > cli-liberation-sans.json
    if ($LASTEXITCODE -ne 0) { throw "Unexpected inspection exit code $LASTEXITCODE." }
} finally {
    Pop-Location
}
$report = Join-Path $work.FullName 'cli-liberation-sans.json'
$json = [IO.File]::ReadAllText($report)
[IO.File]::WriteAllText($report, $json.Replace("`r`n", "`n"))
```

The expected report has one complete face. Its `licenseEvidence.nameSources` records contain the embedded SIL Open Font License indication. For the same font with scoped evidence from the JAR's LICENSE and NOTICE, see the [CycloneDX example](examples/font-sca/README.md#reproduce-with-pdfbox-303).

### Reproduce a potential conflict

In the same working directory as the extracted font, create a synthetic declaration and bind it to face 0:

```powershell
Set-Content Demo-LICENSE.txt 'SPDX-License-Identifier: MIT' -Encoding utf8NoBOM
font-metadata inspect LiberationSans-Regular.ttf --format json --license-evidence --license-document license face:container:0 all Demo-LICENSE.txt > conflict.json
```

The report contains two potential conflicts, one for each `OFL-1.1` hint from the Macintosh and Windows name records paired with the same synthetic `MIT` declaration. Each pair points to its original evidence. This command exits 0. The synthetic declaration demonstrates conflict reporting and has no licensing authority over the font.

## Inspect names and attribution

```shell
font-metadata inspect Example.ttf
font-metadata inspect One.ttf Two.woff2 --include-name-records
font-metadata inspect Collection.ttc --format json
font-metadata inspect -- "-font.ttf"
```

Plain output shows preferred names, version, attribution, vendor ID, raw embedding flags, table statuses and diagnostics. `--include-name-records` adds all available decoded name records, including duplicates and unknown IDs. Collections retain individual faces and their original indexes. `--` makes subsequent arguments literal filenames.

## Collect license evidence

```shell
font-metadata inspect Example.woff2 --format json --analyze-licenses > font-licenses.json
```

`licenseDescription` and `licenseUrl` are ordinary metadata available without analysis. `--analyze-licenses` adds per-face hints with identifiers, matching rules and complete source records. Add `--include-name-records` to retain all available name records as well.

To parse SPDX expressions in decoded license description records, add `--analyze-spdx`. This option can be used on its own or alongside `--analyze-licenses`. The JSON report links each recognized declaration to its source record and includes the parse and validation results. See [SPDX expression analysis](spdx.md).

```shell
font-metadata inspect Example.woff2 --format json --analyze-spdx
```

Inspect `licenseAnalysis.isSourceComplete` and the face's `nameTableStatus` when interpreting evidence. Empty hints do not prove absence of a license, and conflicting hints remain separate. Hints and raw embedding flags do not establish permission to redistribute a font. See [license analysis](licensing.md) for recognition boundaries.

## Inspect raw fsType

From the repository root, inspect the supplied [398-byte EOT example](examples/Recovery.eot). Its main face is unreadable and its EUDC face survives. The CLI returns exit code 1 and a complete JSON report. In PowerShell 7:

```powershell
$PSNativeCommandUseErrorActionPreference = $false
$json = font-metadata inspect docs/examples/Recovery.eot --format json
if($LASTEXITCODE -ne 1) { throw 'Expected a partial inspection for this example.' }
$report = ($json -join [Environment]::NewLine) | ConvertFrom-Json
./docs/examples/read-embedding-flags.ps1 -Report $report | Format-Table
```

| Source | Face index | Section status | Raw fsType | Bit 0x0002 set |
| --- | ---: | --- | --- | --- |
| EOT header | — | complete | 0x0002 | True |
| eotMain | 0 | notRead | unavailable | unknown |
| eotEudc | 1 | complete | 0x0000 | False |

The [example reader](examples/read-embedding-flags.ps1) reads the header and each face's OS/2 value independently. A blank raw value or bit in its PowerShell output represents JSON null. For ordinary fonts only face rows appear. The bit test records the presence of the Restricted License embedding bit and preserves all other bits in the hexadecimal value. Interpret the embedding subfield using the font specification. Review license declarations in their own source records. [OpenType OS/2 fsType](https://learn.microsoft.com/en-us/typography/opentype/spec/os2#fstype)

## Inventory a directory with PowerShell

The CLI accepts file paths; the shell must enumerate directories. This PowerShell 7 example gathers common font extensions recursively and writes one report:

```powershell
$extensions = '.ttf', '.otf', '.ttc', '.otc', '.woff', '.woff2', '.eot'
$fontPaths = @(Get-ChildItem -LiteralPath ./fonts -File -Recurse -ErrorAction Stop |
    Where-Object { $_.Extension.ToLowerInvariant() -in $extensions } |
    Sort-Object FullName |
    Select-Object -ExpandProperty FullName)
if($fontPaths.Count -eq 0) {
    throw 'No font files found.'
}
$PSNativeCommandUseErrorActionPreference = $false
font-metadata inspect --format json --analyze-licenses -- @fontPaths > font-report.json
$inspectionExitCode = $LASTEXITCODE
Write-Host "Inspection exit code: $inspectionExitCode"
```

The script handles native exit codes explicitly so that a partial inspection can still be reviewed when PowerShell's error preference is `Stop`. The extension filter belongs to this script: the reader recognizes content at the beginning of each input regardless of its filename. Remove or adapt the filter to inspect other candidates. For very large inventories, split the paths into batches to stay within the operating system's command-line length limit; save each batch as a separate JSON report.

The tool does not expand wildcards, traverse directories, open URLs, extract archives/resources or search for embedded fonts. Extract a font resource to a standalone file or binary stream before inspecting it.

## Read a JSON report in PowerShell

After the directory example, parse the report only when the command produced a complete output document:

```powershell
if($inspectionExitCode -notin 0, 1) {
    throw "Inspection needs attention (exit $inspectionExitCode); review the report and stderr."
}
$report = Get-Content -LiteralPath ./font-report.json -Raw | ConvertFrom-Json
if($report.schemaVersion -ne 1) {
    throw 'Unsupported report schema version.'
}
$report.results | ForEach-Object {
    $result = $_
    if($null -eq $result.metadata) {
        return
    }
    foreach($face in $result.metadata.faces) {
        [pscustomobject]@{
            Path = $result.source.path
            Status = $result.status
            Face = $face.index
            Family = $face.familyName
            Version = $face.version
            LicenseDescription = $face.licenseDescription
            LicenseHints = (@($face.licenseAnalysis.hints | ForEach-Object { $_.identifier }) -join '; ')
        }
    }
} | Format-Table -AutoSize
$report.results | Where-Object status -ne 'complete' |
    Select-Object source, status, diagnostics
```

The second view retains failures with no faces, which the face inventory cannot show. A batch is one JSON object with a `results` array, even when only one file is inspected. Check statuses and diagnostics as well as extracted values. See the [JSON Schema](cli.schema.json).

The `licenseAnalysis` property is present because the preceding recipe requests `--analyze-licenses`. Preserve the original JSON alongside any flattened inventory so that source records, diagnostics and per-face evidence remain available for review or downstream audit/SBOM enrichment. The CLI does not generate an SBOM.

## Inspect damaged or unrecognized inputs

```shell
font-metadata inspect Damaged.ttf Unknown.bin Example.ttf --format json --include-name-records > inspection-report.json
```

This batch continues to the last file even if an earlier input cannot be fully read. A `partial` result can retain verified faces and records; check `nameTableStatus`, `os2TableStatus` and `diagnostics` before using them. An unrecognized input can have `metadata: null`. The exit code is 1 when at least one input is incomplete or unrecognized and no I/O failure occurs.

`complete` describes the outcome of supported metadata extraction. Ordinary inspection shows design axes when a face declares fvar. Add `--include-variation-axes` to audit every face, including static fonts and unreadable faces. Use `--include-unicode-coverage` for mapped Unicode scalar ranges. Inspect each requested section’s status before using its values.

## Inspect a binary stream

In Bash on Linux or macOS, redirect a file into binary stdin:

```bash
font-metadata inspect - --format json < Example.woff2 > font-report.json
```

`-` must be the only input source. Use a pipe that preserves bytes if another program supplies the font. PowerShell text pipelines such as `Get-Content Example.woff2 | ...` are unsuitable; pass the filename directly when possible.

## Use a pinned tool in CI

Prepare and version the local tool manifest as described above. With the .NET 10 SDK installed and the package feed accessible, a Bash step can restore the tool, save the report and propagate the inspection result:

```bash
dotnet tool restore || exit $?
inspection_exit=0
dotnet tool run font-metadata -- inspect One.ttf Two.woff2 --format json --analyze-licenses > font-report.json || inspection_exit=$?
exit "$inspection_exit"
```

Configure report-artifact upload to run even when the inspection step fails. The explicit capture also works in shells using `set -e`.

| Exit code | Meaning for automation |
| --- | --- |
| 0 | Every input has complete supported metadata; warnings may remain |
| 1 | At least one partial, failed, unsupported or unrecognized input |
| 2 | Invalid arguments; no inspection report |
| 3 | Input I/O or output failure; output failure can truncate the report |
| 130 | Cooperative cancellation; the report may be unfinished |

An individual input failure does not stop subsequent inputs. Input I/O failures are reported in JSON, but code 3 can also mean output failure, so validate the document before consuming it. License hints do not change the exit code: this example checks metadata extraction, not license approval.

## Limit input size

```shell
font-metadata inspect Example.woff2 --max-input-bytes 67108864 --format json
```

This limits each input to 64 MiB; the default is 128 MiB. Other library decoding limits still apply. The option does not impose an exact process-memory ceiling or execution deadline. Ctrl+C requests cooperative cancellation. See [processing untrusted fonts](security.md) and the [CLI reference](cli.md#cancellation-and-memory).
