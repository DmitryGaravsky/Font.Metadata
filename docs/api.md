# API

Package: `Font.Metadata`. Namespace: `Fonts.Metadata`. Target: `net10.0`. All public types in the core package use this namespace, including types whose source files are grouped under Reading, Inspection, Diagnostics and Licensing; no additional namespace imports are needed.

## Public types

```text
FontMetadataReader                 static reading operations
├── Probe, ProbeAs                 candidate status, facts and inspection length from a span
├── ProbeStream, ProbeStreamAs     the same checks from a seekable stream
├── Read / ReadFile                 complete metadata or an exception
└── Inspect / InspectFile           result with partial metadata and diagnostics

FontInspectionResult
├── Status                         FontReadStatus
├── Faces                          IReadOnlyList<FontMetadata.Face> (never null)
├── Metadata?                      FontMetadata
│   ├── Format                     FontFormat
│   ├── Faces                      IReadOnlyList<FontMetadata.Face>
│   │   ├── Source                  FontFaceSource (Container / EotMain / EotEudc)
│   │   ├── DirectoryStatus         FontSectionStatus
│   │   ├── NameTableStatus         FontSectionStatus
│   │   ├── Os2TableStatus          FontSectionStatus
│   │   ├── HeadTableStatus         FontSectionStatus
│   │   ├── Head?                   FontHeader
│   │   ├── MaxpTableStatus         FontSectionStatus
│   │   ├── GlyphCount?             ushort
│   │   ├── TableInventory?         FontTableInventory (Status and Entries)
│   │   ├── UnicodeCoverage?        FontUnicodeCoverage
│   │   ├── VariationAxes?          FontVariationAxes
│   │   └── NameRecords             IReadOnlyList<FontMetadata.NameRecord>
│   ├── XmlMetadata?               FontXmlMetadata (WOFF/WOFF2 container section)
│   ├── EotHeaderStatus            FontSectionStatus
│   └── Eot?                       FontMetadata.EotHeader (independent facts)
└── Diagnostics                    IReadOnlyList<FontDiagnostic>

FontReadOptions
├── IncludeUnicodeCoverage / IncludeVariationAxes / IncludeTableInventory
└── Limits                         FontReadLimits

FontLicenseAnalyzer.Analyze(Face)
└── FontLicenseAnalysis
    ├── IsSourceComplete           completeness of the name table
    └── Hints                      IReadOnlyList<FontLicenseHint>
        ├── Identifier / IdentifierKind / RuleId
        └── SourceRecord           original FontMetadata.NameRecord
```

Metadata and diagnostics are immutable. Scalar ranges are readonly value types. Nested models do not capture an outer instance. Collections do not expose mutable backing storage; results retain neither input buffers nor streams. An empty collection or a null property is interpreted together with its status, rather than as proof of absent source data.

## Compatibility and evolution

The 1.x compatibility policy takes effect with 1.0.0. Package validation for 1.3.0 compares both public libraries against their 1.0.0 packages.

| Surface | Commitment for 1.x |
| --- | --- |
| .NET callers | Existing supported calls continue to compile and existing compiled net10.0 consumers continue to run. Preserve public type and assembly identities, member signatures, parameter names, optional argument defaults and nullability contracts. Review new overloads for ambiguity. Removing a supported target or making an incompatible API change requires a new major version. |
| SPDX adapter | The public registry, parser and validation types from Spdx.Expressions are part of the adapter contract. Review the exact dependency version and its types when upgrading. The core reader stays independently usable. |
| Results and failures | Preserve immutable results, stream ownership and position rules, cancellation and I/O exceptions, and strict `Read` versus recoverable `Inspect` behavior. A verified zero, an empty value, an unavailable value and a proven missing section keep their distinct meanings. Preserve face and record source indexes, including gaps, and the documented coordinate system for each offset. |
| Enums and diagnostics | Existing enum values keep their numeric values and meanings. Handle unfamiliar values explicitly. Diagnostic codes and license rule IDs keep their meanings. Use codes for decisions and messages for display. |
| Processing and recognition | Review changes to default limits, preferred-name selection and license recognition against existing inputs. Document observable fixes and rule or catalog updates. Retain exact source evidence, distinguish recognition and syntax profiles from registry identity, and preserve the meaning of source and analysis completeness. |

An optional analysis owns its completeness, limits and diagnostics. A face-level Unicode coverage or variation-axis analysis may be incomplete while the default inspection still returns its verified names. Extended XML metadata retains its container source even when the container holds several faces. The WOFF XML section participates in overall completeness. With the optional face analyses disabled, container framing and baseline metadata still determine the inspection status and strict read outcome.

