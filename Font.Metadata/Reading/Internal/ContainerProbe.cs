using System;
using System.Buffers.Binary;
using static Fonts.Metadata.Internal.ContainerLayout;

namespace Fonts.Metadata.Internal {
    internal static class ContainerProbe {
        // https://www.w3.org/TR/WOFF/#WOFFHeader
        // https://www.w3.org/TR/WOFF2/#woff20Header
        const int WoffHeaderSize = 44, WoffRecordSize = 20, Woff2HeaderSize = 48;
        const int WebFlavorOffset = 4, WebLengthOffset = 8, WebCountOffset = 12, WebReservedOffset = 14;
        const int Woff2CompressedSizeOffset = 20;
        // https://www.w3.org/submissions/EOT/#FileFormat
        const int EotMinimumHeaderSize = 82, EotSizeOffset = 0, EotFontDataSizeOffset = 4;
        static readonly uint CffTag = BinaryPrimitives.ReadUInt32BigEndian("CFF "u8);
        static readonly uint Cff2Tag = BinaryPrimitives.ReadUInt32BigEndian("CFF2"u8);
        internal static FontProbeResult Check(ReadOnlySpan<byte> data, int maxTables) {
            var format = SfntParser.RecognizeLeadingSignature(data, out uint signature);
            return format switch {
                FontFormat.Sfnt => CheckSfnt(data, signature, maxTables),
                FontFormat.Collection => CheckCollection(data),
                FontFormat.Woff or FontFormat.Woff2 => CheckWebFont(data, format, maxTables),
                _ => SfntParser.HasEotMagic(data) ? CheckEot(data) : default,
            };
        }
        static FontProbeResult CheckSfnt(ReadOnlySpan<byte> data, uint flavor, int maxTables) {
            const FontFormat format = FontFormat.Sfnt;
            const string invalid = FontDiagnosticCodes.InvalidDirectory;
            const int countOffset = SfntParser.TableCountOffset;
            int count = data.Length >= countOffset + sizeof(ushort) ? U16(data, countOffset) : 0;
            if(data.Length < SfntHeaderSize)
                return Reject(format, invalid, data.Length, flavor, count);
            if(count == 0)
                return Reject(format, invalid, countOffset, flavor, count);
            if(count > maxTables)
                return Reject(format, FontDiagnosticCodes.LimitExceeded, countOffset, flavor, count);
            // Directory records are fixed width, with file-relative offsets.
            // https://learn.microsoft.com/en-us/typography/opentype/spec/otff#table-directory
            int directoryEnd = SfntHeaderSize + SfntRecordSize * count;
            if(directoryEnd > data.Length) {
                int firstIncomplete = (data.Length - SfntHeaderSize) / SfntRecordSize;
                return Reject(format, invalid, data.Length, flavor, count, firstIncomplete);
            }
            int extent = directoryEnd;
            uint previousTag = 0;
            var facts = FontProbeFacts.None;
            for(int i = 0, record = SfntHeaderSize; i < count; i++, record += SfntRecordSize) {
                int offsetField = record + SfntParser.TableDataOffsetField;
                int lengthField = record + SfntParser.TableLengthField;
                uint start = U32(data, offsetField);
                uint length = U32(data, lengthField);
                if(start > data.Length || (length != 0 && start < directoryEnd))
                    return Reject(format, invalid, offsetField, flavor, count, i);
                if(!InBounds(start, length, data.Length))
                    return Reject(format, invalid, lengthField, flavor, count, i);
                extent = Math.Max(extent, (int)(start + length));
                uint tag = U32(data, record);
                if(i != 0 && tag <= previousTag)
                    facts |= FontProbeFacts.UnorderedTags;
                previousTag = tag;
                facts |= length == 0 ? FontProbeFacts.EmptyTable : TableFact(tag);
            }
            return new FontProbeResult(FontProbeStatus.Candidate, format, flavor, extent, count, facts);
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
        static FontProbeResult CheckCollection(ReadOnlySpan<byte> data) {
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
            if(count == 0 || count > (data.Length - headerSize) / sizeof(uint))
                return Reject(format, invalid, countOffset);
            return new FontProbeResult(FontProbeStatus.Candidate, format, length: data.Length);
        }
        static FontProbeResult CheckWebFont(ReadOnlySpan<byte> data, FontFormat format, int maxTables) {
            const string invalid = FontDiagnosticCodes.InvalidContainer;
            bool woff2 = format == FontFormat.Woff2;
            int headerSize = woff2 ? Woff2HeaderSize : WoffHeaderSize;
            uint? flavor = data.Length >= WebFlavorOffset + sizeof(uint) ? U32(data, WebFlavorOffset) : null;
            int count = data.Length >= WebCountOffset + sizeof(ushort) ? U16(data, WebCountOffset) : 0;
            if(data.Length < headerSize)
                return Reject(format, invalid, data.Length, flavor, count);
            uint fullFlavor = flavor.GetValueOrDefault();
            if(!SfntParser.IsSupportedSfntFlavor(fullFlavor) && !(woff2 && fullFlavor == CollectionTag))
                return Reject(format, FontDiagnosticCodes.UnsupportedFormat, WebFlavorOffset, flavor, count);
            if(count == 0)
                return Reject(format, invalid, WebCountOffset, flavor, count);
            if(count > maxTables)
                return Reject(format, FontDiagnosticCodes.LimitExceeded, WebCountOffset, flavor, count);
            uint length = U32(data, WebLengthOffset);
            int minimum = woff2 ? headerSize : headerSize + WoffRecordSize * count;
            if(length < minimum || length > data.Length)
                return Reject(format, invalid, WebLengthOffset, flavor, count);
            if(woff2) {
                // The compressed block must fit even before accounting for the variable-width directory.
                uint compressedSize = U32(data, Woff2CompressedSizeOffset);
                if(compressedSize == 0 || compressedSize > length - Woff2HeaderSize)
                    return Reject(format, invalid, Woff2CompressedSizeOffset, flavor, count);
            }
            var facts = U16(data, WebReservedOffset) == 0 ? FontProbeFacts.None : FontProbeFacts.NonzeroReserved;
            return new FontProbeResult(FontProbeStatus.Candidate, format, flavor, (int)length, count, facts);
        }
        static FontProbeResult CheckEot(ReadOnlySpan<byte> data) {
            const FontFormat format = FontFormat.Eot;
            const string invalid = FontDiagnosticCodes.InvalidEotHeader;
            if(data.Length < EotMinimumHeaderSize)
                return Reject(format, invalid, data.Length);
            if(!SfntParser.IsSupportedEotVersion(data))
                return Reject(format, FontDiagnosticCodes.UnsupportedFormat, SfntParser.EotVersionOffset);
            uint length = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(EotSizeOffset));
            if(length < EotMinimumHeaderSize || length > data.Length)
                return Reject(format, invalid, EotSizeOffset);
            uint fontDataSize = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(EotFontDataSizeOffset));
            if(fontDataSize == 0 || fontDataSize > length - EotMinimumHeaderSize)
                return Reject(format, invalid, EotFontDataSizeOffset);
            return new FontProbeResult(FontProbeStatus.Candidate, format, length: (int)length);
        }
        static ushort U16(ReadOnlySpan<byte> data, int offset) {
            return BinaryPrimitives.ReadUInt16BigEndian(data.Slice(offset));
        }
        static uint U32(ReadOnlySpan<byte> data, int offset) {
            return BinaryPrimitives.ReadUInt32BigEndian(data.Slice(offset));
        }
        static FontProbeResult Reject(FontFormat format, string code, int offset,
            uint? flavor = null, int count = 0, int? tableIndex = null) {
            return new FontProbeResult(FontProbeStatus.Rejected, format, flavor, tableCount: count,
                diagnosticCode: code, byteOffset: offset, tableIndex: tableIndex);
        }
    }
}
