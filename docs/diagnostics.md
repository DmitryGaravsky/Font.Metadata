# Statuses and diagnostics

## Overall status

| FontReadStatus | Meaning |
| --- | --- |
| NotRecognized | No recognized signature at the supplied origin; Metadata is null |
| Complete | The container and baseline metadata (name, OS/2, head, maxp, applicable EOT data and WOFF extended XML) were processed without loss. Optional sections report their own status. |
| Partial | Usable metadata survives malformed data, an unsupported feature or a limit |
| Failed | A data failure or resource limit prevented usable metadata extraction |
| Unsupported | A recognized format, version or encoding is unavailable, without usable metadata |

A recognized container normally supplies a `FontMetadata` object even if its Faces collection is empty. An oversized unrecognized input returns Failed with null Metadata because the input limit takes precedence over parsing. Container recognition or a placeholder face alone does not count as usable extracted metadata.

A readable table (including a valid empty name table) counts as processed metadata. A valid face directory proving all four baseline tables absent can also be Complete. With name and OS/2 absent, a lone damaged head or maxp yields Failed, while another readable baseline table can yield Partial. Inspection exposes verified header fields even when an earlier name, OS/2 or directory failure retains its 1.0 classification as Failed or Unsupported. Strict reading preserves the corresponding exception type. Missing fields should always be interpreted alongside table statuses.

## Per-table status

Each face exposes `NameTableStatus`, `Os2TableStatus`, `HeadTableStatus` and `MaxpTableStatus`. When requested, `TableInventory.Status` describes the completeness of the directory declarations. When inspecting Unicode coverage or variation axes, also read `UnicodeCoverage.Status` or `VariationAxes.Status` and the corresponding section diagnostics.

For example, `font-metadata inspect symbols.ttc --include-unicode-coverage --format json` can exit with code 0 and report a file `status` of `complete`. A face with only a Windows symbol cmap reports `unicodeCoverage.status` of `unsupported` and the section diagnostic `FM_UNSUPPORTED_CMAP_SUBTABLE`. A face in the same collection with no cmap reports `missing`.

| FontSectionStatus | Meaning |
| --- | --- |
| NotRead | Extraction did not start, or a processing budget prevented any values; absence is unknown |
| Missing | A complete directory proves that this tag is absent |
| Complete | All metadata supported by this reader was processed |
| Partial | Verified values survive incomplete processing |
| Invalid | Malformed data prevented extraction of verified values |
| Unsupported | An unsupported version or encoding prevented extraction of values |

A missing family name does not imply a missing name table. An unreadable directory produces NotRead, not Missing. OS/2 may be Partial with readable embedding flags and no vendor identifier. Missing is not an error by itself. Whole-file completeness is separate from each table's completeness: for example, an invalid unrelated table range can make inspection Partial while both metadata tables are Complete.

## Compressed recovery and EOT

An invalid WOFF compressed table publishes no decoded values. WOFF2 tables received completely before a later stream failure can be parsed, but Complete table status is downgraded to Partial; unfinished buffers remain Invalid or NotRead according to the cause. The same rule applies to metadata from a complete first MTX stream when a secondary stream fails. Proven Missing is not downgraded. License analysis consequently reports IsSourceComplete=false for salvaged name records.

An independent optional-block error does not downgrade a fully verified WOFF2 Brotli source. A conflicting bounded block limits the source to the preceding unambiguous prefix; completely received tables can survive as Partial.

EOT header completeness is independent of face statuses. A complete header can coexist with unsupported payloads; partially decoded headers preserve verified facts. Header diagnostics belong to the container, while main/EUDC diagnostics identify face 0/1. A shared WOFF2 stream failure has no face or table tag; a WOFF table failure identifies both.

## Diagnostic data

`FontDiagnostic` exposes:

- `Code`: stable machine-readable identifier, also available through `FontDiagnosticCodes`.
- `Severity`: Warning or Error.
- `Category`: MalformedData, LimitExceeded, UnsupportedFeature, UnsupportedEncoding or NonConformantData.
- `Message`: English explanation for humans; do not parse it for policy decisions.
- Nullable `FaceIndex`, `TableTag`, `ByteOffset`, `TableByteOffset`: available source context.

Offsets are relative to the supplied input origin, not the original file position of a slice or stream. Baseline table diagnostics carry the referencing face's original index when available. For shared optional sections, the CLI prints the same diagnostic under each referencing face. Its `faceIndex` can be null. No caller file path or source bytes are inserted into messages.

TableByteOffset is the position inside a logical decoded metadata table, when known. Directory/framing and whole-stream errors do not invent a table offset.

| Storage | ByteOffset for a table error |
| --- | --- |
| Raw SFNT/TTC/WOFF | Actual position in the supplied input |
| Raw/XOR EOT | Payload start plus local SFNT table/error position |
| Zlib WOFF | Start of that compressed table |
| Brotli WOFF2 | Start of the common compressed font stream |
| MTX main/EUDC | Start of that payload's first LZCOMP stream (MTX header + 10) |

Decoded offsets are never added to a compressed anchor. Both coordinates remain unchanged when the same container is supplied through a nonzero array slice or a stream positioned after a prefix.

