using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Text;

namespace Fonts.Metadata.Internal {
    internal ref struct SfntParser {
        // SFNT table-directory layout and tags:
        // https://learn.microsoft.com/en-us/typography/opentype/spec/otff#table-directory
        const uint TrueTypeFlavor = 0x00010000;
        // Four-byte text tags are stored big-endian; UTF-8 literals preserve their wire bytes.
        // WOFF signature: https://www.w3.org/TR/WOFF/#WOFFHeader
        // WOFF2 signature: https://www.w3.org/TR/WOFF2/#woff20Header
        static readonly uint OpenTypeCffFlavor = BinaryPrimitives.ReadUInt32BigEndian("OTTO"u8);
        static readonly uint AppleTrueTypeFlavor = BinaryPrimitives.ReadUInt32BigEndian("true"u8);
        static readonly uint Type1Flavor = BinaryPrimitives.ReadUInt32BigEndian("typ1"u8);
        static readonly uint CollectionSignature = BinaryPrimitives.ReadUInt32BigEndian("ttcf"u8);
        static readonly uint WoffSignature = BinaryPrimitives.ReadUInt32BigEndian("wOFF"u8);
        static readonly uint Woff2Signature = BinaryPrimitives.ReadUInt32BigEndian("wOF2"u8);
        static readonly uint NameTag = BinaryPrimitives.ReadUInt32BigEndian("name"u8);
        static readonly uint Os2Tag = BinaryPrimitives.ReadUInt32BigEndian("OS/2"u8);
        const int TagSize = sizeof(uint);
        const int TableAlignment = 4;
        const int SfntHeaderSize = 12;
        internal const int TableCountOffset = 4;
        const int TableRecordSize = 16;
        internal const int TableDataOffsetField = 8;
        internal const int TableLengthField = 12;
        internal const uint CollectionVersion1 = 0x00010000;
        internal const uint CollectionVersion2 = 0x00020000;
        internal const int CollectionHeaderSize = 12;
        internal const int CollectionVersionOffset = 4;
        internal const int CollectionFaceCountOffset = 8;
        const int CollectionDsigDescriptorSize = 12;
        // EOT is little-endian; recognition only needs the prefix through MagicNumber.
        // https://www.w3.org/submissions/EOT/#FileFormat
        internal const int EotRecognitionPrefixSize = 36;
        internal const int EotVersionOffset = 8;
        const int EotMagicOffset = 34;
        const ushort EotMagicNumber = 0x504c;
        const uint EotVersion1 = 0x00010000;
        const uint EotVersion2 = 0x00020001;
        const uint EotVersion2WithRootStringChecksum = 0x00020002;
        readonly ReadOnlySpan<byte> data;
        readonly ReadingContext context;
        readonly SourceLocation source;
        readonly FontFaceSource faceSource;
        readonly bool sourceComplete;
        readonly List<(long Start, long End)> directories = new();
        readonly List<(long Start, long End)> protectedRanges = new();
        internal SfntParser(ReadOnlySpan<byte> data, ReadingContext context, SourceLocation source,
            FontFaceSource faceSource = FontFaceSource.Container, bool sourceComplete = true) {
            this.data = data;
            this.context = context;
            this.source = source;
            this.faceSource = faceSource;
            this.sourceComplete = sourceComplete;
        }
        internal static bool IsSupportedSfntFlavor(uint flavor) {
            return flavor == TrueTypeFlavor || flavor == OpenTypeCffFlavor ||
                flavor == AppleTrueTypeFlavor || flavor == Type1Flavor;
        }
        internal static FontFormat Recognize(ReadOnlySpan<byte> data, FontFormat? expected) {
            if(expected == FontFormat.Eot)
                return HasEotMagic(data) ? FontFormat.Eot : FontFormat.Unknown;
            var format = RecognizeLeadingSignature(data, out _);
            if(expected.HasValue)
                return format == expected.Value ? format : FontFormat.Unknown;
            if(format != FontFormat.Unknown)
                return format;
            return HasEotMagic(data) && IsSupportedEotVersion(ReadEotVersion(data)) ? FontFormat.Eot : FontFormat.Unknown;
        }
        internal static FontFormat RecognizeLeadingSignature(ReadOnlySpan<byte> data, out uint signature) {
            signature = 0;
            if(data.Length >= TagSize) {
                signature = BinaryPrimitives.ReadUInt32BigEndian(data);
                if(IsSupportedSfntFlavor(signature))
                    return FontFormat.Sfnt;
                if(signature == CollectionSignature)
                    return FontFormat.Collection;
                if(signature == WoffSignature)
                    return FontFormat.Woff;
                if(signature == Woff2Signature)
                    return FontFormat.Woff2;
            }
            return FontFormat.Unknown;
        }
        internal static bool HasEotMagic(ReadOnlySpan<byte> data) {
            if(data.Length < EotRecognitionPrefixSize)
                return false;
            ushort magic = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(EotMagicOffset, sizeof(ushort)));
            return magic == EotMagicNumber;
        }
        internal static uint ReadEotVersion(ReadOnlySpan<byte> data) {
            return BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(EotVersionOffset, sizeof(uint)));
        }
        internal static bool IsSupportedEotVersion(uint version) {
            return version is EotVersion1 or EotVersion2 or EotVersion2WithRootStringChecksum;
        }
        internal void Read(FontFormat format) {
            context.CheckCancellation();
            if(format == FontFormat.Sfnt) {
                var face = ReadSingleFace(0);
                context.Faces.Add(face);
            }
            else
                ReadCollection();
        }
        internal FontMetadata.Face ReadSingleFace(int index) {
            ProtectDirectory(0);
            MergeProtection();
            return ReadFace(index, 0, 0);
        }
        internal static FontInspectionResult InputLimit(ReadOnlySpan<byte> prefix, FontFormat? expected) {
            var format = Recognize(prefix, expected);
            if(expected.HasValue && format == FontFormat.Unknown &&
                prefix.Length >= (expected == FontFormat.Eot ? EotRecognitionPrefixSize : TagSize))
                return ContainerParser.NotRecognized();
            var diagnostic = new FontDiagnostic(FontDiagnosticCodes.LimitExceeded,
                FontDiagnosticSeverity.Error, FontDiagnosticCategory.LimitExceeded, Messages.InputLimit, limitReason: nameof(FontReadLimits.MaxInputBytes));
            var xml = ContainerParser.UnreadXmlMetadata(format);
            var metadata = format == FontFormat.Unknown ? null : new FontMetadata(format, xmlMetadata: xml);
            IReadOnlyList<FontDiagnostic> diagnostics = [diagnostic];
            return new FontInspectionResult(FontReadStatus.Failed, metadata, diagnostics);
        }
        void Error(string code, string message, long? offset, int? index = null, string? tag = null,
            FontDiagnosticCategory category = FontDiagnosticCategory.MalformedData, string? limitReason = null) {
            var diagnostic = new FontDiagnostic(code,
                FontDiagnosticSeverity.Error, category, message, index, tag, offset.HasValue ? source.Map(offset.Value) : null, limitReason: limitReason);
            context.Diagnostics.Add(diagnostic);
        }
        void Warning(string message, long offset, int index, string? tag = null) {
            var diagnostic = new FontDiagnostic(FontDiagnosticCodes.NonConformantDirectory,
                FontDiagnosticSeverity.Warning, FontDiagnosticCategory.NonConformantData, message, index, tag, source.Map(offset));
            context.Diagnostics.Add(diagnostic);
        }
        bool InBounds(long offset, long length) {
            // Subtract only after validating offset; offset + length could overflow for arbitrary ranges.
            return offset >= 0 && length >= 0 && offset <= data.Length && length <= data.Length - offset;
        }
        void ProtectDirectory(long offset) {
            if(!InBounds(offset, SfntHeaderSize))
                return;
            // An unknown flavor cannot establish an SFNT directory layout. Trusting its count
            // could reserve unrelated metadata and prevent recovery of a valid sibling face.
            if(!IsSupportedSfntFlavor(MetadataTables.U32(data, (int)offset)))
                return;
            int count = MetadataTables.U16(data, (int)offset + TableCountOffset);
            long length = GetDirectoryLength(count);
            if(count > 0 && InBounds(offset, length))
                directories.Add((offset, offset + length));
        }
        static long GetDirectoryLength(int count) {
            return SfntHeaderSize + (long)count * TableRecordSize;
        }
        void MergeProtection() {
            // Merge half-open header ranges so table lookups can use binary search.
            // Keep the original ranges separately to detect overlapping face directories.
            directories.Sort((left, right) => left.Start.CompareTo(right.Start));
            foreach(var range in directories) {
                if(protectedRanges.Count > 0 && range.Start <= protectedRanges[^1].End) {
                    var last = protectedRanges[^1];
                    protectedRanges[^1] = (last.Start, Math.Max(last.End, range.End));
                }
                else protectedRanges.Add(range);
            }
        }
        bool OverlapsDirectory(long start, long length) {
            // Find the first protected range ending after the table starts.
            int low = 0, high = protectedRanges.Count;
            while(low < high) {
                int middle = low + (high - low) / 2;
                if(protectedRanges[middle].End <= start)
                    low = middle + 1;
                else high = middle;
            }
            return low < protectedRanges.Count && protectedRanges[low].Start < start + length;
        }
        void ReadCollection() {
            // TTC offsets, including table offsets within each face, are absolute from the collection origin.
            // v2 appends a 12-byte DSIG descriptor after the face offset array.
            // https://learn.microsoft.com/en-us/typography/opentype/spec/otff#ttc-header
            if(data.Length < CollectionHeaderSize) {
                Error(FontDiagnosticCodes.InvalidCollection, Messages.TtcHeaderTruncated, 0);
                return;
            }
            uint version = MetadataTables.U32(data, CollectionVersionOffset);
            uint count = MetadataTables.U32(data, CollectionFaceCountOffset);
            if(version is not CollectionVersion1 and not CollectionVersion2) {
                Error(FontDiagnosticCodes.UnsupportedTableVersion, Messages.UnsupportedCollectionVersion, CollectionVersionOffset,
                    category: FontDiagnosticCategory.UnsupportedFeature);
                return;
            }
            long headerEnd = GetCollectionHeaderLength(version, count);
            if(count == 0 || headerEnd > data.Length) {
                Error(FontDiagnosticCodes.InvalidCollection, Messages.InvalidCollectionOffsets, CollectionFaceCountOffset);
                return;
            }
            directories.Add((0, headerEnd));
            int allowed = (int)Math.Min(count, (uint)context.Limits.MaxFaces);
            for(int i = 0; i < allowed; i++) {
                context.CheckCancellation();
                long offset = ReadCollectionFaceOffset(i);
                if(offset >= headerEnd)
                    ProtectDirectory(offset);
            }
            MergeProtection();
            for(int i = 0; i < allowed; i++) {
                context.CheckCancellation();
                long offset = ReadCollectionFaceOffset(i);
                context.Faces.Add(ReadFace(i, offset, headerEnd));
            }
            if(count > allowed) {
                Error(FontDiagnosticCodes.LimitExceeded, Messages.FaceLimit, CollectionFaceCountOffset,
                    category: FontDiagnosticCategory.LimitExceeded, limitReason: nameof(FontReadLimits.MaxFaces));
            }
        }
        static long GetCollectionHeaderLength(uint version, uint count) {
            // Widen before multiplication: the untrusted face count occupies all 32 bits.
            long length = CollectionHeaderSize + (long)count * sizeof(uint);
            return version == CollectionVersion2 ? length + CollectionDsigDescriptorSize : length;
        }
        uint ReadCollectionFaceOffset(int index) {
            return MetadataTables.U32(data, CollectionHeaderSize + index * sizeof(uint));
        }
        FontMetadata.Face EmptyFace(int index, uint? flavor = null, FontSectionStatus directoryStatus = FontSectionStatus.Invalid) {
            return new FontMetadata.Face(index, flavor, directoryStatus, source: faceSource,
                coverage: context.GetCoverage(null), axes: context.GetAxes(null), inventory: context.CreateInventory(directoryStatus));
        }
        FontMetadata.Face ReadFace(int index, long offset, long headerEnd) {
            if(offset < headerEnd || !InBounds(offset, SfntHeaderSize)) {
                Error(FontDiagnosticCodes.InvalidDirectory, Messages.InvalidFaceHeader, offset, index);
                return EmptyFace(index);
            }
            int start = (int)offset;
            uint flavor = MetadataTables.U32(data, start);
            if(!IsSupportedSfntFlavor(flavor)) {
                Error(FontDiagnosticCodes.UnsupportedFormat, Messages.UnsupportedSfntFlavor, offset, index,
                    category: FontDiagnosticCategory.UnsupportedFeature);
                return EmptyFace(index, flavor, FontSectionStatus.Unsupported);
            }
            int count = MetadataTables.U16(data, start + TableCountOffset);
            long end = offset + GetDirectoryLength(count);
            if(count == 0 || end > data.Length) {
                Error(FontDiagnosticCodes.InvalidDirectory, Messages.InvalidTableDirectory, offset + TableCountOffset, index);
                return EmptyFace(index, flavor);
            }
            if(count > context.Limits.MaxTablesPerFace) {
                Error(FontDiagnosticCodes.LimitExceeded, Messages.TableCountLimit, offset + TableCountOffset, index,
                    category: FontDiagnosticCategory.LimitExceeded, limitReason: nameof(FontReadLimits.MaxTablesPerFace));
                return EmptyFace(index, flavor, FontSectionStatus.NotRead);
            }
            if(OverlapsAnotherDirectory(offset, end)) {
                Error(FontDiagnosticCodes.InvalidDirectory, Messages.OverlappingDirectories, offset, index);
                return EmptyFace(index, flavor);
            }
            if(offset % TableAlignment != 0)
                Warning(Messages.UnalignedDirectory, offset, index);
            var tables = new Dictionary<uint, TableRange>();
            var ranges = new List<TableRange>();
            bool directoryError = false, orderReported = false;
            uint previous = 0;
            for(int i = 0; i < count; i++) {
                context.CheckCancellation();
                int pos = start + SfntHeaderSize + i * TableRecordSize;
                uint tag = MetadataTables.U32(data, pos);
                var entry = new TableRange(tag,
                    MetadataTables.U32(data, pos + TableDataOffsetField),
                    MetadataTables.U32(data, pos + TableLengthField));
                if(i > 0 && tag < previous && !orderReported) {
                    Warning(Messages.UnsortedTableTags, pos, index);
                    orderReported = true;
                }
                previous = tag;
                if(tables.TryGetValue(tag, out var duplicate)) {
                    duplicate.Readable = entry.Readable = false;
                    directoryError = true;
                    Error(FontDiagnosticCodes.InvalidDirectory, Messages.DuplicateTableTags, pos, index, entry.TagText);
                }
                else
                    tables.Add(tag, entry);
                if(!InBounds(entry.Offset, entry.Length)) {
                    entry.Readable = false;
                    directoryError = true;
                    Error(FontDiagnosticCodes.InvalidDirectory, Messages.TableOutOfBounds, pos + TableDataOffsetField, index, entry.TagText);
                    continue;
                }
                if(entry.Length == 0)
                    continue;
                if(OverlapsDirectory(entry.Offset, entry.Length)) {
                    entry.Readable = false;
                    directoryError = true;
                    Error(FontDiagnosticCodes.InvalidDirectory, Messages.TableOverlapsDirectory, pos + TableDataOffsetField, index, entry.TagText);
                }
                if(entry.Offset % TableAlignment != 0)
                    Warning(Messages.UnalignedTable, pos + TableDataOffsetField, index, entry.TagText);
                ranges.Add(entry);
            }
            directoryError |= InvalidateOverlappingTables(ranges, index);
            var names = ReadTable(tables.GetValueOrDefault(NameTag), index);
            var os2 = ReadTable(tables.GetValueOrDefault(Os2Tag), index);
            var cmap = context.IncludeUnicodeCoverage ? ReadTable(tables.GetValueOrDefault(ContainerLayout.CmapTag), index) : null;
            var fvar = context.IncludeVariationAxes ? ReadTable(tables.GetValueOrDefault(ContainerLayout.FvarTag), index) : null;
            var head = ReadTable(tables.GetValueOrDefault(ContainerLayout.HeadTag), index);
            var maxp = ReadTable(tables.GetValueOrDefault(ContainerLayout.MaxpTag), index);
            bool completeDirectory = !directoryError && sourceComplete;
            var declarations = context.IncludeTableInventory ? new List<FontTableEntry>() : null;
            int readableCount = count;
            if(!completeDirectory || declarations != null) {
                readableCount = 0;
                foreach(var entry in tables.Values) {
                    context.CheckCancellation();
                    if(!entry.Readable)
                        continue;
                    readableCount++;
                    declarations?.Add(new FontTableEntry(ContainerLayout.TagText(entry.Tag), entry.Length, entry.Length, false, null, false));
                }
            }
            var status = ContainerLayout.DirectoryStatus(completeDirectory, readableCount);
            return context.CreateFace(index, flavor, status, names, os2, !directoryError, faceSource, cmap, fvar, head, maxp, declarations);
        }
        bool OverlapsAnotherDirectory(long start, long end) {
            foreach(var range in directories) {
                context.CheckCancellation();
                if(range.Start != start && start < range.End && end > range.Start)
                    return true;
            }
            return false;
        }
        bool InvalidateOverlappingTables(List<TableRange> ranges, int index) {
            bool overlaps = false;
            ranges.Sort((left, right) => left.Offset.CompareTo(right.Offset));
            // Reject whole overlapping groups, not just adjacent pairs: a long range can
            // contain several shorter ranges. Half-open ranges allow adjacent tables.
            // SFNT tables are separate byte ranges; TTC sharing is handled across faces:
            // https://learn.microsoft.com/en-us/typography/opentype/spec/otff#font-collections
            for(int begin = 0; begin < ranges.Count;) {
                context.CheckCancellation();
                int next = begin + 1;
                long groupEnd = ranges[begin].Offset + ranges[begin].Length;
                while(next < ranges.Count && ranges[next].Offset < groupEnd) {
                    groupEnd = Math.Max(groupEnd, ranges[next].Offset + ranges[next].Length);
                    next++;
                }
                if(next > begin + 1) {
                    overlaps = true;
                    for(int i = begin; i < next; i++) {
                        ranges[i].Readable = false;
                        Error(FontDiagnosticCodes.InvalidDirectory, Messages.OverlappingTables,
                            ranges[i].Offset, index, ranges[i].TagText);
                    }
                }
                begin = next;
            }
            return overlaps;
        }
        TableMetadata ReadTable(TableRange? range, int index) {
            if(range == null)
                return new TableMetadata { Status = FontSectionStatus.Missing };
            if(!range.Readable)
                return TableMetadata.UnreadableEntry(range.Tag, FontSectionStatus.Invalid);
            if(range.Length > context.Limits.MaxTableBytes) {
                var diagnostic = new FontDiagnostic(FontDiagnosticCodes.LimitExceeded, FontDiagnosticSeverity.Error,
                    FontDiagnosticCategory.LimitExceeded, Messages.TableSizeLimit, tableTag: range.TagText, byteOffset: source.Map(range.Offset),
                    limitReason: nameof(FontReadLimits.MaxTableBytes));
                return context.SharedTableFailure(source, range.Offset, range.Length, range.Tag,
                    index, FontSectionStatus.NotRead, diagnostic);
            }
            // Cache physical source metadata once and localize diagnostics per face.
            var table = data.Slice((int)range.Offset, (int)range.Length);
            return context.ReadTable(range.Tag, table, source, range.Offset, sourceComplete);
        }
        static class Messages {
            internal const string UnsupportedContainer = "This container is recognized, but its reader is not implemented.";
            internal const string InputLimit = "MaxInputBytes prevented parsing the input.";
            internal const string TtcHeaderTruncated = "The collection header is truncated.";
            internal const string UnsupportedCollectionVersion = "The collection version is not supported.";
            internal const string InvalidCollectionOffsets = "The collection face offset array is empty or truncated.";
            internal const string FaceLimit = "MaxFaces prevented reading all collection faces.";
            internal const string InvalidFaceHeader = "The face header is outside the input or inside the collection header.";
            internal const string UnsupportedSfntFlavor = "The face SFNT flavor is not supported.";
            internal const string InvalidTableDirectory = "The SFNT table directory is empty or truncated.";
            internal const string TableCountLimit = "MaxTablesPerFace prevented reading the directory.";
            internal const string OverlappingDirectories = "Face directories overlap.";
            internal const string UnalignedDirectory = "The SFNT directory is not four-byte aligned.";
            internal const string UnsortedTableTags = "Table tags are not sorted; unique entries are still readable.";
            internal const string DuplicateTableTags = "Duplicate table tags are ambiguous.";
            internal const string TableOutOfBounds = "The table range extends outside the input.";
            internal const string TableOverlapsDirectory = "The table overlaps a container or face directory.";
            internal const string UnalignedTable = "The table offset is not four-byte aligned.";
            internal const string OverlappingTables = "Table ranges overlap within this face.";
            internal const string TableSizeLimit = "MaxTableBytes prevented reading the metadata table.";
        }
        sealed class TableRange {
            internal TableRange(uint tag, long offset, long length) {
                Tag = tag;
                Offset = offset;
                Length = length;
            }
            internal uint Tag { get; }
            internal long Offset { get; }
            internal long Length { get; }
            internal bool Readable { get; set; } = true;
            internal string TagText {
                get {
                    Span<byte> bytes = stackalloc byte[TagSize];
                    BinaryPrimitives.WriteUInt32BigEndian(bytes, Tag);
                    return Encoding.Latin1.GetString(bytes);
                }
            }
        }
    }
}
