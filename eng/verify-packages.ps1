#Requires -Version 7.0
[CmdletBinding()]
param([string] $Version, [string] $PackageDirectory)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$root = Split-Path $PSScriptRoot -Parent
$Version = & (Join-Path $PSScriptRoot 'get-version.ps1') -Version $Version
function Invoke-DotNet([string[]] $Arguments) {
    & dotnet @Arguments
    if($LASTEXITCODE -ne 0) {
        throw ('dotnet {0} failed with exit code {1}.' -f ($Arguments -join ' '), $LASTEXITCODE)
    }
}
Push-Location $root
$originalPackages = $env:NUGET_PACKAGES
try {
    $feed = if($PackageDirectory) { [IO.Path]::GetFullPath($PackageDirectory) } else {
        Join-Path $root ("artifacts/packages/$Version/" + [Guid]::NewGuid().ToString('N'))
    }
    if(Test-Path -LiteralPath $feed) { throw 'Package output must be a new directory; never replace different bytes under the same version.' }
    Invoke-DotNet @('pack', 'Font.Metadata/Font.Metadata.csproj', '-c', 'Release',
        '--no-build', '--no-restore', '--output', $feed, "-p:Version=$Version")
    Invoke-DotNet @('pack', 'Font.Metadata.Spdx/Font.Metadata.Spdx.csproj', '-c', 'Release',
        '--no-build', '--no-restore', '--output', $feed, "-p:Version=$Version")
    Invoke-DotNet @('pack', 'Font.Metadata.Tool/Font.Metadata.Tool.csproj', '-c', 'Release',
        '--no-build', '--no-restore', '--output', $feed, "-p:Version=$Version")
    $libraryPackage = Join-Path $feed "Font.Metadata.$version.nupkg"
    $archive = [IO.Compression.ZipFile]::OpenRead($libraryPackage)
    try {
        foreach($entry in @('lib/net10.0/Font.Metadata.dll', 'lib/net10.0/Font.Metadata.xml', 'README.md')) {
            if($null -eq $archive.GetEntry($entry)) { throw ('Missing library package entry: {0}' -f $entry) }
        }
        if(@($archive.Entries | Where-Object {
            $_.FullName -like 'lib/*' -and $_.FullName -notlike 'lib/net10.0/*'
        }).Count -ne 0) {
            throw 'The library package must target net10.0 only.'
        }
        if(@($archive.Entries | Where-Object FullName -Like '*Font.Metadata.Tool*').Count -ne 0) {
            throw 'The library package must not contain the CLI.'
        }
    } finally {
        $archive.Dispose()
    }
    $expectedLicense = [IO.File]::ReadAllText((Join-Path $root 'LICENSE'))
    $sourceReadme = Get-Content -LiteralPath (Join-Path $root 'README.md') -Raw
    $fencedCode = '(?ms)^```[^\r\n]*\r?\n.*?^```[ \t]*\r?$'
    $prose = $sourceReadme -replace $fencedCode, ''
    $readmeLinks = [regex]::Matches($prose, '\]\((?<path>(?![a-zA-Z][\w+.-]*:|#)[^)\s]+)\)')
    [xml] $buildProperties = Get-Content -LiteralPath (Join-Path $root 'Directory.Build.props') -Raw
    $packageMetadata = $buildProperties.SelectSingleNode('/Project/PropertyGroup[not(@Condition) and Authors]')
    foreach($id in @('Font.Metadata', 'Font.Metadata.Spdx', 'Font.Metadata.Tool')) {
        $package = [IO.Compression.ZipFile]::OpenRead((Join-Path $feed "$id.$Version.nupkg"))
        try {
            $licenseEntry = $package.GetEntry('LICENSE')
            if($null -eq $licenseEntry) { throw ('Missing LICENSE in {0}' -f $id) }
            $reader = [IO.StreamReader]::new($licenseEntry.Open())
            try { $actualLicense = $reader.ReadToEnd() } finally { $reader.Dispose() }
            if($actualLicense -cne $expectedLicense) { throw ('License text mismatch in {0}' -f $id) }
            $reader = [IO.StreamReader]::new($package.GetEntry("$id.nuspec").Open())
            try { [xml] $spec = $reader.ReadToEnd() } finally { $reader.Dispose() }
            $reader = [IO.StreamReader]::new($package.GetEntry('README.md').Open())
            try { $packageReadme = $reader.ReadToEnd() } finally { $reader.Dispose() }
            $packageProse = $packageReadme -replace $fencedCode, ''
            if($id -eq 'Font.Metadata.Tool') { $toolReadme = $packageReadme }
            $repository = $spec.package.metadata.repository
            $revision = $repository.GetAttribute('commit')
            if(!$revision) { $revision = 'main' }
            foreach($link in $readmeLinks) {
                $path = $link.Groups['path'].Value
                $target = "$($repository.url)/blob/$revision/$path"
                if(!$packageProse.Contains("]($target)") -or $packageProse.Contains("]($path)")) {
                    throw "Incorrect README link in ${id}: $path"
                }
            }
            if($spec.package.metadata.license.type -cne 'expression' -or
                $spec.package.metadata.license.InnerText -cne 'MIT') {
                throw ('Expected the MIT SPDX license expression in {0}' -f $id)
            }
            if($spec.package.metadata.authors -cne $packageMetadata.Authors) {
                throw ('Author metadata mismatch in {0}' -f $id)
            }
            if($spec.package.metadata.projectUrl -cne $packageMetadata.PackageProjectUrl -or
                $spec.package.metadata.repository.url -cne $packageMetadata.RepositoryUrl -or
                $spec.package.metadata.repository.type -cne $packageMetadata.RepositoryType) {
                throw ('Project/repository metadata mismatch in {0}' -f $id)
            }
            if($spec.package.metadata.copyright -cne $packageMetadata.Copyright) {
                throw ('Copyright metadata mismatch in {0}' -f $id)
            }
        } finally { $package.Dispose() }
    }
    $adapter = [IO.Compression.ZipFile]::OpenRead((Join-Path $feed "Font.Metadata.Spdx.$Version.nupkg"))
    try {
        foreach($entry in @('lib/net10.0/Font.Metadata.Spdx.dll', 'lib/net10.0/Font.Metadata.Spdx.xml')) {
            if($null -eq $adapter.GetEntry($entry)) { throw "Missing adapter package entry: $entry" }
        }
        $reader = [IO.StreamReader]::new($adapter.GetEntry('Font.Metadata.Spdx.nuspec').Open())
        try { [xml] $spec = $reader.ReadToEnd() } finally { $reader.Dispose() }
        $dependencies = @($spec.package.metadata.dependencies.group.dependency)
        [xml] $central = Get-Content -LiteralPath (Join-Path $root 'Directory.Packages.props') -Raw
        $expectedRange = ($central.Project.ItemGroup.PackageVersion | Where-Object Include -EQ 'Spdx.Expressions').Version
        if($dependencies.Count -ne 2 -or
            ($dependencies | Where-Object id -EQ 'Spdx.Expressions').version -cne $expectedRange -or
            @($dependencies | Where-Object id -EQ 'Font.Metadata').Count -ne 1) {
            throw 'Unexpected adapter dependency closure or SPDX version range.'
        }
    } finally { $adapter.Dispose() }
    Write-Host 'Author, repository, MIT license metadata, dependency closure and bundled license text verified for all three packages.'
    # Each run gets an isolated consumer and package cache, avoiding stale packages with the same dev version.
    $run = Join-Path $root ('artifacts/package-smoke/' + [Guid]::NewGuid().ToString('N'))
    $consumer = Join-Path $run 'consumer'
    New-Item -ItemType Directory -Path $consumer -Force | Out-Null
    $env:NUGET_PACKAGES = Join-Path $run 'packages'
    [IO.File]::WriteAllText((Join-Path $run 'Directory.Build.props'), '<Project />')
    [IO.File]::WriteAllText((Join-Path $run 'Directory.Build.targets'), '<Project />')
    [IO.File]::WriteAllText((Join-Path $run 'Directory.Packages.props'), '<Project />')
    $consumerFeed = Join-Path $run 'feed'
    New-Item -ItemType Directory -Path $consumerFeed -Force | Out-Null
    foreach($id in @('Font.Metadata', 'Font.Metadata.Spdx', 'Font.Metadata.Tool')) {
        Copy-Item -LiteralPath (Join-Path $feed "$id.$Version.nupkg") -Destination $consumerFeed
    }
    # Use the exact package selected by restore, including custom global package directories.
    $assets = Get-Content -LiteralPath (Join-Path $root 'Font.Metadata.Spdx/obj/project.assets.json') -Raw | ConvertFrom-Json -AsHashtable
    $spdxVersion = $expectedRange.Trim('[', ']')
    $packageCandidates = @($assets.packageFolders.Keys | ForEach-Object {
        Join-Path $_ "spdx.expressions/$spdxVersion/spdx.expressions.$spdxVersion.nupkg"
    } | Where-Object { Test-Path -LiteralPath $_ })
    if($packageCandidates.Count -ne 1) { throw 'Expected one restored SPDX package matching the central dependency.' }
    $SpdxPackage = $packageCandidates[0]
    Copy-Item -LiteralPath $SpdxPackage -Destination $consumerFeed
    $escapedFeed = [Security.SecurityElement]::Escape($consumerFeed)
    $config = Join-Path $run 'NuGet.Config'
    [IO.File]::WriteAllText($config, "<configuration><packageSources><clear /><add key='local' value='$escapedFeed' /></packageSources></configuration>")
    $project = Join-Path $consumer 'Consumer.csproj'
    [IO.File]::WriteAllText($project, @"
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net10.0</TargetFramework></PropertyGroup>
  <ItemGroup><PackageReference Include="Font.Metadata.Spdx" Version="[$version]" /></ItemGroup>
</Project>
"@)
    [IO.File]::WriteAllText((Join-Path $consumer 'Program.cs'), @'
using System;
using System.IO;
using System.IO.Pipes;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Fonts.Metadata;
AppContext.SetSwitch("System.IO.Compression.UseStrictValidation", bool.Parse(args[1]));
const string UnexpectedAssemblyMessage = "Unexpected assembly identity.";
const string LibraryVersionMismatchMessage = "Library version does not match the package version.";
const string CompleteReadFailureMessage = "Packaged reader failed the complete metadata contract.";
const string PartialReadFailureMessage = "Packaged reader failed the partial-result contract.";
const string UnexpectedStrictSuccessMessage = "Strict reading unexpectedly accepted incomplete metadata.";
const string LostPartialMetadataMessage = "Strict reading did not preserve partial metadata.";
const string ReaderVerifiedMessage = "Packaged SFNT reading, partial results, diagnostics and strict exceptions verified.";
const string InspectionFacesFailureMessage = "Packaged inspection faces lost availability, identity or immutability.";
const string LicenseAnalysisFailureMessage = "Packaged license analyzer failed its evidence or completeness contract.";
const string MutableHintsMessage = "Packaged license hints expose a mutable collection.";
const string LicenseAnalysisVerifiedMessage = "Packaged license analysis, evidence, immutability and source completeness verified.";
Type[] types = { typeof(FontMetadata), typeof(FontMetadata.Face), typeof(FontMetadata.NameRecord), typeof(FontMetadata.EotHeader),
    typeof(FontLicenseAnalyzer), typeof(FontLicenseAnalysis), typeof(FontLicenseHint), typeof(FontLicenseIdentifierKind) };
foreach(Type type in types) {
    if(type.Assembly.GetName().Name != "Font.Metadata")
        throw new Exception(UnexpectedAssemblyMessage);
    string version = type.Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>().InformationalVersion.Split('+')[0];
    if(version != args[0])
        throw new Exception(LibraryVersionMismatchMessage);
    Console.WriteLine(type.FullName);
}
// Independent binary vectors: one readable family name, then a readable name followed by invalid UTF-16.
byte[] valid = Convert.FromHexString("0001000000010010000000006E616D65000000000000001C000000140000000100120003000104090001000200000041");
FontMetadata font = FontMetadataReader.Read(valid);
if(font.Format != FontFormat.Sfnt || font.Faces.Count != 1 || font.Faces[0].FamilyName != "A" ||
    font.Faces[0].NameTableStatus != FontSectionStatus.Complete || font.Faces[0].Os2TableStatus != FontSectionStatus.Missing)
    throw new Exception(CompleteReadFailureMessage);
// A format 12 cmap with one supplementary mapping and one signed Fixed fvar axis.
const string CatalogReadFailureMessage = "Packaged cmap or fvar metadata differs from the fixture.";
byte[] catalog = Convert.FromHexString(
    "000100000002002000010000636D6170000000000000002C0000002866766172000000000000005400000024" +
    "000000010003000A0000000C000C00000000001C00000000000000010001F6000001F60100000001" +
    "000100000010000200010014000000087767687400008000000100000001800000010100");
var catalogFace = FontMetadataReader.Read(catalog, new FontReadOptions {
    IncludeUnicodeCoverage = true, IncludeVariationAxes = true, IncludeTableInventory = true
}).Faces[0];
if(catalogFace.TableInventory is not { Status: FontSectionStatus.Complete } ||
    catalogFace.HeadTableStatus != FontSectionStatus.Missing || catalogFace.GlyphCount.HasValue ||
    catalogFace.TableInventory.Entries.Count == 0)
    throw new Exception(CatalogReadFailureMessage);
if(catalogFace.UnicodeCoverage is not { Status: FontSectionStatus.Complete, Format: 12, Ranges: [{ Start: 0x1F600, End: 0x1F601 }] } ||
    catalogFace.VariationAxes is not { Status: FontSectionStatus.Complete, Axes: [{ Tag: "wght", Minimum: 0.5m, Default: 1m, Maximum: 1.5m, NameId: 256 }] })
    throw new Exception(CatalogReadFailureMessage);
// Two independent directory entries: a 54-byte head and a version 0.5 maxp.
byte[] headers = Convert.FromHexString(
    "00010000000200200001000068656164000000000000002C000000366D617870000000000000006400000006" +
    "00010000000300C5000000005F0F3CF5000F080000000000D9CCC2F700000000E17BDBA40000000000000000000000000000000000000000" +
    "00005000047E");
var headerFace = FontMetadataReader.Read(headers, new FontReadOptions { IncludeTableInventory = true }).Faces[0];
if(headerFace.HeadTableStatus != FontSectionStatus.Complete || headerFace.MaxpTableStatus != FontSectionStatus.Complete ||
    headerFace.Head is not { FontRevision: 196805, UnitsPerEm: 2048 } || headerFace.GlyphCount != 1150 ||
    headerFace.TableInventory is not { Status: FontSectionStatus.Complete, Entries: [
        { Tag: "head", Length: 54, StoredLength: 54 }, { Tag: "maxp", Length: 6, StoredLength: 6 }] })
    throw new Exception("Packaged head, maxp or table inventory differs from the fixture.");
byte[] damaged = Convert.FromHexString("0001000000010010000000006E616D65000000000000001C0000002200000002001E000300010409000100020000000300010409000D000200020041D800");
FontInspectionResult result = FontMetadataReader.Inspect(damaged);
if(result.Status != FontReadStatus.Partial || result.Faces[0].FamilyName != "A" ||
    result.Faces[0].NameTableStatus != FontSectionStatus.Partial || result.Diagnostics.Count != 1 ||
    result.Diagnostics[0].Code != FontDiagnosticCodes.InvalidNameTable || result.Diagnostics[0].FaceIndex != 0 ||
    result.Diagnostics[0].TableTag != "name")
    throw new Exception(PartialReadFailureMessage);
FontInspectionResult unknown = FontMetadataReader.Inspect(Array.Empty<byte>());
if(unknown.Status != FontReadStatus.NotRecognized || unknown.Metadata != null || unknown.Faces.Count != 0 ||
    !ReferenceEquals(result.Faces[0], result.Metadata.Faces[0]))
    throw new Exception(InspectionFacesFailureMessage);
foreach(FontInspectionResult inspection in new[] { unknown, result }) {
    if(inspection.Faces is System.Collections.IList faces) {
        try {
            faces.Clear();
            throw new Exception(InspectionFacesFailureMessage);
        }
        catch(NotSupportedException) {
        }
    }
}
try {
    FontMetadataReader.Read(damaged);
    throw new Exception(UnexpectedStrictSuccessMessage);
}
catch(FontReadException exception) {
    if(exception.Result.Status != FontReadStatus.Partial || exception.Result.Faces[0].FamilyName != "A")
        throw new Exception(LostPartialMetadataMessage);
}
Console.WriteLine(ReaderVerifiedMessage);
const string AsyncReaderFailureMessage = "Packaged async input failed its metadata, limit, ownership or cancellation contract.";
var exactLimit = new FontReadOptions { Limits = new FontReadLimits { MaxInputBytes = valid.Length } };
byte[] oversizedInput = [0xff, .. valid, 0xff, 0xff];
using(var input = new ChunkedInput(oversizedInput, 3)) {
    input.Position = 1;
    FontInspectionResult limited = await FontMetadataReader.InspectAsync(input, exactLimit);
    if(limited.Status != FontReadStatus.Failed || limited.Diagnostics[0].LimitReason != nameof(FontReadLimits.MaxInputBytes) ||
        input.AsyncBytesRead != valid.Length + 1 || input.Position != 1 || !input.CanRead)
        throw new Exception(AsyncReaderFailureMessage);
}
using(var input = new ChunkedInput(valid, 3)) {
    FontMetadata complete = await FontMetadataReader.ReadAsync(input, exactLimit);
    if(complete.Faces[0].FamilyName != "A" || input.AsyncBytesRead != valid.Length || input.Position != 0 || !input.CanRead)
        throw new Exception(AsyncReaderFailureMessage);
}
string fontPath = Path.GetTempFileName();
try {
    File.WriteAllBytes(fontPath, valid);
    FontInspectionResult complete = await FontMetadataReader.InspectFileAsync(fontPath, exactLimit);
    FontMetadata strict = await FontMetadataReader.ReadFileAsync(fontPath, exactLimit);
    if(complete.Status != FontReadStatus.Complete || strict.Faces[0].FamilyName != "A")
        throw new Exception(AsyncReaderFailureMessage);
    File.WriteAllBytes(fontPath, damaged);
    try {
        await FontMetadataReader.ReadFileAsync(fontPath);
        throw new Exception(UnexpectedStrictSuccessMessage);
    }
    catch(FontReadException exception) {
        if(exception.Result.Status != FontReadStatus.Partial || exception.Result.Faces[0].FamilyName != "A")
            throw new Exception(LostPartialMetadataMessage);
    }
    using(var exclusive = File.Open(fontPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) {
        if(exclusive.Length != damaged.Length)
            throw new Exception(AsyncReaderFailureMessage);
    }
}
finally {
    File.Delete(fontPath);
}
string pipeName = Guid.NewGuid().ToString("N");
using(var server = new NamedPipeServerStream(pipeName, PipeDirection.Out, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous))
using(var client = new NamedPipeClientStream(".", pipeName, PipeDirection.In, PipeOptions.Asynchronous))
using(var cancellation = new CancellationTokenSource()) {
    Task connected = server.WaitForConnectionAsync();
    await client.ConnectAsync(5000);
    await connected;
    Task<FontInspectionResult> pending = FontMetadataReader.InspectAsync(client, cancellationToken: cancellation.Token);
    if(pending.IsCompleted)
        throw new Exception(AsyncReaderFailureMessage);
    cancellation.Cancel();
    try {
        await pending.WaitAsync(TimeSpan.FromSeconds(5));
        throw new Exception(AsyncReaderFailureMessage);
    }
    catch(OperationCanceledException exception) when(exception.CancellationToken == cancellation.Token) {
        if(!client.IsConnected)
            throw new Exception(AsyncReaderFailureMessage);
    }
}
Console.WriteLine("All four packaged async reader methods, short reads, input limits, ownership and pending cancellation verified.");
// Independent wire vectors: MIT in name ID 13; then MIT followed by an invalid UTF-16 record.
byte[] licensed = Convert.FromHexString("0001000000010010000000006E616D65000000000000001C00000018000000010012000300010409000D00060000004D00490054");
byte[] partialLicense = Convert.FromHexString("0001000000010010000000006E616D65000000000000001C0000002600000002001E000300010409000D00060000000300010409000E00020006004D00490054D800");
FontMetadata.Face completeFace = FontMetadataReader.Read(licensed).Faces[0];
FontInspectionResult partialInspection = FontMetadataReader.Inspect(partialLicense);
if(partialInspection.Status != FontReadStatus.Partial)
    throw new Exception(LicenseAnalysisFailureMessage);
FontMetadata.Face partialFace = partialInspection.Faces[0];
foreach(FontMetadata.Face face in new[] { completeFace, partialFace }) {
    FontLicenseAnalysis analysis = FontLicenseAnalyzer.Analyze(face);
    if(analysis.IsSourceComplete != ReferenceEquals(face, completeFace) || analysis.Hints.Count != 1)
        throw new Exception(LicenseAnalysisFailureMessage);
    FontLicenseHint hint = analysis.Hints[0];
    if(hint.Identifier != "MIT" || hint.IdentifierKind != FontLicenseIdentifierKind.Spdx || hint.RuleId != "FLA001" ||
        !ReferenceEquals(hint.SourceRecord, face.NameRecords[0]) || hint.SourceRecord.NameId != 13 || hint.SourceRecord.Value != "MIT")
        throw new Exception(LicenseAnalysisFailureMessage);
    if(analysis.Hints is System.Collections.IList list) {
        try {
            list.Clear();
            throw new Exception(MutableHintsMessage);
        }
        catch(NotSupportedException) {
        }
    }
}
FontLicenseAnalysis emptyAnalysis = FontLicenseAnalyzer.Analyze(font.Faces[0]);
if(!emptyAnalysis.IsSourceComplete || emptyAnalysis.Hints.Count != 0)
    throw new Exception(LicenseAnalysisFailureMessage);
Console.WriteLine(LicenseAnalysisVerifiedMessage);
const string SpdxFailureMessage = "Packaged SPDX adapter lost native results or source evidence.";
var registry = Spdx.Expressions.SpdxLicenseRegistry.Default;
var spdx = FontSpdxAnalyzer.Analyze(completeFace, registry);
if(spdx.Declarations.Count != 1 || spdx.Declarations[0].ExpressionText != "MIT" ||
    spdx.Declarations[0].ParseResult.Status != Spdx.Expressions.SpdxParseStatus.Success ||
    !ReferenceEquals(spdx.Declarations[0].SourceRecord, completeFace.NameRecords[0]) ||
    spdx.Declarations[0].ValidationResult.IdentifierOccurrences[0].CanonicalIdentifier != "MIT" ||
    !spdx.IsSourceComplete || !spdx.IsAnalysisComplete || registry.Identity.LicenseListVersion != "3.29.0")
    throw new Exception(SpdxFailureMessage);
Console.WriteLine(typeof(Spdx.Expressions.SpdxLicenseRegistry).Assembly.Location);
// External documents have their own evidence and UTF-16 coordinates.
const string MissingDeclarationMessage = "Packaged document analyzer lost an explicit SPDX declaration.";
const string IncorrectEvidenceMessage = "Packaged document analysis returned incorrect source evidence.";
const string document = "\U0001F3B5 NOTICE\r\nSPDX-License-Identifier: MIT OR Apache-2.0\r\n";
FontLicenseDocumentAnalysis external = FontLicenseDocumentAnalyzer.Analyze(document, registry);
if(!external.IsAnalysisComplete || external.Evidence.Count != 1)
    throw new Exception(MissingDeclarationMessage);
var fragment = external.Evidence[0];
if(fragment.Origin != FontLicenseDocumentOrigin.SpdxDeclaration ||
    fragment.ParseResult?.Status != Spdx.Expressions.SpdxParseStatus.Success ||
    fragment.ValidationResult?.HasIdentifierErrors != false ||
    fragment.ExpressionText != "MIT OR Apache-2.0" ||
    fragment.SourceText != document.Substring(fragment.SourceStart, fragment.SourceLength) ||
    fragment.ExpressionStart != document.IndexOf("MIT OR", StringComparison.Ordinal))
    throw new Exception(IncorrectEvidenceMessage);
var noticeBytes = System.Text.Encoding.UTF8.GetBytes(document);
var inputDocument = new FontLicenseDocumentInput("fixture/NOTICE", FontLicenseDocumentKind.Notice, noticeBytes,
    new FontLicenseDocumentBinding(FontLicenseScope.ForFace(FontFaceSource.Container, 0)));
var summary = FontLicenseReportAnalyzer.Analyze(FontMetadataReader.Inspect(licensed), registry, [inputDocument]);
if(!summary.IsSourceComplete || !summary.IsAnalysisComplete || summary.Conflicts.Count != 0 ||
    summary.NameSources[0].SpdxAnalysis.Declarations[0].ExpressionText != "MIT" ||
    summary.Documents[0].Evidence[0].BindingIndexes[0] != 0 || summary.Documents[0].Text != document ||
    summary.Documents[0].Sha256 != Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(noticeBytes)))
    throw new Exception("Packaged summary lost external provenance or altered the declared SPDX choice.");
// Web-container consumers compile the additive API and exercise real packaged readers.
const string WebContractFailureMessage = "Packaged web-font metadata contract failed.";
var webLimits = new FontReadLimits {
    MaxTotalDecodedBytes = 128 * 1024 * 1024, MaxMtxPayloadBytes = 64 * 1024 * 1024,
    MaxExpansionRatio = 1000, MaxWoff2Tables = 16384, MaxWoff2TableReferences = 1048576,
    MaxRetainedDecodedBytes = 64 * 1024 * 1024
};
byte[] name = licensed.AsSpan(28).ToArray();
byte[] paddedName = new byte[1024];
name.CopyTo(paddedName, 0);
byte[] woff = MakeWoff(paddedName);
byte[] woff2 = MakeWoff2(name);
byte[] eot = MakeEot(licensed);
foreach(byte[] input in new[] { woff, woff2, eot }) {
    FontMetadata web = FontMetadataReader.Read(input, new FontReadOptions { Limits = webLimits });
    if(!FontMetadataReader.IsFormatSupported(web.Format) || FontLicenseAnalyzer.Analyze(web.Faces[0]).Hints[0].Identifier != "MIT")
        throw new Exception(WebContractFailureMessage);
    if(web.Format == FontFormat.Eot) {
        FontMetadata.EotHeader header = web.Eot;
        if(web.EotHeaderStatus != FontSectionStatus.Complete || header.FormatVersion != 0x00020002 ||
            header.Flags != 0x20 || header.EmbeddingPermissions != 2 || header.FamilyName != "" ||
            header.StyleName != "" || header.FullName != "" || header.Version != "" ||
            header.EudcCodePage != 1252 || header.EudcFlags != 0 || header.EudcFontDataSize != licensed.Length ||
            web.Faces[0].Source != FontFaceSource.EotMain || web.Faces[1].Source != FontFaceSource.EotEudc ||
            web.Faces[1].Index != 1)
            throw new Exception(WebContractFailureMessage);
    }
    else if(web.Eot != null || web.EotHeaderStatus != FontSectionStatus.Missing || web.Faces[0].Source != FontFaceSource.Container)
        throw new Exception(WebContractFailureMessage);
    if(web.Faces is System.Collections.IList list) {
        try {
            list.Clear();
            throw new Exception(WebContractFailureMessage);
        }
        catch(NotSupportedException) {
        }
    }
}
// A 120-byte EOT header followed by two 68-byte payloads collides with the leading SFNT signature.
const string DirectoryContractFailureMessage = "Packaged probe or face directory contract failed.";
const int CollisionPayloadSize = 68;
var collisionPayload = new byte[CollisionPayloadSize];
valid.CopyTo(collisionPayload, 0);
byte[] collision = MakeEot(collisionPayload);
if(collision.Length != 256 || FontMetadataReader.Probe(collision).Format != FontFormat.Sfnt)
    throw new Exception(DirectoryContractFailureMessage);
// The main face's only declaration points outside its payload. The EUDC directory remains readable.
const int SfntFirstTableOffsetField = 20;
Write32(collision, collision.Length - CollisionPayloadSize + SfntFirstTableOffsetField, uint.MaxValue);
using(var input = new MemoryStream([0xff, .. collision])) {
    input.Position = 1;
    var probe = FontMetadataReader.ProbeStreamAs(input, FontFormat.Eot);
    if(probe.Status != FontProbeStatus.Candidate || probe.Length != collision.Length || input.Position != 1)
        throw new Exception(DirectoryContractFailureMessage);
    var inspection = FontMetadataReader.Inspect(input, new FontReadOptions { ExpectedFormat = FontFormat.Eot });
    if(inspection.Status != FontReadStatus.Partial || inspection.Faces is not [
            { Index: 0, Source: FontFaceSource.EotMain, DirectoryStatus: FontSectionStatus.Invalid, TableInventory: null },
            { Index: 1, Source: FontFaceSource.EotEudc, DirectoryStatus: FontSectionStatus.Complete, TableInventory: null }])
        throw new Exception(DirectoryContractFailureMessage);
}
// The second SFNT record has a bad range, leaving the first declaration usable.
const int SfntSecondTableOffsetField = 36;
Write32(catalog, SfntSecondTableOffsetField, uint.MaxValue);
var directory = FontMetadataReader.Inspect(catalog, new FontReadOptions { IncludeTableInventory = true }).Faces[0];
if(directory.DirectoryStatus != FontSectionStatus.Partial ||
    directory.TableInventory is not { Status: FontSectionStatus.Partial, Entries: [{ Tag: "cmap" }] })
    throw new Exception(DirectoryContractFailureMessage);
if(result.Diagnostics[0].TableByteOffset != 32)
    throw new Exception(WebContractFailureMessage);
// Exact trailer validation must be invariant under the host's strict-validation switch.
uint stored = System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(woff.AsSpan(52));
Write32(woff, 52, stored - 1);
foreach(int chunkSize in new[] { 1, 7, 4096 }) {
    using(var stream = new ChunkedInput(woff, chunkSize)) {
        FontInspectionResult truncated = FontMetadataReader.Inspect(stream);
        if(truncated.Status == FontReadStatus.Complete || truncated.Metadata.Faces[0].NameTableStatus != FontSectionStatus.Invalid ||
            !System.Linq.Enumerable.Any(truncated.Diagnostics, d => d.Code == FontDiagnosticCodes.InvalidCompressedData))
            throw new Exception(WebContractFailureMessage);
    }
}
Console.WriteLine("Packaged WOFF/WOFF2/EOT, provenance, budgets and strict zlib completion verified.");
const string XmlContractFailureMessage = "Packaged extended WOFF XML contract failed.";
byte[] originalXml = "<metadata version='1.0'><license id='publisher'><text lang='en'>Terms</text></license></metadata>"u8.ToArray();
var xmlOptions = new FontReadOptions {
    Limits = new FontReadLimits { MaxXmlMetadataBytes = originalXml.Length, MaxXmlDepth = 3 }
};
foreach(bool brotli in new[] { false, true }) {
    byte[] webInput = brotli ? woff2 : MakeWoff(paddedName);
    byte[] compressed = CompressBytes(originalXml, brotli);
    int start = (webInput.Length + 3) & ~3;
    var expanded = new byte[start + compressed.Length];
    webInput.CopyTo(expanded, 0);
    compressed.CopyTo(expanded, start);
    Write32(expanded, 8, (uint)expanded.Length);
    int field = brotli ? 28 : 24;
    Write32(expanded, field, (uint)start);
    Write32(expanded, field + 4, (uint)compressed.Length);
    Write32(expanded, field + 8, (uint)originalXml.Length);
    var metadata = FontMetadataReader.Read(expanded, xmlOptions);
    if(metadata.XmlMetadata is not { Status: FontSectionStatus.Complete, XmlBytes: { } bytes,
            Fields: [{ Element: "license", Id: "publisher", Values: [{ Language: "en", Value: "Terms" }] }] } ||
        !System.Linq.Enumerable.SequenceEqual(bytes, originalXml) ||
        FontMetadataReader.Read(expanded).XmlMetadata?.Status != FontSectionStatus.Complete ||
        FontMetadataReader.Read(webInput).XmlMetadata?.Status != FontSectionStatus.Missing)
        throw new Exception(XmlContractFailureMessage);
    // Truncation excludes source bytes while preserving the independent face.
    Write32(expanded, 8, (uint)(expanded.Length - 1));
    Write32(expanded, field + 4, (uint)(compressed.Length - 1));
    var truncated = FontMetadataReader.Inspect(expanded.AsSpan(0, expanded.Length - 1));
    if(truncated.Status != FontReadStatus.Partial || truncated.Faces[0].NameTableStatus != FontSectionStatus.Complete ||
        truncated.Metadata?.XmlMetadata is not { Status: FontSectionStatus.Invalid, XmlBytes: null })
        throw new Exception(XmlContractFailureMessage);
}
Console.WriteLine("Packaged WOFF and WOFF2 extended metadata verified.");
static byte[] CompressBytes(byte[] bytes, bool brotli) {
    using(var output = new System.IO.MemoryStream()) {
        using(System.IO.Stream encoder = brotli
            ? new System.IO.Compression.BrotliStream(output, System.IO.Compression.CompressionLevel.Optimal, true)
            : new System.IO.Compression.ZLibStream(output, System.IO.Compression.CompressionLevel.Optimal, true)) {
            encoder.Write(bytes);
        }
        return output.ToArray();
    }
}
static void Write32(byte[] bytes, int offset, uint value) {
    System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(offset), value);
}
static byte[] MakeWoff(byte[] table) {
    byte[] compressed = CompressBytes(table, false);
    byte[] bytes = new byte[(64 + compressed.Length + 3) & ~3];
    "wOFF"u8.CopyTo(bytes);
    Write32(bytes, 4, 0x00010000);
    Write32(bytes, 8, (uint)bytes.Length);
    bytes[13] = 1;
    Write32(bytes, 16, (uint)(28 + table.Length));
    "name"u8.CopyTo(bytes.AsSpan(44));
    Write32(bytes, 48, 64);
    Write32(bytes, 52, (uint)compressed.Length);
    Write32(bytes, 56, (uint)table.Length);
    compressed.CopyTo(bytes, 64);
    return bytes;
}
static byte[] MakeWoff2(byte[] table) {
    byte[] compressed = CompressBytes(table, true);
    byte[] bytes = new byte[54 + compressed.Length];
    "wOF2"u8.CopyTo(bytes);
    Write32(bytes, 4, 0x00010000);
    Write32(bytes, 8, (uint)bytes.Length);
    bytes[13] = 1;
    Write32(bytes, 16, (uint)(28 + table.Length));
    Write32(bytes, 20, (uint)compressed.Length);
    bytes[48] = 63;
    "name"u8.CopyTo(bytes.AsSpan(49));
    bytes[53] = (byte)table.Length;
    compressed.CopyTo(bytes, 54);
    return bytes;
}
static byte[] MakeEot(byte[] sfnt) {
    using(var output = new System.IO.MemoryStream()) {
        using(var writer = new System.IO.BinaryWriter(output, System.Text.Encoding.Unicode, true)) {
            writer.Write(new byte[80]);
            for(int index = 0; index < 5; index++) {
                writer.Write((ushort)0);
                writer.Write((ushort)0);
            }
            writer.Write(0x50475342u);
            writer.Write(1252u);
            writer.Write((ushort)0);
            writer.Write((ushort)0);
            writer.Write(0u);
            writer.Write((uint)sfnt.Length);
            writer.Write(sfnt);
            writer.Write(sfnt);
        }
        byte[] bytes = output.ToArray();
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(bytes, (uint)bytes.Length);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(4), (uint)sfnt.Length);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(8), 0x00020002);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(12), 0x20);
        bytes[32] = 2;
        bytes[34] = 0x4c;
        bytes[35] = 0x50;
        return bytes;
    }
}
sealed class ChunkedInput : System.IO.MemoryStream {
    readonly int chunkSize;
    internal ChunkedInput(byte[] input, int chunkSize) : base(input, false) {
        this.chunkSize = chunkSize;
    }
    internal int AsyncBytesRead { get; private set; }
    public override int Read(byte[] buffer, int offset, int count) {
        return base.Read(buffer, offset, Math.Min(count, chunkSize));
    }
    public override int Read(Span<byte> buffer) {
        return base.Read(buffer.Slice(0, Math.Min(buffer.Length, chunkSize)));
    }
    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) {
        cancellationToken.ThrowIfCancellationRequested();
        int count = base.Read(buffer.Span.Slice(0, Math.Min(buffer.Length, chunkSize)));
        AsyncBytesRead += count;
        return ValueTask.FromResult(count);
    }
}