| Code | Typical cause |
| --- | --- |
| FM_INVALID_CONTAINER | Malformed WOFF/WOFF2 header, layout or optional block framing |
| FM_INVALID_COMPRESSED_DATA | Invalid/truncated stream, checksum, extra input/output or MTX/RLE failure |
| FM_INVALID_XML_METADATA | Extended WOFF metadata does not parse as a supported UTF-8 XML document |
| FM_INVALID_EOT_HEADER | Invalid EOT fields, strings, padding, root checksum or signature framing |
| FM_UNSUPPORTED_TRANSFORM | Unknown transformation version |
| FM_UNSUPPORTED_FLAGS | Unsupported EOT payload flags |
| FM_NONCONFORMANT_CONTAINER | Permitted deviation, such as nonzero WOFF2 reserved fields (Warning) |
| FM_INVALID_DIRECTORY | Truncated header/directory, invalid ranges, duplicate tags or overlaps |
| FM_INVALID_COLLECTION | Empty or truncated TTC header/offset array |
| FM_INVALID_NAME_TABLE | Invalid record range, byte sequence or language reference |
| FM_INVALID_OS2_TABLE | Truncated metadata prefix or invalid vendor bytes |
| FM_UNSUPPORTED_FORMAT | Recognized container or face flavor without a reader |
| FM_UNSUPPORTED_TABLE_VERSION | Unsupported TTC/WOFF2 collection, name or OS/2 version |
| FM_UNSUPPORTED_ENCODING | Unsupported name platform/encoding pair |
| FM_LIMIT_EXCEEDED | Configured processing budget exhausted |
| FM_NONCONFORMANT_DIRECTORY | Safe but unsorted or unaligned directory data |
| FM_INVALID_CMAP_TABLE | Invalid structure or mapping in the selected cmap |
| FM_UNSUPPORTED_CMAP_SUBTABLE | No supported Unicode format 4 or 12 subtable |
| FM_INVALID_FVAR_TABLE | Invalid fvar header or axis record |
| FM_NONCONFORMANT_FVAR_TABLE | Safely retained or ignored a nonconforming fvar field (Warning) |
| FM_DIAGNOSTICS_TRUNCATED | Additional diagnostics suppressed by MaxDiagnostics |

`MaxDiagnostics` bounds the inspection diagnostics and diagnostics retained by distinct optional sections together. Inspection diagnostics take priority. Overflow of the inspection list replaces its last entry with a suppression marker and makes the overall result incomplete, including when the suppressed messages were warnings.

The optional cmap and fvar sections share any remaining slots. Their last available slot carries a suppression marker on overflow. If the inspection list has used every slot, the section lists are empty. Suppression preserves each section's reading status. Faces sharing a table refer to the same section. The CLI projects that section under each referencing face.

Expected malformed-data failures produce results through Inspect. Invalid arguments, cancellation, I/O failures and unexpected runtime errors still throw. Read applies strict success semantics to the same result and retains it on the appropriate exception; see [API](api.md).

## Header tables and limit reasons

`FM_INVALID_HEAD_TABLE` and `FM_INVALID_MAXP_TABLE` mark truncated or malformed headers. `FM_UNSUPPORTED_TABLE_VERSION` identifies an unknown version. `FM_NONCONFORMANT_HEAD` warns about unitsPerEm outside 16–16384. Diagnostics carry the face index, table tag, source offset or compressed-block anchor, and decoded table offset where available.

For `FM_LIMIT_EXCEEDED`, `FontDiagnostic.LimitReason` gives the exact property name from `FontReadLimits`, such as `MaxExpansionRatio`, `MaxTotalDecodedBytes` or `MaxRetainedDecodedBytes`. When several decompression budgets are exhausted together, the smallest remaining allowance is reported, with expansion ratio first on a tie. Other diagnostic codes can omit this field.

## Combined license evidence

The combined report retains the original inspection and the native name, document and SPDX diagnostics. Its own codes identify acquisition, binding and report limits.

| Code | Meaning |
| --- | --- |
| FLR_DOCUMENT_COUNT_LIMIT | The report omitted inputs after reaching its document count limit. |
| FLR_DOCUMENT_BYTE_LIMIT | The supplied byte memory exceeded the per-document limit. |
| FLR_TOTAL_DOCUMENT_BYTE_LIMIT | The supplied byte memory exceeded the remaining aggregate budget. |
| FLR_DOCUMENT_INPUT_LIMIT | The caller reported a byte limit during acquisition. The CLI uses this code when its byte probe detects overflow. |
| FLR_DOCUMENT_IO | The caller reported a document acquisition failure. |
| FLR_DOCUMENT_INVALID_UTF8 | Admitted bytes failed UTF-8 decoding. The source carries their SHA-256 and exact bytes. |
| FLR_BINDING_COUNT_LIMIT | The report omitted bindings after reaching its per-document binding limit. |
| FLR_BINDING_RANGE | A binding section fell outside the document. The diagnostic carries the binding index. |
| FLR_XML_VALUE_LIMIT | XML recognition reached the value count limit. |
| FLR_XML_CHARACTER_LIMIT | XML recognition reached the UTF-16 character budget. |
| FLR_XML_DECLARATION_LIMIT | XML recognition reached the SPDX attempt retention limit. |
| FLR_XML_PARSE_LIMIT | An XML SPDX probe reached a parser limit. |
| FLR_CONFLICT_COMPARISON_LIMIT | The report exhausted its same-subject pair budget. |

See the [combined report API](api.md#combined-license-evidence) for statuses, limits and original source locations.
