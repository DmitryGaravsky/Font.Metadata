using System;
using System.Buffers.Binary;
using System.IO;
using System.Numerics;
using System.Threading;
using static Fonts.Metadata.Internal.ContainerLayout;

namespace Fonts.Metadata.Internal {
    internal static class ContainerProbe {
        const int SignatureSize = sizeof(uint), DirectoryChunkSize = 64 * SfntRecordSize;
        const int SearchRangeOffset = 6, EntrySelectorOffset = 8, RangeShiftOffset = 10;
        // https://www.w3.org/TR/WOFF/#WOFFHeader
        // https://www.w3.org/TR/WOFF2/#woff20Header
        const int WoffHeaderSize = 44, WoffRecordSize = 20, Woff2HeaderSize = 48;
        const int WebFlavorOffset = 4, WebLengthOffset = 8, WebCountOffset = 12, WebReservedOffset = 14;
        const int Woff2CompressedSizeOffset = 20;
        // https://www.w3.org/submissions/EOT/#FileFormat
        internal const int EotMinimumHeaderSize = 82;
        const int EotSizeOffset = 0, EotFontDataSizeOffset = 4;
        const string UnexpectedEndMessage = "The stream ended before its reported length.";
        static readonly uint CffTag = BinaryPrimitives.ReadUInt32BigEndian("CFF "u8);
        static readonly uint Cff2Tag = BinaryPrimitives.ReadUInt32BigEndian("CFF2"u8);
        internal static FontProbeResult Check(ReadOnlySpan<byte> data, int maxTables) {
            var leading = SfntParser.RecognizeLeadingSignature(data, out uint signature);
            if(leading == FontFormat.Unknown)
                return SfntParser.HasEotMagic(data) ? CheckEot(data, data.Length) : default;
            return CheckKnown(data, data.Length, leading, signature, maxTables, null, default);
        }
        internal static FontProbeResult CheckAs(ReadOnlySpan<byte> data, int maxTables, FontFormat expected) {
            if(expected == FontFormat.Eot)
                return SfntParser.HasEotMagic(data) ? CheckEot(data, data.Length) : default;
            var leading = SfntParser.RecognizeLeadingSignature(data, out uint signature);
            if(leading != expected)
                return default;
            return CheckKnown(data, data.Length, leading, signature, maxTables, null, default);
        }
        internal static FontProbeResult CheckStream(Stream stream, long available, int maxTables, FontFormat expected, CancellationToken token) {
            token.ThrowIfCancellationRequested();
            Span<byte> prefix = stackalloc byte[EotMinimumHeaderSize];
            int read = 0;
            var format = FontFormat.Eot;
            uint signature = 0;
            if(expected != FontFormat.Eot) {
                read = ExtendPrefix(stream, prefix, read, SignatureSize, available, token);
                format = SfntParser.RecognizeLeadingSignature(prefix.Slice(0, read), out signature);
                if(expected != FontFormat.Unknown && format != expected)
                    return default;
            }
            if(format is FontFormat.Unknown or FontFormat.Eot) {
                if(available < SfntParser.EotRecognitionPrefixSize)
                    return default;
                read = ExtendPrefix(stream, prefix, read, SfntParser.EotRecognitionPrefixSize, available, token);
                if(!SfntParser.HasEotMagic(prefix.Slice(0, read)))
                    return default;
                format = FontFormat.Eot;
            }
            int headerSize = format switch {
                FontFormat.Sfnt => SfntHeaderSize,
                FontFormat.Collection => SfntParser.CollectionHeaderSize,
                FontFormat.Woff => WoffHeaderSize,
                FontFormat.Woff2 => Woff2HeaderSize,
                _ => EotMinimumHeaderSize
            };
            read = ExtendPrefix(stream, prefix, read, headerSize, available, token);
            return CheckKnown(prefix.Slice(0, read), available, format, signature, maxTables, stream, token);
        }
        static int ExtendPrefix(Stream stream, Span<byte> prefix, int read, int target, long available, CancellationToken token) {
            int end = (int)Math.Min(target, available);
            ReadExactly(stream, prefix.Slice(read, end - read), token);
            return end;
        }
        static void ReadExactly(Stream stream, Span<byte> buffer, CancellationToken token) {
            while(!buffer.IsEmpty) {
                token.ThrowIfCancellationRequested();
                int read = stream.Read(buffer);
                token.ThrowIfCancellationRequested();
                if(read == 0)
                    throw new EndOfStreamException(UnexpectedEndMessage);
                buffer = buffer.Slice(read);
            }
        }
        static FontProbeResult CheckKnown(ReadOnlySpan<byte> data, long available, FontFormat format, uint signature,
            int maxTables, Stream? stream, CancellationToken token) {
            return format switch {
                FontFormat.Sfnt => CheckSfnt(data, available, signature, maxTables, stream, token),
                FontFormat.Collection => CheckCollection(data, available),
                FontFormat.Woff or FontFormat.Woff2 => CheckWebFont(data, available, format, maxTables),
                FontFormat.Eot => CheckEot(data, available),
                _ => default
            };
        }
        static FontProbeResult CheckSfnt(ReadOnlySpan<byte> data, long available, uint flavor, int maxTables,
            Stream? stream, CancellationToken token) {
            const string invalid = FontDiagnosticCodes.InvalidDirectory;
            const int countOffset = SfntParser.TableCountOffset;
            bool hasCount = data.Length >= countOffset + sizeof(ushort);
            int count = hasCount ? U16(data, countOffset) : 0;
            // Directory records are fixed width, with file-relative offsets.
            // https://learn.microsoft.com/en-us/typography/opentype/spec/otff#table-directory
            long directoryEnd = SfntHeaderSize + (long)SfntRecordSize * count;
            bool? directoryFits = hasCount ? directoryEnd <= available : null;
            bool? searchFieldsMatch = data.Length >= SfntHeaderSize ? SearchFieldsMatch(data, count) : null;
            if(data.Length < SfntHeaderSize)
                return Reject(invalid, data.Length);
            if(count == 0)
                return Reject(invalid, countOffset);
            if(count > maxTables)
                return Reject(FontDiagnosticCodes.LimitExceeded, countOffset);
            if(directoryEnd > available) {
                int firstIncomplete = (int)((available - SfntHeaderSize) / SfntRecordSize);
                return Reject(invalid, (int)available, firstIncomplete);
            }
            long extent = directoryEnd;
            uint previousTag = 0;
            var facts = FontProbeFacts.None;
            int firstOversized = -1;
            int oversizedOffset = 0;
            int remaining = (int)(directoryEnd - SfntHeaderSize);
            Span<byte> buffer = stream == null ? Span<byte>.Empty : stackalloc byte[DirectoryChunkSize];
            for(int record = SfntHeaderSize; remaining > 0;) {
                scoped ReadOnlySpan<byte> records;
                if(stream == null) {
                    records = data.Slice(record, remaining);
                }
                else {
                    var chunk = buffer.Slice(0, Math.Min(remaining, buffer.Length));
                    ReadExactly(stream, chunk, token);
                    records = chunk;
                }
                for(int offset = 0; offset < records.Length; offset += SfntRecordSize, record += SfntRecordSize) {
                    int index = (record - SfntHeaderSize) / SfntRecordSize;
                    int offsetField = record + SfntParser.TableDataOffsetField;
                    int lengthField = record + SfntParser.TableLengthField;
                    uint start = U32(records, offset + SfntParser.TableDataOffsetField);
                    uint length = U32(records, offset + SfntParser.TableLengthField);
                    if(start > available || (length != 0 && start < directoryEnd))
                        return Reject(invalid, offsetField, index);
                    long end = (long)start + length;
                    if(end > available)
                        return Reject(invalid, lengthField, index);
                    // Finish structural validation before rejecting an otherwise valid oversized slice.
                    if(end > int.MaxValue && firstOversized < 0) {
                        firstOversized = index;
                        oversizedOffset = start > int.MaxValue ? offsetField : lengthField;
                    }
                    extent = Math.Max(extent, end);
                    uint tag = U32(records, offset);
                    if(index != 0 && tag <= previousTag)
                        facts |= FontProbeFacts.UnorderedTags;
                    previousTag = tag;
                    facts |= length == 0 ? FontProbeFacts.EmptyTable : TableFact(tag);
                }
                remaining -= records.Length;
            }
            if(firstOversized >= 0)
                return Reject(FontDiagnosticCodes.LimitExceeded, oversizedOffset, firstOversized);
            return new FontProbeResult(FontProbeStatus.Candidate, FontFormat.Sfnt, flavor, (int)extent, count, facts,
                sfntSearchFieldsMatch: searchFieldsMatch, sfntDirectoryFits: directoryFits);
            FontProbeResult Reject(string code, int offset, int? tableIndex = null) {
                return new FontProbeResult(FontProbeStatus.Rejected, FontFormat.Sfnt, flavor, tableCount: count,
                    diagnosticCode: code, byteOffset: offset, tableIndex: tableIndex,
                    sfntSearchFieldsMatch: searchFieldsMatch, sfntDirectoryFits: directoryFits);
            }
        }
        static bool SearchFieldsMatch(ReadOnlySpan<byte> data, int count) {
            if(count == 0)
                return false;
            // Derive the OpenType search fields without narrowing to the header's 16-bit fields.
            // https://learn.microsoft.com/en-us/typography/opentype/spec/otff#table-directory
            int selector = BitOperations.Log2((uint)count);
            int range = (1 << selector) * SfntRecordSize;
            return U16(data, SearchRangeOffset) == range && U16(data, EntrySelectorOffset) == selector &&
                U16(data, RangeShiftOffset) == count * SfntRecordSize - range;
        }
        static FontProbeFacts TableFact(uint tag) {
            if(tag == NameTag)
                return FontProbeFacts.NameTable;
            if(tag == HeadTag)
                return FontProbeFacts.HeadTable;
            if(tag == GlyfTag || tag == CffTag || tag == Cff2Tag)
                return FontProbeFacts.OutlineTable;
            return FontProbeFacts.None;
        }
        static FontProbeResult CheckCollection(ReadOnlySpan<byte> data, long available) {
            const FontFormat format = FontFormat.Collection;
            const string invalid = FontDiagnosticCodes.InvalidCollection;
            const int headerSize = SfntParser.CollectionHeaderSize;
            const int versionOffset = SfntParser.CollectionVersionOffset;
            const int countOffset = SfntParser.CollectionFaceCountOffset;
            if(data.Length < headerSize)
                return Reject(format, invalid, data.Length);
            uint version = U32(data, versionOffset);
            if(version is not (SfntParser.CollectionVersion1 or SfntParser.CollectionVersion2))
                return Reject(format, FontDiagnosticCodes.UnsupportedFormat, versionOffset);
            // Test the size of the offset array without multiplying the untrusted 32-bit count.
            // https://learn.microsoft.com/en-us/typography/opentype/spec/otff#ttc-header
            uint count = U32(data, countOffset);
            if(count == 0 || count > (available - headerSize) / sizeof(uint))
                return Reject(format, invalid, countOffset);
            if(available > int.MaxValue)
                return Reject(format, FontDiagnosticCodes.LimitExceeded, null);
            return new FontProbeResult(FontProbeStatus.Candidate, format, length: (int)available);
        }
        static FontProbeResult CheckWebFont(ReadOnlySpan<byte> data, long available, FontFormat format, int maxTables) {
            const string invalid = FontDiagnosticCodes.InvalidContainer;
            bool woff2 = format == FontFormat.Woff2;
            int headerSize = woff2 ? Woff2HeaderSize : WoffHeaderSize;
            uint? flavor = data.Length >= WebFlavorOffset + sizeof(uint) ? U32(data, WebFlavorOffset) : null;
            int count = data.Length >= WebCountOffset + sizeof(ushort) ? U16(data, WebCountOffset) : 0;
            uint? declaredLength = data.Length >= WebLengthOffset + sizeof(uint) ? U32(data, WebLengthOffset) : null;
            if(data.Length < headerSize)
                return Reject(format, invalid, data.Length, flavor, count, declaredLength);
            uint fullFlavor = flavor.GetValueOrDefault();
            if(!SfntParser.IsSupportedSfntFlavor(fullFlavor) && !(woff2 && fullFlavor == CollectionTag))
                return Reject(format, FontDiagnosticCodes.UnsupportedFormat, WebFlavorOffset, flavor, count, declaredLength);
            if(count == 0)
                return Reject(format, invalid, WebCountOffset, flavor, count, declaredLength);
            if(count > maxTables)
                return Reject(format, FontDiagnosticCodes.LimitExceeded, WebCountOffset, flavor, count, declaredLength);
            uint length = declaredLength.GetValueOrDefault();
            long minimum = woff2 ? headerSize : headerSize + (long)WoffRecordSize * count;
            if(length < minimum || length > available)
                return Reject(format, invalid, WebLengthOffset, flavor, count, declaredLength);
            if(woff2) {
                // The compressed block must fit even before accounting for the variable-width directory.
                uint compressedSize = U32(data, Woff2CompressedSizeOffset);
                if(compressedSize == 0 || compressedSize > length - Woff2HeaderSize)
                    return Reject(format, invalid, Woff2CompressedSizeOffset, flavor, count, declaredLength);
            }
            if(length > int.MaxValue)
                return Reject(format, FontDiagnosticCodes.LimitExceeded, WebLengthOffset, flavor, count, declaredLength);
            var facts = U16(data, WebReservedOffset) == 0 ? FontProbeFacts.None : FontProbeFacts.NonzeroReserved;
            return new FontProbeResult(FontProbeStatus.Candidate, format, flavor, (int)length, count, facts,
                declaredContainerLength: declaredLength);
        }
        static FontProbeResult CheckEot(ReadOnlySpan<byte> data, long available) {
            const FontFormat format = FontFormat.Eot;
            const string invalid = FontDiagnosticCodes.InvalidEotHeader;
            uint length = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(EotSizeOffset));
            uint fontDataSize = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(EotFontDataSizeOffset));
            uint version = SfntParser.ReadEotVersion(data);
            bool supported = SfntParser.IsSupportedEotVersion(version);
            bool complete = data.Length >= EotMinimumHeaderSize;
            bool sizesFit = length >= EotMinimumHeaderSize && fontDataSize > 0 && fontDataSize <= length - EotMinimumHeaderSize;
            var facts = new FontEotProbeFacts(version, supported, complete, fontDataSize, sizesFit);
            if(!complete)
                return Reject(format, invalid, data.Length, declaredLength: length, eotFacts: facts);
            if(!supported)
                return Reject(format, FontDiagnosticCodes.UnsupportedFormat, SfntParser.EotVersionOffset, declaredLength: length, eotFacts: facts);
            if(length < EotMinimumHeaderSize || length > available)
                return Reject(format, invalid, EotSizeOffset, declaredLength: length, eotFacts: facts);
            if(!sizesFit)
                return Reject(format, invalid, EotFontDataSizeOffset, declaredLength: length, eotFacts: facts);
            if(length > int.MaxValue)
                return Reject(format, FontDiagnosticCodes.LimitExceeded, EotSizeOffset, declaredLength: length, eotFacts: facts);
            return new FontProbeResult(FontProbeStatus.Candidate, format, length: (int)length,
                declaredContainerLength: length, eotFacts: facts);
        }
        static ushort U16(ReadOnlySpan<byte> data, int offset) {
            return BinaryPrimitives.ReadUInt16BigEndian(data.Slice(offset));
        }
        static uint U32(ReadOnlySpan<byte> data, int offset) {
            return BinaryPrimitives.ReadUInt32BigEndian(data.Slice(offset));
        }
        static FontProbeResult Reject(FontFormat format, string code, int? offset,
            uint? flavor = null, int count = 0, uint? declaredLength = null, FontEotProbeFacts? eotFacts = null) {
            return new FontProbeResult(FontProbeStatus.Rejected, format, flavor, tableCount: count,
                diagnosticCode: code, byteOffset: offset, declaredContainerLength: declaredLength, eotFacts: eotFacts);
        }
    }
}
