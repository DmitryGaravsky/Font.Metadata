# Font evidence in a CycloneDX BOM

This standalone .NET 10 consumer uses exact NuGet references to `Font.Metadata` and `Font.Metadata.Spdx` 1.3.1. It hashes and inspects one font file or collection, analyzes its embedded license evidence and any explicitly supplied documents, and emits [CycloneDX 1.6 JSON](https://cyclonedx.org/schema/bom-1.6.schema.json) to standard output. The font inspection and license analysis also work offline after restore.

## Build and run

Run these PowerShell commands from the repository root with a stable .NET 10 SDK and access to a NuGet feed containing the two packages and their dependencies.

```powershell
$project = 'docs/examples/font-sca/FontSca.csproj'
dotnet restore $project
dotnet build $project --configuration Release --no-restore
$consumer = 'docs/examples/font-sca/bin/Release/net10.0/FontSca.dll'
dotnet $consumer ./Example.ttc ./evidence.json > bom.json
```

For a local candidate, first check the two exact references in [FontSca.csproj](FontSca.csproj). The commands below require candidate packages with those versions. To test another version, use a separate copy of the example and point `$project` at its project file and change both references to the exact candidate version in brackets. Selecting a feed alone leaves the version pins unchanged.

Use a fresh package cache. Set `$candidateFeed` to the directory with the candidate packages and `$dependencyFeed` to a NuGet source containing the exact `Spdx.Expressions` dependency of the selected adapter. For Font.Metadata.Spdx 1.3.1, supply Spdx.Expressions 1.2.0. With two offline feeds, run the following in a dedicated shell before building.

```powershell
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH = '0'
$env:DOTNET_GENERATE_ASPNET_CERTIFICATE = 'false'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE = 'true'
$env:DOTNET_NOLOGO = '1'
$env:NUGET_PACKAGES = Join-Path $PWD "artifacts/font-sca-packages-$([guid]::NewGuid())"
dotnet restore $project --source $candidateFeed --source $dependencyFeed -p:NuGetAudit=false
dotnet build $project --configuration Release --no-restore
```

If you omit the manifest argument, the consumer inspects only the font. Keep the input files unchanged during the run.

The optional manifest has `fontIdentity` and a `documents` array. Use `fontIdentity` for a logical location such as `archive.jar!/path/font.ttf`. Each document needs `path` and an explicit `kind` (`license` or `notice`). Document paths are relative to the manifest directory, or absolute. Optional `identity` is the location recorded in the BOM and defaults to `path`. Supply each document once with all of its `bindings`.

A binding has `scope` (`container`, `face`, `family` or `unknown`), an optional `basis`, and an optional `section` with `start` and `length`. Omit the section for a binding that covers the entire document. A `face` binding requires `faceSource` (`container`, `eotMain` or `eotEudc`) and the original `faceIndex`. A `family` binding requires the caller's `familyName`. Use section offsets in UTF-16 code units of the original decoded document, counting a BOM or CRLF when present. The [PDFBox manifest](pdfbox-3.0.3.json) supplies a face and section explicitly and leaves the NOTICE unbound.

## Reproduce with PDFBox 3.0.3

Use the packaged Liberation Sans face, LICENSE and NOTICE from [Apache PDFBox 3.0.3](https://repo.maven.apache.org/maven2/org/apache/pdfbox/pdfbox/3.0.3/pdfbox-3.0.3.jar). The hash check pins the byte layout used by the manifest. The following commands extract the three inputs without decoding or rewriting them.

```powershell
$work = New-Item -ItemType Directory -Force artifacts/font-sca-pdfbox
$jar = Join-Path $work.FullName 'pdfbox-3.0.3.jar'
Invoke-WebRequest 'https://repo.maven.apache.org/maven2/org/apache/pdfbox/pdfbox/3.0.3/pdfbox-3.0.3.jar' -OutFile $jar
if ((Get-FileHash $jar -Algorithm SHA256).Hash -ne '5BE38D2EC81691B05D535EB720DE4DC566C5D07E5A04731FA00668D153A8B4A6') {
    throw 'Unexpected PDFBox archive SHA-256.'
}
$fontMember = 'org/apache/pdfbox/resources/ttf/LiberationSans-Regular.ttf'
$zip = [IO.Compression.ZipFile]::OpenRead($jar)
try {
    foreach ($member in @($fontMember, 'META-INF/LICENSE', 'META-INF/NOTICE')) {
        $destination = Join-Path $work.FullName $member
        New-Item -ItemType Directory -Force (Split-Path $destination -Parent) | Out-Null
        [IO.Compression.ZipFileExtensions]::ExtractToFile($zip.GetEntry($member), $destination, $true)
    }
} finally {
    $zip.Dispose()
}
$manifest = Join-Path $work.FullName 'evidence.json'
Copy-Item docs/examples/font-sca/pdfbox-3.0.3.json $manifest
$bomPath = Join-Path $work.FullName 'bom.json'
dotnet $consumer (Join-Path $work.FullName $fontMember) $manifest > $bomPath
cyclonedx validate --input-file $bomPath --input-format json --input-version v1_6 --fail-on-errors
```

The last command uses the [CycloneDX CLI](https://github.com/CycloneDX/cyclonedx-cli#validate-command). The BOM contains one font file, its face `font:face:container:0`, and separate LICENSE and NOTICE file components. Compare each component's SHA-256 with `Get-FileHash` on the corresponding extracted file. The LICENSE has five findings. The two that start at UTF-16 offsets `17398` and `17583` resolve through `bindingIndexes: [0]` to the face and the caller's Liberation Fonts section. The three other findings have empty binding lists. The NOTICE has its own SHA-256, original text and an empty evidence list.

To see partial inspection, use the repository's [EOT recovery fixture](../Recovery.eot) and rerun the schema validator on `partial.bom.json`.

```powershell
dotnet $consumer docs/examples/Recovery.eot > partial.bom.json
```

Its `inspection` property reports `partial` with `FM_INVALID_DIRECTORY`. The file hash, the main face placeholder `font:face:eotMain:0` with name status `notRead`, and the recovered separate face `font:face:eotEudc:1` remain available. The consumer exits successfully when it can write a BOM, including when inspection or evidence analysis is incomplete. File or manifest errors that prevent a BOM are printed to standard error with exit code 2. An unavailable document stays in the BOM with its source status and diagnostic.

## Read the BOM

| Component | Standard CycloneDX fields | Example properties under `font-metadata:sca:v1:` |
| --- | --- | --- |
| Font file (`font`) | `type: file`, SHA-256 in `hashes`, original identity in `evidence.occurrences[].location`, faces in `components` | `inspection` holds format, reader status, diagnostics, independent source and analysis completeness flags, registry identity, and potential conflicts. `woff-xml`, when present, holds the single container XML source, available XML bytes in Base64, fields and recognition locators. |
| Face (`font:face:<source>:<index>`) | `type: data`, the available face name and version | `name-source` holds the original face and table statuses, decoded Name ID 13/14 records and the hints and expression attempts that refer to them by record index. |
| Document (`document:<index>`) | `type: file`, original identity in `evidence.occurrences[].location`, SHA-256 when the analyzer admits the original bytes | `document-source` holds source text or undecoded bytes when available, document role and status, bindings and findings. A finding's `bindingIndexes` address `bindings` in that document. Each binding preserves its scope, section and basis. `targetRef` resolves container and available face bindings to BOM components. |

Each property `value` is a JSON string. Decode it before reading its fields, for example with PowerShell:

```powershell
$bom = Get-Content $bomPath -Raw | ConvertFrom-Json -AsHashtable
$license = $bom.components | Where-Object { $_['bom-ref'] -eq 'document:0' }
$source = ($license.properties | Where-Object name -eq 'font-metadata:sca:v1:document-source').value | ConvertFrom-Json
$source.evidence | Select-Object identifier, sourceStart, sourceLength, bindingIndexes
```

Document slices use zero-based, half-open UTF-16 coordinates into `text`. Name expression coordinates are relative to the identified name record. XML values address `fields` by `fieldIndex` and, where present, the selected field's localized `values` by `textIndex`. Source and analysis completeness describe this run. The caller decides which documents to supply and how their sections are associated with a font. The BOM omits `licenses` and `evidence.licenses` throughout. Evidence, including an expression such as `MIT OR Apache-2.0`, remains available with its original scope for review.