'@)
    Invoke-DotNet @('restore', $project, '--configfile', $config)
    Invoke-DotNet @('build', $project, '-c', 'Release', '--no-restore')
    & (Join-Path $PSScriptRoot 'verify-examples.ps1') -RunDirectory $run -Version $Version
    foreach($strictValidation in @('false', 'true')) {
        Invoke-DotNet @('run', '--project', $project, '-c', 'Release', '--no-build', '--no-restore', '--', $Version, $strictValidation)
    }
    $dependency = [IO.Compression.ZipFile]::OpenRead($SpdxPackage)
    try {
        $assemblyEntry = $dependency.GetEntry('lib/net10.0/Spdx.Expressions.dll')
        $expectedAssembly = Join-Path $run 'Spdx.Expressions.dll'
        [IO.Compression.ZipFileExtensions]::ExtractToFile($assemblyEntry, $expectedAssembly)
        $expectedHash = (Get-FileHash -LiteralPath $expectedAssembly).Hash
        if((Get-FileHash -LiteralPath (Join-Path $consumer 'bin/Release/net10.0/Spdx.Expressions.dll')).Hash -cne $expectedHash) {
            throw 'The isolated consumer loaded a different SPDX assembly.'
        }
        $toolArchive = [IO.Compression.ZipFile]::OpenRead((Join-Path $feed "Font.Metadata.Tool.$Version.nupkg"))
        try {
            foreach($notice in @('LICENSE', 'THIRD-PARTY-NOTICES.md', 'data/UPSTREAM-README.md', 'data/UPSTREAM-XML-README.md')) {
                $reader = [IO.StreamReader]::new($dependency.GetEntry($notice).Open())
                try { $expected = $reader.ReadToEnd() } finally { $reader.Dispose() }
                $entry = $toolArchive.GetEntry('tools/net10.0/any/notices/Spdx.Expressions/' + [IO.Path]::GetFileName($notice))
                if($null -eq $entry) { throw "Missing bundled SPDX notice: $notice" }
                $reader = [IO.StreamReader]::new($entry.Open())
                try { $actual = $reader.ReadToEnd() } finally { $reader.Dispose() }
                if($actual -cne $expected) { throw "Bundled SPDX notice changed: $notice" }
            }
        } finally { $toolArchive.Dispose() }
    } finally { $dependency.Dispose() }
    $toolPath = Join-Path $run 'tool'
    Invoke-DotNet @('tool', 'install', 'Font.Metadata.Tool', '--version', $version,
        '--tool-path', $toolPath, '--configfile', $config)
    $toolName = if($IsWindows) { 'font-metadata.exe' } else { 'font-metadata' }
    $executable = Join-Path $toolPath $toolName
    $help = & $executable --help
    if($LASTEXITCODE -ne 0 -or ($help -join "\n") -notmatch 'inspect <path>') {
        throw 'Installed tool did not report its current capabilities.'
    }
    $actualVersion = & $executable --version
    if($LASTEXITCODE -ne 0 -or ($actualVersion.Trim() -split '\+')[0] -ne $version) {
        throw ('Installed tool version does not match {0}.' -f $version)
    }
    & (Join-Path $PSScriptRoot 'test-cli-verification.ps1') -Executable $executable -WorkDirectory (Join-Path $run 'cli')
    # Build the release ZIP once, then verify the exact archive that prepare-release copies.
    $payload = Join-Path $run 'portable-payload'
    New-Item -ItemType Directory -Path $payload -Force | Out-Null
    $toolArchive = [IO.Compression.ZipFile]::OpenRead((Join-Path $feed "Font.Metadata.Tool.$Version.nupkg"))
    try {
        foreach($name in @('LICENSE', 'README.md')) {
            $entry = $toolArchive.GetEntry($name)
            if($null -eq $entry) { throw "Tool package is missing $name." }
            [IO.Compression.ZipFileExtensions]::ExtractToFile($entry, (Join-Path $payload $name))
        }
        $prefix = 'tools/net10.0/any/'
        foreach($entry in $toolArchive.Entries) {
            if(-not $entry.FullName.StartsWith($prefix, [StringComparison]::Ordinal) -or -not $entry.Name) { continue }
            $relative = $entry.FullName.Substring($prefix.Length)
            if($relative -eq 'DotnetToolSettings.xml') { continue }
            $destination = [IO.Path]::GetFullPath((Join-Path $payload $relative))
            if(-not $destination.StartsWith($payload + [IO.Path]::DirectorySeparatorChar, [StringComparison]::Ordinal)) {
                throw 'Portable entry escapes its payload.'
            }
            New-Item -ItemType Directory -Path (Split-Path $destination -Parent) -Force | Out-Null
            [IO.Compression.ZipFileExtensions]::ExtractToFile($entry, $destination)
        }
    } finally { $toolArchive.Dispose() }
    $usage = "Font.Metadata.Tool $Version`nRequires the .NET 10 runtime.`nRun: dotnet Font.Metadata.Tool.dll --help`n"
    [IO.File]::WriteAllText((Join-Path $payload 'RUNNING.txt'), $usage)
    $portableZip = Join-Path $feed "font-metadata-$Version-portable.zip"
    [IO.Compression.ZipFile]::CreateFromDirectory($payload, $portableZip)
    $portable = Join-Path $run 'portable'
    [IO.Compression.ZipFile]::ExtractToDirectory($portableZip, $portable)
    $deps = Get-Content -LiteralPath (Join-Path $portable 'Font.Metadata.Tool.deps.json') -Raw | ConvertFrom-Json -AsHashtable
    $runtimeTarget = $deps.targets[$deps.runtimeTarget.name]
    foreach($id in @('Font.Metadata.Tool', 'Font.Metadata.Spdx', 'Font.Metadata')) {
        $key = "$id/$Version"
        if(!$runtimeTarget.Contains($key) -or !$deps.libraries.Contains($key)) {
            throw "Tool dependency manifest is missing the packaged version of $id ($Version)."
        }
        if($id -ne 'Font.Metadata.Tool') {
            $dll = Join-Path $portable "$id.dll"
            $runtimeAsset = $runtimeTarget[$key].runtime["$id.dll"]
            if($runtimeAsset.assemblyVersion -cne [Reflection.AssemblyName]::GetAssemblyName($dll).Version.ToString() -or
                $runtimeAsset.fileVersion -cne [Diagnostics.FileVersionInfo]::GetVersionInfo($dll).FileVersion) {
                throw "Tool dependency manifest versions differ from the packaged $id.dll."
            }
        }
    }
    if((Get-FileHash -LiteralPath (Join-Path $portable 'Spdx.Expressions.dll')).Hash -cne $expectedHash) {
        throw 'Portable SPDX assembly differs from the restored dependency.'
    }
    if([IO.File]::ReadAllText((Join-Path $portable 'LICENSE')) -cne $expectedLicense) {
        throw 'Portable CLI license text mismatch.'
    }
    if([IO.File]::ReadAllText((Join-Path $portable 'README.md')) -cne $toolReadme) {
        throw 'Portable README differs from the verified tool package README.'
    }
    $entryPoint = Join-Path $portable 'Font.Metadata.Tool.dll'
    $help = & dotnet $entryPoint --help
    if($LASTEXITCODE -ne 0 -or ($help -join "`n") -notmatch 'Usage: font-metadata') { throw 'Portable CLI help failed.' }
    $actual = & dotnet $entryPoint --version
    if($LASTEXITCODE -ne 0 -or ($actual.Trim() -split '\+')[0] -cne $Version) { throw 'Portable CLI version mismatch.' }
    & (Join-Path $PSScriptRoot 'test-cli-verification.ps1') -Executable 'dotnet' -Prefix @($entryPoint) -WorkDirectory (Join-Path $run 'portable-cli')
    Write-Host 'PackageReference consumer, documentation examples, installed dotnet tool and portable checks passed.'
    Write-Host "Verified packages: $feed"
} finally {
    $env:NUGET_PACKAGES = $originalPackages
    Pop-Location
}