The CLI publishes its own [versioned JSON contract](cli.md#json-contract-schema-version-1). The [package compatibility check](testing.md#package-compatibility) covers the two library packages.

## Probing a candidate

`FontMetadataReader.Probe(ReadOnlySpan<byte> data, int maxTables = 4096)` checks the start of the supplied span and returns a readonly `FontProbeResult`. With a positive limit the warmed span path produces a result for any byte sequence without managed allocations. A zero or negative `maxTables` throws `ArgumentOutOfRangeException`, including for empty input. Each call checks one caller-selected origin.

```csharp
using System;
using System.IO;
using Fonts.Metadata;

byte[] buffer = File.ReadAllBytes("example.ttf");
int offset = 0;
ReadOnlySpan<byte> candidate = buffer.AsSpan(offset);
FontProbeResult probe = FontMetadataReader.Probe(candidate);
if(probe.Status == FontProbeStatus.Candidate) {
    FontInspectionResult inspection = FontMetadataReader.Inspect(candidate.Slice(0, probe.Length));
    Console.WriteLine(inspection.Status);
}
```

The examples load small, known files to illustrate probing a byte array. For an existing buffer, set `offset` to the candidate's starting position. For large or untrusted files, use a seekable stream or enforce an input limit before loading bytes. `Length` only selects the inspection slice. In particular, it can include trailing resource bytes for a collection or omit final alignment padding for a standalone SFNT.

`ProbeStream(Stream stream, int maxTables = 4096, CancellationToken cancellationToken = default)` uses the range from the current `Position` to `Length`. A position at or beyond the end gives an empty range. The stream must be readable and seekable. Null, unreadable and non-seekable streams throw `ArgumentNullException`, `ArgumentException` and `NotSupportedException`, respectively. The call restores the original position and leaves the stream open. I/O, cancellation and position restoration errors propagate. A read that ends inside the requested range despite the reported length throws `EndOfStreamException`. Cancellation is checked between synchronous reads. A blocked read follows the stream's own behavior.

The stream probe reads the signature, then the selected fixed header and, for SFNT, directory records in bounded chunks. It checks all declared ranges against the available length without reading table bodies, TTC offsets or compressed payloads. A structurally valid stream candidate whose inspection length exceeds `int.MaxValue` is rejected with `FM_LIMIT_EXCEEDED` and `Length = 0`. A small container can still be a candidate in a larger stream.

| `FontProbeStatus` | `Format` | `Length` |
| --- | --- | --- |
| `NotRecognized` | `Unknown`, including when the signature is incomplete | 0 |
| `Rejected` | Recognized format with a failed probe check | 0 |
| `Candidate` | Recognized format whose probe checks passed | Positive, within the available range and representable as an `int` |

| Format | Checks for `Candidate` | Inspection length |
| --- | --- | --- |
| SFNT | Flavor `0x00010000`, `OTTO`, `true` or `typ1`. Complete 12-byte header, 1 through `maxTables` entries, complete directory and all declared table ranges inside the input. Nonempty tables start at or beyond the end of the directory. | The greatest of the directory end and every table range end, including zero-length ranges. |
| TTC/OTC | Version 1.0 or 2.0, positive face count and an offset array that fits. The probe checks the array size in constant time. | The full available input range. |
| WOFF | Complete 44-byte header, a supported SFNT flavor, 1 through `maxTables` entries and a declared length from `44 + 20 × TableCount` through the input length. | Declared length. |
| WOFF2 | Complete 48-byte header, a supported SFNT flavor or `ttcf`, 1 through `maxTables` global entries and a declared length from 48 through the input length. The compressed size is positive and fits within the declared length after the header. | Declared length. |
| EOT | Magic `0x504C` in little-endian order at byte 34, at least 82 input bytes and version `0x00010000`, `0x00020001` or `0x00020002`. The declared container length is at least 82 and fits in the input. The positive font data size fits within the declared length after the minimum header. | Declared container length. |

Leading four-byte signatures take precedence over EOT magic. EOT needs both magic bytes for recognition, and a complete probe header with an unknown EOT version is rejected. The checks use a single pass through the SFNT directory and constant work for the other formats. Use `Inspect` to read metadata, check table-to-table overlaps and web font directories, and decode payloads.

`SfntFlavor` and `TableCount` report the complete fields when present in SFNT, WOFF or WOFF2, including on rejection. Unavailable fields are null and zero, respectively. `Facts` contains observations for candidates. For SFNT, `NameTable`, `HeadTable` and `OutlineTable` require nonempty entries (`glyf`, `CFF ` or `CFF2` for outlines). `EmptyTable` records a zero-length entry, and `UnorderedTags` records a directory whose tags are not strictly increasing. `NonzeroReserved` records a nonzero reserved field in WOFF or WOFF2. Each flag permits a candidate result.

`SfntSearchFieldsMatch` compares the three on-disk search fields with the values derived from the declared standalone SFNT table count. It is null until the full header is available and false when the count is zero or an expected value exceeds the on-disk field width. `SfntDirectoryFits` reports whether the header and declared records fit in the available range, even if a record is invalid or the count exceeds the probe limit. It is null until the count is available. Both observations are independent of candidate status and are null for other formats.

`DeclaredContainerLength` is the unsigned length field for WOFF, WOFF2 or recognized EOT once available. It survives rejection. Once EOT magic matches, `EotFacts` contains `Version`, `IsVersionSupported`, `HasCompletePrefix`, `FontDataSize` and `DeclaredSizesFit`. The two declared sizes fit when the total length accommodates the 82-byte prefix plus a positive payload size. This calculation uses the declared fields alone. The prefix flag records actual availability through Padding1.

On rejection, `DiagnosticCode` is a [diagnostic code](diagnostics.md), `ByteOffset` is relative to the span start or original stream position, and `TableIndex` identifies the implicated zero-based SFNT record when applicable. A truncated fixed header reports the first missing byte. A truncated SFNT directory also reports the first incomplete record. Complete headers are checked before their fields. For WOFF and WOFF2, the flavor is checked before the count, then the length and any compressed size. In EOT, the version is checked before the two sizes. In SFNT, the count is checked before directory size and table ranges. Records are checked in index order with the start field before the length field. An oversized stream slice reports the length field for WOFF, WOFF2 and EOT, the first SFNT record field that made the extent unrepresentable, or a null offset for TTC/OTC. Other outcomes leave all three diagnostic properties null.

### Selecting the expected format

Use `ProbeAs(ReadOnlySpan<byte> data, FontFormat expectedFormat, int maxTables = 4096)` or `ProbeStreamAs(Stream stream, FontFormat expectedFormat, int maxTables = 4096, CancellationToken cancellationToken = default)` to check a particular container's signature and apply its probe rules. Use the same `FontReadOptions.ExpectedFormat` with `Inspect` or `Read` and their file and stream variants. A signature mismatch gives `NotRecognized` from probes and inspection, and `FontReadException` from strict reads. Null in the options selects automatic recognition. `FontFormat.Unknown` and undefined enum values throw `ArgumentOutOfRangeException` when supplied explicitly.

This is useful when the caller has independently identified an EOT container. An EOT length of 256 begins with the TrueType SFNT signature. Explicit EOT selection checks magic at byte 34 and can recover the EOT interpretation at that same origin.

```csharp
using System;
using System.IO;
using Fonts.Metadata;

byte[] buffer = File.ReadAllBytes("example.eot");
int offset = 0;
ReadOnlySpan<byte> candidate = buffer.AsSpan(offset);
FontProbeResult probe = FontMetadataReader.ProbeAs(candidate, FontFormat.Eot);
if(probe.Status == FontProbeStatus.Candidate) {
    var options = new FontReadOptions { ExpectedFormat = FontFormat.Eot };
    FontInspectionResult inspection = FontMetadataReader.Inspect(candidate.Slice(0, probe.Length), options);
    Console.WriteLine(inspection.Status);
}
```

In explicit EOT inspection, matched magic with fewer than 82 available bytes yields `FM_INVALID_EOT_HEADER`. A complete prefix with an unsupported version yields `Unsupported` and `FM_UNSUPPORTED_FORMAT`, with EOT identified. For oversized inputs, inspection checks the expected signature within the input budget and reports a mismatch if the available prefix establishes one. Otherwise, it reports the input limit and retains the format if the signature was confirmed.

## Ordinary reading

```csharp
using System;
using Fonts.Metadata;

FontMetadata font = FontMetadataReader.ReadFile("example.otf");
foreach(FontMetadata.Face face in font.Faces) {
    Console.WriteLine($"{face.Index}: {face.FullName ?? face.FamilyName}");
    Console.WriteLine($"Vendor: {face.VendorId}; fsType: {face.EmbeddingPermissions}");
}
```

`Read` and `Inspect` share one parser. `Read` returns only when the overall status is `Complete`, including a complete result with warnings. Otherwise:

- `Unsupported` throws `FontFeatureNotSupportedException : NotSupportedException`.
- `NotRecognized`, `Partial` and `Failed` throw `FontReadException : IOException`.
- Both exceptions expose the full `FontInspectionResult` through `Result`.

Missing optional metadata tables or a missing family string do not by themselves fail reading. “Complete” is limited to the [supported metadata](formats.md); this is not a full font validator.

## Inspection with partial results

```csharp
using System;
using Fonts.Metadata;

FontInspectionResult result = FontMetadataReader.InspectFile("example.ttc");
Console.WriteLine($"Read status: {result.Status}");
foreach(FontMetadata.Face face in result.Faces) {
    Console.WriteLine($"Face {face.Index}: name={face.NameTableStatus}, OS/2={face.Os2TableStatus}");
    foreach(FontMetadata.NameRecord record in face.NameRecords) {
        Console.WriteLine($"Record {record.Index}, name ID {record.NameId}: {record.Value}");
    }
    if(face.EmbeddingPermissions is ushort flags) {
        Console.WriteLine($"Raw embedding flags: 0x{flags:X4}");
    }
}
foreach(FontDiagnostic diagnostic in result.Diagnostics) {
    Console.WriteLine($"{diagnostic.Severity} {diagnostic.Code}: {diagnostic.Message}");
    Console.WriteLine($"Face={diagnostic.FaceIndex}, table={diagnostic.TableTag}, offset={diagnostic.ByteOffset}, tableOffset={diagnostic.TableByteOffset}");
}
```

`FontInspectionResult.Faces` is a non-null, read-only view of `Metadata.Faces`, or an empty read-only collection when `Metadata` is null. It preserves the original face objects, source order, indexes and unreadable-face placeholders; it does not filter to complete faces. No metadata is fabricated and `Metadata` remains nullable. Container facts such as `Format` and the EOT header still require checking `Metadata`.

An empty `Faces` collection does not establish success or the absence of container metadata. A recognized container can retain metadata without enumerable faces. Use `Status` for overall completeness and each face's section statuses for its available data. `Metadata is { } metadata` checks whether container metadata is present; it does not establish successful reading. Diagnostics explain the outcome, but checking for error-severity entries is not a substitute for `Status`: `NotRecognized` can have no diagnostics, and a diagnostic limit can replace errors with a truncation warning.

A broken `name` table does not discard readable `OS/2` fields. A broken name record does not discard subsequent valid records. A broken TTC face does not discard other readable faces. Faces whose directories cannot be read remain as bounded placeholders with their original `Index`; a face limit omits indexes beyond the inspected prefix. Unknown container versions or truncated collection offset arrays can prevent face enumeration entirely.

Source record indexes also survive skipped records. Readable record values survive an unreadable format-1 language tag, with a null `LanguageTag` and a diagnostic. Such records remain available as source evidence but are excluded from preferred values; a valid alternative is used, or the preferred property remains null. See [status semantics](diagnostics.md).

## Inputs and resource ownership

`Read` and `Inspect` each accept:

| Input | Contract |
| --- | --- |
| `byte[]` | Null is rejected; input is not retained |
| `byte[], int offset, int count` | The slice is the container origin; invalid ranges throw |
| `ReadOnlySpan<byte>` | Parses without retaining the span |
| `ReadOnlyMemory<byte>` | Same parser and ownership as the span overload |
| `Stream` | Reads from current position; caller retains ownership |
| `ReadFile(string path)` / `InspectFile(string path)` | Opens and closes its own file stream |
| `ReadAsync(Stream stream)` / `InspectAsync(Stream stream)` | Awaits input from a caller-owned stream at its current position |
| `ReadFileAsync(string path)` / `InspectFileAsync(string path)` | Opens its own file stream for asynchronous input and closes it on completion |

All operations accept optional `FontReadOptions? options = null` and `CancellationToken cancellationToken = default`.

Offsets in diagnostics are relative to the supplied container origin, including for slices and streams positioned within a larger file. There is no implicit search or carving. TTC table offsets are relative to that same collection origin.

Seekable streams have their original position restored in `finally`, including after parse failure, I/O failure or cancellation. Position restoration itself can throw if the stream no longer permits seeking. Non-seekable streams are consumed. No caller-owned stream is disposed. Streams are buffered up to the configured input limit, with at most one extra byte consumed to detect oversized input.

Invalid arguments, I/O errors and cancellation propagate as exceptions. The asynchronous methods report exceptions through their returned `Task`. `Inspect` and `InspectAsync` preserve expected font-data failures as diagnostics. `ReadAsync` and `ReadFileAsync` use the same strict exception rules as `Read` and `ReadFile`.

All four asynchronous methods accept optional `FontReadOptions` and `CancellationToken` parameters. They await `Stream.ReadAsync`, including the one-byte limit probe, and pass the token to each read. Cancellation is cooperative around reads and during parsing. Interrupting a pending read depends on the stream implementation. File opening and parsing run synchronously.

```csharp
using System.Threading;
using System.Threading.Tasks;
using Fonts.Metadata;

FontInspectionResult result = await InspectFontAsync("example.ttf", CancellationToken.None);
static Task<FontInspectionResult> InspectFontAsync(string path, CancellationToken token) {
    return FontMetadataReader.InspectFileAsync(path, cancellationToken: token);
}
```

Do not mutate input memory or concurrently reposition a stream during a call. Independent calls are safe to run concurrently; operation budgets and caches are independent.

## Limits

```csharp
using Fonts.Metadata;

var options = new FontReadOptions {
    Limits = new FontReadLimits {
        MaxInputBytes = 32 * 1024 * 1024,
        MaxFaces = 64,
        MaxNameRecords = 2048,
        MaxDiagnostics = 100
    }
};
FontInspectionResult result = FontMetadataReader.InspectFile("example.ttc", options);
```

Options and limits are sealed with init-only properties, so an operation can safely retain its validated options without a mutable snapshot.

| Limit | Default | Accounting |
| --- | ---: | --- |
| `MaxInputBytes` | 128 MiB | Whole supplied input; oversized input is rejected before parsing |
| `MaxTableBytes` | 16 MiB | Each supported metadata table |
| `MaxFaces` | 256 | Inspected collection/EOT faces, including unreadable main payloads |
| `MaxTablesPerFace` | 4096 | Directory entries; an oversized directory is not processed |
| `MaxNameRecords` | 4096 | Source records per distinct name table, including invalid ones |
| `MaxNameStringBytes` | 4 MiB | Distinct encoded string bytes attempted per name table (including referenced language tags), or per EOT header (four strings plus RootString) |
| `MaxTotalNameStringBytes` | 16 MiB | Same string work across the whole container |
| `MaxDiagnostics` | 256 | Container-wide slots for baseline and optional section diagnostics combined, including suppression markers |
| `MaxTotalDecodedBytes` | 128 MiB | All decompression output/work, including discarded bytes, secondary MTX streams and failed attempts |
| `MaxTotalCmapWork` | 1,048,576 | cmap encoding records, groups, segments and individual glyph-array entries examined per container |
| `MaxTotalUnicodeRanges` | 65,536 | Compact ranges retained from distinct cmap tables per container |
| `MaxTotalVariationAxes` | 16,384 | fvar axis records examined across distinct tables, including invalid records |
| `MaxMtxPayloadBytes` | 64 MiB | LZ plus optional RLE output of all three streams of one MTX payload |
| `MaxExpansionRatio` | 1000 | Work per compressed unit divided by its compressed input length |
| `MaxWoff2Tables` | 16384 | Global WOFF2 dictionary entries |
| `MaxWoff2TableReferences` | 1048576 | All traversed collection references, including duplicates and skipped faces |
| `MaxXmlMetadataBytes` | 1 MiB | Inclusive declared and verified decompressed XML length |
| `MaxXmlDepth` | 32 | Inclusive XML element nesting with root at depth 1 |
| `MaxRetainedDecodedBytes` | 64 MiB | Simultaneously live controlled buffer capacities, including LZ windows, XOR copies and resize overlap |

All limits must be positive. `MaxInputBytes` must also be at most `Array.MaxLength - 1`. Invalid options throw before reading. These limits bound processing work, not exact managed heap use; strings, records, diagnostics and buffering have additional overhead.

Baseline diagnostics take priority across all faces. Distinct optional sections share the remaining diagnostic slots in processing order. A shared table reuses its section and diagnostics on each referencing face. If optional messages overflow the remaining slots, the last available optional slot contains `FM_DIAGNOSTICS_TRUNCATED`. If baseline diagnostics use every slot, the optional lists are empty. Section statuses still describe the underlying data.

Repeated string references with the same range and encoding are decoded once per table. Exact shared table ranges with the same tag are parsed once across faces, including preferred-value selection. Repeated references to decoded strings reuse normalization results, including blank values. Invalid decode attempts count against string budgets; recovery never resets budgets. Strings that exceed a budget are skipped, allowing later smaller or already decoded strings to survive. A limit is reported explicitly and never silently produces `Complete`.

WOFF applies the ratio to each compressed table; WOFF2 to its full Brotli stream; MTX to each LZCOMP stream including that stream's optional RLE work. During recovery from a truncated or overlapping WOFF2 range, only available input before a bounded optional block contributes to the ratio; absent or conflicting bytes cannot enlarge the budget. Non-RLE output is counted once. Main and EUDC share the total work budget, while each MTX payload has its own payload cap. Failed work is not refunded; unused budget remains available to independent data. Raw/XOR copies consume retained capacity but are not decompression work. Retained capacity excludes caller input, returned strings, fixed scratch space and codec internals.

A WOFF2 face limit still requires bounded traversal of the remaining descriptors to locate compressed data. Every reference consumes the reference budget. Loss of framing or exhaustion of that budget prevents guessing the compressed start.

## EOT header and provenance

`EotHeaderStatus` is Missing with null `Eot` for non-EOT inputs, NotRead before EOT parsing (including input limits), Invalid for a malformed header without additional facts, and Partial when some facts survive. Complete refers to header structure independently of payload decoding.

`EotHeader` exposes nullable `FormatVersion` and `Flags` (uint), `EmbeddingPermissions` (ushort), `FamilyName`, `StyleName`, `FullName`, `Version` (strings), and `EudcCodePage`, `EudcFlags`, `EudcFontDataSize` (uint). FormatVersion is the container version; Version is header text. Nullable fields distinguish absence/unavailability from verified zero or empty values. Header strings preserve whitespace and NULs. RootString and Signature are not published.

`Face.Source` is `FontFaceSource.Container` for SFNT/TTC/WOFF/WOFF2, `EotMain` for index 0, and `EotEudc` for index 1. EUDC never becomes index 0 after main failure. Header facts never replace face fields or create name records. The overall Format stays Eot.

## Face and record properties

`FontMetadata.Face` exposes `Index`, `Source`, nullable raw `SfntFlavor`, `DirectoryStatus`, `NameTableStatus`, `Os2TableStatus`, `HeadTableStatus`, `MaxpTableStatus`, source `NameRecords`, `VendorId`, and nullable raw `ushort EmbeddingPermissions`. Zero flags are distinct from missing flags. Use `Head` for raw header fields, `GlyphCount` for the declared count and `TableInventory` for the optional directory entries. See [Headers and table inventory](#headers-and-table-inventory).

Preferred string properties are `FamilyName`, `SubfamilyName`, `FullName`, `PostScriptName`, `Version`, `Copyright`, `Trademark`, `Manufacturer`, `Designer`, `Description`, `VendorUrl`, `DesignerUrl`, `LicenseDescription` and `LicenseUrl`.

Each `FontMetadata.NameRecord` exposes `Index`, `NameId`, `PlatformId`, `EncodingId`, `LanguageId`, nullable `LanguageTag`, and unmodified decoded `Value`. Selection rules and supported encodings are in [Formats](formats.md).

## Extended WOFF metadata

WOFF and WOFF2 inspection always reports one `FontMetadata.XmlMetadata` section per container, including for a WOFF2 collection. The property is null for other formats.

| Status | Meaning | `XmlBytes` |
| --- | --- | --- |
| `Complete` | The block was verified and supported fields were extracted | Exact decompressed bytes |
| `Missing` | A complete header declares no block | Null |
| `NotRead` | The block location was unavailable or a configured limit stopped inspection | Exact decompressed bytes after a depth failure, otherwise null |
| `Invalid` | Block framing, compression, output length or document validation failed | Exact decompressed bytes after an XML failure, otherwise null |

`Fields` is empty whenever extraction fails. Complete results preserve ordered fields, ordered credit entries and ordered localized text, including repeats. The zero-based positions within these sequences identify individual occurrences. Read `Text.Language` for an explicit `xml:lang` or legacy `lang`, with `xml:lang` taking precedence if both occur. An untagged value has a null language. Values contain parsed character data, including inline text and XML newline/entity processing. Use `XmlBytes` for exact source representation. IDs and URLs are strings supplied by the publisher.

A block failure contributes a container diagnostic and affects overall completeness. `Inspect` can retain verified faces and XML bytes even when strict `Read` throws. The XML result is separate from the face name records and their license analyzers. See [format and recovery rules](formats.md#extended-woff-metadata).

## Optional catalog metadata

```csharp
using System;
using Fonts.Metadata;

var options = new FontReadOptions { IncludeUnicodeCoverage = true, IncludeVariationAxes = true };
var result = FontMetadataReader.InspectFile("example.ttf", options);
foreach(var face in result.Faces) {
    if(face.UnicodeCoverage is { Status: FontSectionStatus.Complete } coverage) {
        foreach(var range in coverage.Ranges)
            Console.WriteLine($"U+{range.Start:X4}..U+{range.End:X4}");
    }
    if(face.VariationAxes is { } variations) {
        foreach(var axis in variations.Axes)
            Console.WriteLine($"{axis.Tag} [{axis.Minimum}, {axis.Maximum}] (name ID {axis.NameId})");
    }
}
```

Both library switches default to false, leaving the corresponding face property null. With fvar reading enabled, `HasTableEntry` records whether the reader found an fvar directory entry, independently of how many axes it recovered. The CLI uses this evidence to show declared fvar tables by default. Its explicit audit flag also shows faces where the table is missing or its presence is unknown. A requested section always has a status. A partial result can retain verified ranges or axes. Its diagnostics belong to that face’s section and may be shared when several faces reference the same physical table. See [format boundaries](formats.md#optional-face-tables).

## License analysis

```csharp
using System;
using Fonts.Metadata;

FontInspectionResult inspection = FontMetadataReader.InspectFile("example.ttf");
foreach(FontMetadata.Face face in inspection.Faces) {
    FontLicenseAnalysis analysis = FontLicenseAnalyzer.Analyze(face);
    Console.WriteLine($"Source complete: {analysis.IsSourceComplete}");
    foreach(FontLicenseHint hint in analysis.Hints) {
        Console.WriteLine($"{hint.IdentifierKind} {hint.Identifier}: {hint.RuleId}, record {hint.SourceRecord.Index}");
    }
}
```

`Analyze(FontMetadata.Face)` rejects null with `ArgumentNullException`, performs no I/O and does not alter metadata or reading diagnostics. It uses all available ID 13/14 records, including nonpreferred languages and partial data. `SourceRecord` is the original record object. Results and collections are immutable with internal constructors.

`IsSourceComplete` is true only for `NameTableStatus.Complete` or `Missing`, independently of other tables and the overall read status. It does not describe recognition coverage. Missing names, unsupported text or an empty result do not establish that a font has no license.

`FontLicenseIdentifierKind.Spdx` denotes a supported individual identifier; `Family` denotes a known family without a sufficiently specific version or variant. Hints preserve conflicting evidence. They neither select a final license nor synthesize an expression. Compound declarations and exceptions are deliberately not simplified. See [Licensing](licensing.md) for rule IDs, ordering, vocabulary, URL rules and rejected cases.

## Capability helpers and deferred features

`FontMetadataReader.IsFormatSupported(format)` reports implemented container readers: `Sfnt`, `Collection`, `Woff`, `Woff2` and `Eot`. `HasFontExtension(path)` recognizes .ttf, .otf, .ttc, .otc, .woff, .woff2 and .eot case-insensitively. An extension is not evidence of valid or supported content.

There is no embedded-font search API. The [CLI](cli.md) exposes inspection and optional license analysis. License strings and embedding flags are source facts; they do not establish permission to use or redistribute a font.

## SPDX expression analysis

The optional `Font.Metadata.Spdx` package adds `FontSpdxAnalyzer`, `FontSpdxOptions`, `FontSpdxAnalysis`, `FontSpdxDeclaration` and `FontSpdxDiagnostic` in `Fonts.Metadata`. It reuses native AST and validation types from the `Spdx.Expressions` namespace; import that namespace when supplying the registry or parser/validation options. See [the complete API, recognition and limit contract](spdx.md). The reader and legacy hint API remain independent.

## Combined license evidence

`FontLicenseReportAnalyzer.Analyze` in `Font.Metadata.Spdx` combines one `FontInspectionResult` with zero or more explicitly supplied documents. It runs offline with an explicit SPDX registry. The inspection remains available through `FontLicenseReport.Inspection`, including the original read status and diagnostics.

```csharp
using System;
using System.IO;
using Fonts.Metadata;
using Spdx.Expressions;

var inspection = FontMetadataReader.InspectFile("Example.woff2");
var document = new FontLicenseDocumentInput(
    "distribution/OFL.txt", FontLicenseDocumentKind.License, File.ReadAllBytes("OFL.txt"),
    new FontLicenseDocumentBinding(FontLicenseScope.Container, basis: "Distribution README links this font to OFL.txt"));
var report = FontLicenseReportAnalyzer.Analyze(inspection, SpdxLicenseRegistry.Default, [document]);

foreach(var source in report.Documents) {
    Console.WriteLine($"{source.Identity} {source.Sha256} {source.Status}");
    foreach(var match in source.Evidence)
        Console.WriteLine(match.Evidence.SourceText);
}
```

- `NameSources` contains one entry per inspected face with its original face source, index and name-table status. It retains every decoded Name ID 13/14 record, including unknown URLs and duplicate localized values. Legacy hints and native SPDX declarations refer to their original record objects.
- `XmlSource` is scoped to the WOFF or WOFF2 container. Each license ID, URL and direct localized text child has a value, a local kind and a zero-based field index into `Metadata.Fields`. A text child's index addresses the field's `Values` list. The underlying metadata retains the verified decompressed XML bytes even when the XML is invalid. ID, URL and text recognition are independent. Supported publisher IDs `org.sil.ofl.1.1` and `org.openfontlicense.1.1` yield OFL-1.1 (`FXL001`). The exact `https://openfontlicense.org` URL with or without its trailing slash yields the OFL family (`FXL004`). Text uses the existing finite-name rules and whole-value SPDX analysis (`FXL002` for explicit declarations and `FXL003` for admitted bare expressions).
- Each document input supplies the original UTF-8 bytes, an identity such as an archive member path, a LICENSE/NOTICE role and any caller-provided bindings. Keep the input list and byte buffers stable during the call. The result retains the SHA-256 of the original bytes, including any BOM, and the entire decoded text, including its original line endings and leading U+FEFF if present. If UTF-8 decoding fails, the source keeps the hash and original bytes with `InvalidUtf8` status. Supply an unavailable input explicitly when acquisition fails.
- A binding identifies the container, a face by original source and index, an ordinal family name, or an unknown subject. Null `Section` covers the whole document. A section is a zero-based UTF-16 start and length in the complete text, counting any BOM. Only bindings containing a fragment's complete original range are attached to it. An unbound fragment remains available with an unknown relationship. The optional binding basis records how the caller established the association. Supply a shared document once with all its bindings. Its identity and hash are shared across those bindings.

Source and analysis statuses are independent. The summary's `IsSourceComplete` requires complete inspection and acquisition of all supplied documents. Each source exposes its own source and processing outcome. A partial font can still have complete analysis of the surviving evidence. An unreadable external document leaves that document's analysis incomplete. Invalid expression syntax is a processed attempt and retains native diagnostics. Parse limits, invalid binding ranges and the comparison limit can make analysis incomplete. A successfully processed NOTICE can have zero findings.

See the [CycloneDX 1.6 SCA example](examples/font-sca/README.md) for a standalone consumer that exports this provenance, including face-scoped document sections and partial inspection, to a BOM.

Potential conflicts refer back to original evidence locations. The report compares known, non-deprecated SPDX identifiers and expressions consisting of a single license or an OR choice of individual licenses. It reports disjoint alternatives on the same subject. Container and face scope are comparable when complete inspection establishes a single container face. Family scopes compare by supplied name. Unknown scopes and separate collection faces do not produce cross-scope conflicts. Two distinct explicit SPDX lines in a document are comparable when their bindings identify the same subject. Header and full-text matches within that document remain independent findings. The report preserves an expression such as `MIT OR Apache-2.0` as one declaration. The caller determines any final license conclusion.

`FontLicenseReportOptions` defaults to 16 documents, 1 MiB per document, 4 MiB of admitted bytes across documents, 64 bindings per document and 16,384 same-subject candidate pairs. Exceeding a byte limit skips that document and preserves later inputs that fit. The first input beyond the document count is omitted along with subsequent inputs. Document recognition uses the existing per-document options. Name analysis uses the existing per-face SPDX options. XML expression analysis uses the same SPDX limits once per container. The analyzer retains all available raw name and XML values when recognition reaches a limit.

## External license document analysis

`Font.Metadata.Spdx` also exposes an offline document analyzer in `Fonts.Metadata`.

```csharp
using System;
using Fonts.Metadata;
using Spdx.Expressions;

string text = "Components\r\nSPDX-License-Identifier: MIT OR Apache-2.0\r\n";
FontLicenseDocumentAnalysis result =
    FontLicenseDocumentAnalyzer.Analyze(text, SpdxLicenseRegistry.Default);
foreach(FontLicenseDocumentEvidence item in result.Evidence)
    Console.WriteLine($"{item.Origin} [{item.SourceStart}, {item.SourceLength}]: {item.SourceText}");
```

`Analyze(string text, SpdxLicenseRegistry registry, FontLicenseDocumentOptions? options = null, CancellationToken cancellationToken = default)` accepts already decoded text. The caller owns file discovery, decoding and document-to-font association. Analysis performs no I/O and makes no licensing decision. A null `text` or `registry` throws `ArgumentNullException`. A limit below 1 throws `ArgumentOutOfRangeException`. Cancellation throws `OperationCanceledException` without returning a partial result.

`FontLicenseDocumentAnalysis` contains `IsAnalysisComplete`, `RegistryIdentity`, a read-only `Evidence` list in source order and a nullable document-level `Diagnostic` of type `FontLicenseDocumentDiagnostic`. Every `FontLicenseDocumentEvidence` contains `Origin`, optional `Identifier`, and `SourceStart`, `SourceLength`, `SourceText`. Declarations additionally expose `ExpressionStart`, `ExpressionLength`, `ExpressionText`, `ParseResult` and nullable `ValidationResult`. Successful parses keep the native immutable SPDX AST and validation results. References remain unresolved and multiple declarations remain independent.

All document offsets are zero-based UTF-16 code-unit indexes into the supplied string. `SourceText` equals `text.Substring(SourceStart, SourceLength)`. A single initial U+FEFF is ignored for recognition and counted in offsets. A declaration's source fragment is the entire line excluding its BOM and line ending. Its parser input excludes surrounding ASCII spaces and tabs after the colon. An empty suffix has zero length and starts immediately after the colon. Native parse and validation spans are relative to `ExpressionText`; adding `ExpressionStart` maps a native span start to the document. Headers and bodies exclude their outer ASCII whitespace and retain their interior whitespace.

### Recognition profile

The `license-document-v1` recognition rules produce three kinds of evidence.

| Origin | Recognized evidence |
| --- | --- |
| `SpdxDeclaration` | The case-sensitive prefix `SPDX-License-Identifier:` at the start of a line after optional spaces/tabs, with the remainder as one expression. CRLF, LF and CR are line endings. Every admitted attempt is retained, including empty, invalid, unknown and repeated declarations. |
| `Header` | An exact standalone heading or introductory phrase listed in the catalog. Some phrases can wrap across lines. A heading declared unversioned in the catalog has a null identifier. |
| `FullText` | A complete body whose normalized SHA-256 matches a catalog entry. A heading retains its own range and identifier independently. |

Full-text recognition accepts a standalone body after optional front matter drawn from the following list. The body must continue to the end of the document except for trailing ASCII whitespace.

- Recognized headings and leading explicit SPDX declarations. A heading and a complete normative body can identify different licenses. Both entries retain their own source text.
- Single lines beginning with `Copyright ` (case-insensitive) or `© ` followed by a value.
- License-specific front matter declared in the catalog. For example, OFL accepts its FAQ lines and hyphen separators, and MIT accepts `All rights reserved.` after a copyright line. If multiple license-specific lines occur, the matched body must belong to a profile that admits all of them. [Microsoft MIT heading and copyright example](https://github.com/dotnet/dotnet/blob/main/LICENSE.TXT)

To compute the SHA-256 of a body, trim surrounding ASCII space, tab, CR and LF, replace each internal run of those characters with one ASCII space, and map curly double quotes to ASCII double quotes. Hash the resulting UTF-8 bytes without BOM. The comparison preserves case and all other punctuation. Bodies longer than 16,384 UTF-16 code units after normalization do not produce a full-text match. A modified, truncated or supplemented body can still yield heading or explicit declaration evidence. A filename or incidental mention contributes no evidence.

The embedded catalog covers selected published bodies for `MIT`, `OFL-1.1`, `OFL-1.0`, `Ubuntu-font-1.0`, `Apache-2.0`, `BSD-2-Clause`, `BSD-3-Clause`, `ISC` and `0BSD`. Coverage is limited to fingerprints in the catalog. OFL 1.1 accepts the SIL double-hyphen and SPDX em-dash variants. Apache-2.0 accepts the official terms with or without the publisher's exact appendix. When present in a recognized document, that appendix is included in the full-text range. [Embedded catalog](../Font.Metadata.Spdx/LicenseProfiles.json) · [SIL plaintext](https://openfontlicense.org/documents/OFL.txt) · [SPDX OFL 1.1](https://spdx.org/licenses/OFL-1.1.html) · [SPDX MIT](https://spdx.org/licenses/MIT.html) · [Apache-2.0 plaintext](https://www.apache.org/licenses/LICENSE-2.0.txt)

### Caller-supplied catalogs

Pass an immutable `FontLicenseDocumentCatalog` in `FontLicenseDocumentOptions.Catalog` for a single call. `Parse(string json, bool includeBuiltIn = false)` accepts a JSON array of profiles. By default the array replaces the built-in catalog. Passing `includeBuiltIn: true` adds the supplied profiles alongside the built-ins with collision checks. An empty replacement array leaves only explicit SPDX declaration recognition. The supplied `SpdxLicenseRegistry` continues to validate those declarations. Profile identifiers label text matches under the caller's catalog and there is no registry validation of those match labels.

```csharp
using System;
using System.Security.Cryptography;
using System.Text;
using Fonts.Metadata;
using Spdx.Expressions;

const string body = "Example permission. Example conditions.";
string digest = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(body)));
string profiles = $$"""
[
  {
    "identifier": "LicenseRef-Example",
    "headings": [{ "match": "wholeLineIgnoreCase", "text": "Example Terms" }],
    "bodySha256": ["{{digest}}"]
  }
]
""";
var options = new FontLicenseDocumentOptions {
    Catalog = FontLicenseDocumentCatalog.Parse(profiles, includeBuiltIn: true)
};
var result = FontLicenseDocumentAnalyzer.Analyze("Example Terms\n" + body, SpdxLicenseRegistry.Default, options);
```

Each profile requires `identifier` and `bodySha256`. The optional `headings` and `frontMatter` arrays default to empty. The optional `source` is an HTTP(S) reference for maintainers and is never fetched. Use ASCII letters, digits, hyphens and dots for identifiers, starting with a letter or digit. Use one to sixteen 64-digit hexadecimal SHA-256 strings per profile.

| Rule `match` | Meaning |
| --- | --- |
| `wholeLine` or `wholeLineIgnoreCase` | Compare the whole trimmed line with `text`, using ordinal case-sensitive or ordinal case-insensitive matching. |
| `wrappedPhrase` | Compare the whole phrase case-insensitively. Use single spaces in `text` where input spaces, tabs or line breaks may occur. |
| `prefixWithValue` | Require a case-insensitive leading `text` and at least one character after it. |
| `prefixWithExactSuffix` | Require a case-insensitive leading `text` followed by the exact ordinal `suffix`, allowing intervening ASCII spaces. |
| `separator` | Require a trimmed line of repetitions of the single character in `text`, with at least `minimumLength` occurrences (3 through 256). |

All rules require `match` and `text`. Headings support the first two rows and can set `unversioned: true` to report a null identifier. A matching heading or wrapped phrase retains the longest recognized source range. An explicit SPDX declaration line retains its own evidence even next to a wrapped phrase. Front matter can set `after: "copyright"` to require a preceding copyright line, skipping blank lines and explicit declarations. Identifiers may be up to 128 characters and rule text and suffixes may be up to 256 characters. Parsing accepts up to 262,144 UTF-16 code units of JSON, 64 profiles and 256 rules, including built-ins when merging. Headings that can match the same text must report the same identifier. Two `wholeLine` headings can distinguish `Terms` from `TERMS`. Using `wholeLineIgnoreCase` for either heading makes that pair overlap. Invalid, duplicate or ambiguous definitions throw `JsonException`. Parsing is offline and returns an immutable catalog that callers can reuse.

### Document limits and diagnostics

| Limit | Default | Behavior |
| --- | ---: | --- |
| `MaxSourceCharacters` | 1,048,576 | Rejects oversized strings before recognizing any evidence. Returns `FDL_SOURCE_CHARACTER_LIMIT` with null coordinates. |
| `MaxEvidence` | 256 | Keeps earlier entries in order and stops at the first omitted entry. Returns `FDL_EVIDENCE_LIMIT` with that entry's coordinates. |
| Native SPDX limits | Pinned parser and validator defaults | A parser limit is retained at its declaration and analysis continues. Validation diagnostic truncation is reported by the native result, whose occurrences are preserved. |

`IsAnalysisComplete` is false on a document or parser limit. Syntax errors, unknown identifiers and unresolved references remain evidence in an otherwise complete analysis. Native diagnostic truncation is separately visible on the declaration. See the [CLI document command](cli.md#external-license-documents) for the byte-read, digest and UTF-8 contract.

## Headers and table inventory

`Face.DirectoryStatus` reports the usable table declarations for every returned face, including placeholders. It is independent of `IncludeTableInventory` and of individual table contents. When requested, `TableInventory.Status` is the same value.

| Status | Meaning for a face directory |
| --- | --- |
| `Complete` | All declarations are verified. |
| `Partial` | Some unambiguous declarations survive incomplete validation. |
| `Invalid` | A structural error leaves no usable declarations. |
| `NotRead` | Processing was prevented, for example by a resource limit. |
| `Unsupported` | An unsupported directory or payload structure prevents reading declarations. |

`Missing` applies to individual tables and is never returned for a face directory. To work with the faces that have usable declarations, select `Complete` and `Partial` and keep their original `Index` and `Source`. The current CLI JSON projection retains its existing fields, including the status in the optional table inventory.

```csharp
using System;
using Fonts.Metadata;

var inspection = FontMetadataReader.InspectFile("example.ttf", new FontReadOptions { IncludeTableInventory = true });
foreach (var face in inspection.Faces) {
    if (face.Head is { } header)
        Console.WriteLine($"{header.FontRevision / 65536m} ({header.UnitsPerEm} units per em)");
    Console.WriteLine($"Directory {face.DirectoryStatus}, maxp {face.MaxpTableStatus} {face.GlyphCount}");
    foreach (var table in face.TableInventory!.Entries)
        Console.WriteLine($"{table.Tag} {table.Length} {table.StoredLength}");
}
```

`HeadTableStatus` and `MaxpTableStatus` describe independent reads. `Head` is null when no fields are available. `Head.FontRevision` preserves signed 16.16 bits (`0xffffffff` gives -1). `Created` and `Modified` are signed 64-bit seconds since 1904-01-01 UTC, including values outside the .NET date range. `UnitsPerEm`, `Flags`, `MacStyle` and `GlyphCount` preserve unsigned values including zero. Font version selection and rounding belong to the caller.

`TableInventory` is null by default. When enabled, its status and immutable entries describe the directory of each face in source order. Tags preserve all four bytes. Lengths are bytes. SFNT and TTC use the declared table length for both fields. WOFF reports original and individually stored lengths with `IsCompressed`. WOFF2 reports original length and the table's contribution before shared Brotli compression, including zero for a transformed loca. `TransformVersion` preserves the two flag bits and `IsTransformed` accounts for the null transform for the specific tag. EOT lengths describe the contained SFNT or decoded CTF. A directory entry records a declaration. Signature verification, hint validation and outline reconstruction are separate operations.
