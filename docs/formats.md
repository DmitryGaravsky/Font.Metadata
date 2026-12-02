# Formats and metadata

## Implemented readers

The 1.3.0 probe APIs check the fixed header at the start of a span or the current position of a seekable stream. For SFNT they also walk the directory and return the extent of its declared ranges. For WOFF, WOFF2 and EOT they return the checked container length. For TTC/OTC they check that the face-offset array fits and return the entire available range. Pass this length to `Inspect` to read the candidate. Header observations such as the SFNT directory fit and the declared wrapped-container length remain available on rejection. [Probe rules by format](api.md#probing-a-candidate)

For a standalone SFNT, the inspection slice ends at the greater of the directory end and the last declared table range end. Final four-byte alignment padding can fall outside the slice. For TTC/OTC the returned range can include bytes after the collection.

In automatic recognition, an EOT whose 32-bit little-endian length is 256 begins with a recognized SFNT signature. A caller with independent knowledge of the format can use `ProbeAs` or `ProbeStreamAs` and set `ExpectedFormat` in the reader options to check EOT at the same origin. Explicit EOT selection still requires the EOT magic and validates the version before reading metadata. [Selecting the expected format](api.md#selecting-the-expected-format)

| Container | Recognized signature/version | Metadata extracted |
| --- | --- | --- |
| SFNT | 0x00010000, OTTO, true, typ1 | One face with name, OS/2, head and maxp metadata |
| TTC/OTC | ttcf, version 1.0 or 2.0 | Faces in source order; shared table support |
| WOFF | wOFF | Independent raw or zlib-compressed name, OS/2, head and maxp tables, plus extended XML when present |
| WOFF2 | wOF2 | Single fonts and collections with shared tables in a streamed Brotli payload, including name, OS/2, head and maxp, plus one extended XML source per container when present |
| EOT | Versions 0x00010000, 0x00020001, 0x00020002 at byte 8; magic 0x504C at byte 34, little-endian | Separate header; main/EUDC SFNT/CTF, raw/XOR/MTX with LZCOMP and optional RLE |

All five readers report `DirectoryStatus` on every returned face. The optional table inventory provides the same status and the usable declarations in directory order. Collections report the declarations referenced by each face. A bounded placeholder keeps the original index and source, with an `Invalid`, `NotRead` or `Unsupported` directory. [Directory status and inventory](api.md#headers-and-table-inventory) · [Field map](../README.md#where-each-field-comes-from)

Recognition only identifies a candidate container; a recognizable truncated header may fail parsing. Inputs without a recognized leading signature return `NotRecognized`. File extensions do not select a parser.

For SFNT/TTC, a directory must be nonempty and fit the input. Tables must fit the input and must not overlap the container header, inspected face directories or other tables within their own face. Duplicate tags are ambiguous and cannot supply metadata. Unsorted unique tags and unaligned offsets produce warnings but remain readable when their ranges are safe.

TTC table offsets are absolute from the collection origin. Versions 1 and 2 have different header sizes; version 2 requires space for its DSIG descriptor. Exact shared metadata ranges are parsed once and their diagnostics are attributed to each referencing face. Directory protection covers recognized SFNT directories among the faces inspected within the configured limit. An unsupported face flavor cannot establish a directory layout or reserve unrelated table bytes.

## Web containers

WOFF checks the directory, stored/original lengths, block ranges, alignment, padding and optional metadata/private block framing. All WOFF font tables, including the final one, require padding to the next four-byte boundary. Selected compressed tables must produce exactly their declared output and consume exactly one zlib member, including its checksum and trailer. A malformed compressed name table does not discard independent OS/2 data. Nonzero WOFF reserved fields are errors.

WOFF2 reads its global dictionary and collection descriptors with separate entry/reference budgets. UIntBase128 is canonical and overflow-checked; all permitted 255UInt16 representations are accepted. Nonzero reserved fields produce a warning, while totalSfntSize is advisory and never controls allocation. Known glyf/loca/hmtx transformations are accounted for in stored lengths and checked for directory dependencies; outlines are not reconstructed. Unknown transformations produce UnsupportedFeature diagnostics.

For WOFF2, the directory status describes each face's references to the global table directory. Unresolved references and ambiguous tags leave gaps. An unsupported transform can still have a verified declaration, and a damaged Brotli stream can leave the directory `Complete` while the table data sections are incomplete.

The entire Brotli stream is decoded and checked for exact input/output completion, even when name/OS2 are absent. Only selected metadata tables are retained. Completely received tables may survive a later stream failure as Partial; an unfinished table buffer is never parsed. Proven absence remains Missing. Errors in independent optional blocks leave fully validated metadata tables Complete while making the overall result Partial. A bounded optional block overlapping Brotli limits recovery to the unambiguous prefix. A broken bounded collection face does not remove independent siblings.

EOT header strings are strict UTF-16LE and remain separate from embedded names and fsType. Verified empty strings and numeric zeros remain distinct from unavailable fields. Root-string checksum and signature framing are checked; neither constitutes authentication. Valid header facts survive payload failures, and independently bounded main data can survive malformed variable header fields.

EOT main and EUDC have fixed indexes 0 and 1 and their own flags. XOR is removed before MTX decoding. All three MTX streams are validated. If the first CTF stream is complete but a later stream fails, usable declarations survive with a `Partial` directory status, consistent with the CTF recovery boundary. An incomplete first stream or RLE result is not parsed. Nested collections/containers and unknown payload flags or MTX versions are unsupported. CTF metadata uses the SFNT reader, which already permits an empty unrelated loca table.

Private block contents, EOT root restrictions, signatures and outline reconstruction are outside the metadata API.

## Extended WOFF metadata

When the header declares an extended XML block, the reader verifies the declared byte range, separation from other blocks, alignment and preceding padding before decoding. WOFF uses one zlib member and WOFF2 uses one Brotli member. Verification requires exact compressed input consumption, stream termination and the declared decompressed byte count. WOFF2 collections have one XML source shared by the container. The reader processes font tables before the optional XML block so that XML uses the remaining total decompression allowance.

The reader extracts `uniqueid`, `vendor`, `credits` with ordered `credit` children, `description`, `license`, `copyright`, `trademark` and `licensee` from a well-formed UTF-8 document with an unqualified `metadata` root and `version="1.0"`. Unknown elements and extensions are available through the exact source bytes. Extraction permits repeated fields and does not validate the full WOFF metadata schema. It prohibits DTDs and never resolves external resources. Verified bytes remain available after XML errors or the element depth limit. See [API statuses](api.md#extended-woff-metadata), [WOFF 1.0](https://www.w3.org/TR/WOFF/#Metadata) and [WOFF 2.0](https://www.w3.org/TR/WOFF2/#Metadata).

## Optional face tables

The same library options apply to SFNT faces, collections, WOFF/WOFF2 and embedded EOT faces. Each requested section exposes its own status and diagnostics. Absence in a verified directory yields `Missing`. A directory or payload that cannot be read can yield `NotRead`, `Invalid` or `Unsupported`. Independently verified NAME, OS/2 and EOT header values retain their provenance.

- **Unicode coverage.** Select one supported Unicode cmap subtable in this order: Windows (3, 10) format 12, Unicode (0, 4) format 12, Windows (3, 1) format 4, then Unicode platform 0 format 4 with encoding IDs 3 through 0 in descending order. For equally ranked supported records the first wins. The reported platform ID, encoding ID and format identify the selection. Ranges are inclusive, sorted Unicode scalar values mapped to nonzero glyph IDs. Surrogates are excluded. Shaping, variation sequences, outline availability and validation against maxp are outside this measurement. [OpenType cmap](https://learn.microsoft.com/en-us/typography/opentype/spec/cmap)
- **Variation axes.** For fvar 1.0, read design axes in source order with the original index, tag, minimum, default, maximum, raw flags and name ID. Coordinates preserve the exact signed 16.16 design-space values. Join the name ID to the same face’s name records for localized labels. A missing label leaves the axis available. Completeness refers to axis records. Named instances, STAT and avar are outside this section. [OpenType fvar](https://learn.microsoft.com/en-us/typography/opentype/spec/fvar)

## Name tables

The API separates decoded source evidence from preferred values:

| Level | Availability |
| --- | --- |
| Encoded source bytes | Used during parsing, but not retained or exposed in results. Invalid or unsupported records are diagnosed and may have no `NameRecord`. |
| Decoded source records | `NameRecords` retains successfully decoded strings and their original record context, including duplicates. Here, descriptions such as “raw name value” mean an unnormalized decoded string, not original bytes. |
| Preferred values | Face properties select and trim eligible decoded records using the rules below; they do not replace source records. |

Record indexes can have gaps after recovery. Preserve the original input separately if byte-for-byte evidence is required; the result object is not a lossless archive of the file. Optional byte retention would be a new API, ownership and resource-budget decision.

Formats 0 and 1 are supported. Decoded records retain source order, source indexes, IDs, duplicate entries, unknown name IDs, empty strings, whitespace and NUL characters. Unsupported encodings and invalid byte sequences are diagnosed rather than guessed as ASCII.

| Platform | Encoding IDs | Decoder |
| --- | --- | --- |
| Unicode (0) | 0–6 | Strict big-endian UTF-16 |
| Windows (3) | 0, 1, 10 | Strict big-endian UTF-16 |
| Macintosh (1) | 0 | MacRoman, code page 10000 |
| Windows (3) | 2, 3, 4, 5, 6 | Code pages 932, 936, 950, 949, 1361 |
| ISO (2) | 0, 1, 2 | ASCII, big-endian UTF-16, Latin-1 |

Legacy code pages use the .NET encoding provider directly; the library never registers a global provider. Format-1 language strings are range-checked; referenced strings are decoded and exposed through `LanguageTag`. Unused language strings are checked for bounds and even UTF-16 length but are not decoded or included in string budgets.

Preferred values are selected per name ID:

1. Windows en-US records (language ID 0x0409 or language tag en-US).
2. Other Unicode or Windows records.
3. Macintosh records.
4. Other supported records.

Records with an unavailable or undecodable required language tag remain in NameRecords but are excluded from preferred-value selection, including when a string budget prevented decoding the tag. Equal-ranked eligible records retain source order. Selection is independent of process culture. Leading/trailing whitespace and NULs are removed only from preferred values; blank candidates are skipped. Raw `NameRecord.Value` is unchanged.

`FamilyName` prefers typographic name ID 16 over legacy ID 1; `SubfamilyName` prefers 17 over 2. Other preferred properties map to IDs 0, 4–14 as described by the OpenType name specification. All other decoded IDs remain accessible in `NameRecords`.

## OS/2 metadata

Versions 0–5 share the supported prefix:

| Field | Offset | Size | Result |
| --- | ---: | ---: | --- |
| fsType | 8 | 2 bytes | Raw unsigned embedding flags |
| achVendID | 58 | 4 bytes | ASCII vendor identifier |

A readable fsType survives a truncated or malformed vendor identifier. Vendor bytes must be printable ASCII or NUL; preferred vendor values trim leading/trailing whitespace and NULs. Blank vendor values become null. Unsupported versions return an explicit section status.

`Os2TableStatus.Complete` means that the supported 62-byte metadata prefix was readable. The reader does not require or validate later metrics, whose lengths vary by version. It does not interpret fsType as a license verdict.

## Validation boundaries

Variable and color fonts can supply the supported name/OS/2 metadata. The CLI shows design axes for faces with an fvar directory entry. Named instances, variation programs and color glyph data are outside the reader’s scope. Table inventory reports verified declarations.

This is a metadata reader, not a rasterizer or comprehensive OpenType validator. It accepts metadata-only synthetic fonts and permits absent metadata tables, glyph outlines and family names. It does not validate glyph programs, SFNT table checksums, searchRange fields, DSIG signatures or full OS/2 metric layouts. It does not validate all table relationships between different TTC faces, beyond inspected directory protection and exact shared metadata reuse.

`Complete` therefore does not certify a font for rendering, embedding, licensing or trust. Missing supported tables can be represented accurately by a complete result. Truncation, unsupported metadata features and configured limits are distinguished through [statuses and diagnostics](diagnostics.md).

## Specification references

- [OpenType font file and TTC structure](https://learn.microsoft.com/en-us/typography/opentype/spec/otff)
- [WOFF](https://www.w3.org/TR/WOFF/)
- [WOFF2](https://www.w3.org/TR/WOFF2/)
- [EOT submission](https://www.w3.org/submissions/EOT/)
- [MTX submission](https://www.w3.org/submissions/MTX/)
- [Naming table](https://learn.microsoft.com/en-us/typography/opentype/spec/name)
- [OS/2 table](https://learn.microsoft.com/en-us/typography/opentype/spec/os2)

## OpenType headers

Each face reads version 1.0 of [head](https://learn.microsoft.com/typography/opentype/spec/head) and versions 0.5 and 1.0 of [maxp](https://learn.microsoft.com/typography/opentype/spec/maxp). Missing tables leave the overall status unchanged. A short head (54 bytes required), invalid magic, or short maxp (6 or 32 bytes according to version) invalidates that section. Unknown versions produce Unsupported. An out-of-range unitsPerEm is retained with a warning. Damaged sections can make the result Partial when other facts survive. TTC and WOFF2 collections reuse shared tables. EOT exposes the fields independently for main and EUDC faces. The optional inventory uses the existing directory validation and requires no additional table decompression. In WOFF a header or padding error can coexist with a Complete inventory when all directory records remain unambiguous. Conflicting ranges are omitted. In WOFF2 the directory precedes the Brotli stream and can remain Complete on stream failure. An unknown transform preserves the declared lengths and transform version. The inventory remains Complete when all references resolve unambiguously. Duplicate tags and unresolved references leave the inventory incomplete. For MTX a complete first stream recovered after a later stream failure supplies Partial CTF metadata, including its directory.
