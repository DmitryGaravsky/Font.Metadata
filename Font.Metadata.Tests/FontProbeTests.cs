using System;
using System.Buffers.Binary;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using static Fonts.Metadata.Tests.FontFixtures;

namespace Fonts.Metadata.Tests {
    [TestFixture]
    public sealed class FontProbeTests {
        const uint TrueType = 0x00010000, OpenType = 0x4f54544f, AppleTrueType = 0x74727565, Type1 = 0x74797031;
        const uint Ttc = 0x74746366, Woff = 0x774f4646, Woff2 = 0x774f4632;
        const uint Name = 0x6e616d65, Head = 0x68656164, Glyf = 0x676c7966, Cff = 0x43464620, Cff2 = 0x43464632;
        const int SfntHeaderSize = 12, SfntRecordSize = 16, TtcHeaderSize = 12, WoffHeaderSize = 44, Woff2HeaderSize = 48;
        const int EotMinimumSize = 82, EotMagicOffset = 34, EotVersionOffset = 8;
        const int SfntCountOffset = 4, WebFlavorOffset = 4, WebLengthOffset = 8, WebCountOffset = 12, WebReservedOffset = 14;
        const int WebCompressedSizeOffset = 20;
        [TestCase(0)]
        [TestCase(-1)]
        [TestCase(int.MinValue)]
        public void InvalidLimitThrowsEvenForEmptyInput(int limit) {
            var error = Assert.Throws<ArgumentOutOfRangeException>(() => FontMetadataReader.Probe([], limit));
            Assert.That(error!.ParamName, Is.EqualTo("maxTables"));
        }
        [Test]
        public void PublicResultIsAReadonlyValueWithAUsefulDefault() {
            var type = typeof(FontProbeResult);
            Assert.That(type.IsValueType, Is.True);
            Assert.That(type.IsDefined(typeof(IsReadOnlyAttribute), inherit: false), Is.True);
            foreach(var property in type.GetProperties())
                Assert.That(property.GetSetMethod(), Is.Null, property.Name);
            AssertUnknown(default);
            AssertUnknown(FontMetadataReader.Probe([]));
            AssertUnknown(FontMetadataReader.Probe("no font"u8));
        }
        [TestCase(TrueType)]
        [TestCase(OpenType)]
        [TestCase(AppleTrueType)]
        [TestCase(Type1)]
        public void SfntFlavorAndUnpaddedExtent(uint flavor) {
            byte[] data = Sfnt(flavor, ("name", WebFontFixtures.NameData()), ("zzzz", new byte[] { 1 }));
            int payloadEnd = ReadOffset(data, 36) + 1;
            Array.Resize(ref data, payloadEnd + 3);
            Array.Fill(data, (byte)0xab, payloadEnd, 3);
            var result = FontMetadataReader.Probe(data, 2);
            AssertCandidate(result, FontFormat.Sfnt, payloadEnd, flavor, 2, FontProbeFacts.NameTable);
            Assert.That(FontMetadataReader.Read(data.AsSpan(0, result.Length)).Faces[0].FamilyName, Is.EqualTo("Example Sans"));
        }
        [TestCase(Glyf)]
        [TestCase(Cff)]
        [TestCase(Cff2)]
        public void SfntFactsAllowUnorderedDuplicateAndEmptyEntries(uint outline) {
            var data = new byte[110];
            U32(data, 0, TrueType);
            U16(data, SfntCountOffset, 5);
            Record(data, 0, Name, 95, 1);
            Record(data, 1, Head, 92, 1);
            Record(data, 2, outline, 92, 1);
            Record(data, 3, 0, 0, 0);
            Record(data, 4, 0, 108, 0);
            AssertCandidate(FontMetadataReader.Probe(data), FontFormat.Sfnt, 108, TrueType, 5,
                FontProbeFacts.NameTable | FontProbeFacts.HeadTable | FontProbeFacts.OutlineTable |
                FontProbeFacts.EmptyTable | FontProbeFacts.UnorderedTags);
        }
        [Test]
        public void EmptySfntRecordsDoNotProveTablePresenceAndMustBeInBounds() {
            var data = new byte[60];
            U32(data, 0, TrueType);
            U16(data, SfntCountOffset, 3);
            Record(data, 0, Glyf, 0, 0);
            Record(data, 1, Head, 59, 0);
            Record(data, 2, Name, 60, 0);
            AssertCandidate(FontMetadataReader.Probe(data), FontFormat.Sfnt, 60, TrueType, 3, FontProbeFacts.EmptyTable);
            Record(data, 2, Name, 61, 0);
            AssertRejected(FontMetadataReader.Probe(data), FontFormat.Sfnt, FontDiagnosticCodes.InvalidDirectory, 52, TrueType, 3, 2);
        }
        [Test]
        public void SfntCountLimitsAndDirectoryPrecedeRecordValidation() {
            var header = new byte[SfntHeaderSize];
            U32(header, 0, TrueType);
            AssertRejected(FontMetadataReader.Probe(header), FontFormat.Sfnt, FontDiagnosticCodes.InvalidDirectory, 4, TrueType);
            U16(header, SfntCountOffset, 4097);
            AssertRejected(FontMetadataReader.Probe(header), FontFormat.Sfnt, FontDiagnosticCodes.LimitExceeded, 4, TrueType, 4097);
            U16(header, SfntCountOffset, 4096);
            AssertRejected(FontMetadataReader.Probe(header), FontFormat.Sfnt, FontDiagnosticCodes.InvalidDirectory, 12, TrueType, 4096, 0);
            var atLimit = new byte[SfntHeaderSize + 4096 * SfntRecordSize];
            header.CopyTo(atLimit, 0);
            AssertCandidate(FontMetadataReader.Probe(atLimit), FontFormat.Sfnt, atLimit.Length, TrueType, 4096,
                FontProbeFacts.EmptyTable | FontProbeFacts.UnorderedTags);
            U16(header, SfntCountOffset, ushort.MaxValue);
            AssertRejected(FontMetadataReader.Probe(header, int.MaxValue), FontFormat.Sfnt, FontDiagnosticCodes.InvalidDirectory, 12,
                TrueType, ushort.MaxValue, 0);
            var directory = Convert.FromHexString("0001000000020000000000006865616400000000000000000000000178");
            AssertRejected(FontMetadataReader.Probe(directory), FontFormat.Sfnt, FontDiagnosticCodes.InvalidDirectory, 29, TrueType, 2, 1);
        }
        [TestCase(45u, 1u, 40)]
        [TestCase(4u, 1u, 36)]
        [TestCase(uint.MaxValue, uint.MaxValue, 36)]
        [TestCase(44u, uint.MaxValue, 40)]
        public void SfntRangeFailuresLocateTheFirstFailingFieldAndClearFacts(uint start, uint length, int offset) {
            var data = Convert.FromHexString("00010000000200000000000068656164000000000000002c000000016e616d65000000000000002d0000000178");
            Record(data, 1, Name, start, length);
            AssertRejected(FontMetadataReader.Probe(data), FontFormat.Sfnt, FontDiagnosticCodes.InvalidDirectory, offset, TrueType, 2, 1);
        }
        [TestCase(0x00010000u)]
        [TestCase(0x00020000u)]
        public void CollectionUsesWholeSpanAndOnlyChecksTheOffsetArraySize(uint version) {
            var data = new byte[23];
            U32(data, 0, Ttc);
            U32(data, 4, version);
            U32(data, 8, 2);
            U32(data, 12, uint.MaxValue);
            "END"u8.CopyTo(data.AsSpan(20));
            AssertCandidate(FontMetadataReader.Probe(data, 1), FontFormat.Collection, 23);
            AssertRejected(FontMetadataReader.Probe(data.AsSpan(0, 19)), FontFormat.Collection, FontDiagnosticCodes.InvalidCollection, 8);
            U32(data, 8, uint.MaxValue);
            AssertRejected(FontMetadataReader.Probe(data), FontFormat.Collection, FontDiagnosticCodes.InvalidCollection, 8);
            U32(data, 8, 0);
            AssertRejected(FontMetadataReader.Probe(data), FontFormat.Collection, FontDiagnosticCodes.InvalidCollection, 8);
            U32(data, 4, 0x00030000);
            AssertRejected(FontMetadataReader.Probe(data), FontFormat.Collection, FontDiagnosticCodes.UnsupportedFormat, 4);
        }
        [TestCase(FontFormat.Woff, Woff, WoffHeaderSize)]
        [TestCase(FontFormat.Woff2, Woff2, Woff2HeaderSize)]
        public void WebFontsCheckFlavorThenCountThenDeclaredLength(FontFormat format, uint signature, int headerSize) {
            var data = new byte[70];
            U32(data, 0, signature);
            U16(data, WebReservedOffset, 1);
            AssertRejected(FontMetadataReader.Probe(data), format, FontDiagnosticCodes.UnsupportedFormat, 4, 0);
            U32(data, WebFlavorOffset, TrueType);
            AssertRejected(FontMetadataReader.Probe(data), format, FontDiagnosticCodes.InvalidContainer, 12, TrueType);
            U16(data, WebCountOffset, 4097);
            AssertRejected(FontMetadataReader.Probe(data), format, FontDiagnosticCodes.LimitExceeded, 12, TrueType, 4097);
            U16(data, WebCountOffset, 4096);
            AssertRejected(FontMetadataReader.Probe(data), format, FontDiagnosticCodes.InvalidContainer, 8, TrueType, 4096);
            U16(data, WebCountOffset, 1);
            uint minimum = (uint)(format == FontFormat.Woff ? headerSize + 20 : headerSize);
            U32(data, WebLengthOffset, minimum - 1);
            AssertRejected(FontMetadataReader.Probe(data), format, FontDiagnosticCodes.InvalidContainer, 8, TrueType, 1);
            U32(data, WebLengthOffset, uint.MaxValue);
            AssertRejected(FontMetadataReader.Probe(data), format, FontDiagnosticCodes.InvalidContainer, 8, TrueType, 1);
            U32(data, WebLengthOffset, format == FontFormat.Woff ? minimum : minimum + 1);
            U32(data, WebCompressedSizeOffset, 1);
            AssertCandidate(FontMetadataReader.Probe(data), format, format == FontFormat.Woff ? 64 : 49, TrueType, 1, FontProbeFacts.NonzeroReserved);
        }
        [Test]
        public void Woff2CollectionFlavorAndCompressedExtent() {
            var data = new byte[51];
            U32(data, 0, Woff2);
            U32(data, WebFlavorOffset, Ttc);
            U32(data, WebLengthOffset, 50);
            U16(data, WebCountOffset, 3);
            AssertRejected(FontMetadataReader.Probe(data), FontFormat.Woff2, FontDiagnosticCodes.InvalidContainer, 20, Ttc, 3);
            U32(data, WebCompressedSizeOffset, uint.MaxValue);
            AssertRejected(FontMetadataReader.Probe(data), FontFormat.Woff2, FontDiagnosticCodes.InvalidContainer, 20, Ttc, 3);
            U32(data, WebCompressedSizeOffset, 2);
            AssertCandidate(FontMetadataReader.Probe(data, 3), FontFormat.Woff2, 50, Ttc, 3);
            U32(data, 0, Woff);
            AssertRejected(FontMetadataReader.Probe(data), FontFormat.Woff, FontDiagnosticCodes.UnsupportedFormat, 4, Ttc, 3);
        }
        [TestCase(0x00010000u)]
        [TestCase(0x00020001u)]
        [TestCase(0x00020002u)]
        public void EotVersionAndLittleEndianSizeFields(uint version) {
            var data = new byte[85];
            "LP"u8.CopyTo(data.AsSpan(EotMagicOffset));
            AssertRejected(FontMetadataReader.Probe(data), FontFormat.Eot, FontDiagnosticCodes.UnsupportedFormat, 8);
            Assert.That(FontMetadataReader.Inspect(data).Status, Is.EqualTo(FontReadStatus.NotRecognized));
            Assert.That(Assert.Throws<FontReadException>(() => FontMetadataReader.Read(data))!.Result.Status,
                Is.EqualTo(FontReadStatus.NotRecognized));
            BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(EotVersionOffset), version);
            BinaryPrimitives.WriteUInt32LittleEndian(data, 81);
            AssertRejected(FontMetadataReader.Probe(data), FontFormat.Eot, FontDiagnosticCodes.InvalidEotHeader, 0);
            BinaryPrimitives.WriteUInt32LittleEndian(data, uint.MaxValue);
            AssertRejected(FontMetadataReader.Probe(data), FontFormat.Eot, FontDiagnosticCodes.InvalidEotHeader, 0);
            BinaryPrimitives.WriteUInt32LittleEndian(data, 82);
            AssertRejected(FontMetadataReader.Probe(data), FontFormat.Eot, FontDiagnosticCodes.InvalidEotHeader, 4);
            BinaryPrimitives.WriteUInt32LittleEndian(data, 83);
            BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(4), 2);
            AssertRejected(FontMetadataReader.Probe(data), FontFormat.Eot, FontDiagnosticCodes.InvalidEotHeader, 4);
            BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(4), 1);
            AssertCandidate(FontMetadataReader.Probe(data), FontFormat.Eot, 83);
        }
        [TestCase(FontFormat.Sfnt, TrueType, SfntHeaderSize, FontDiagnosticCodes.InvalidDirectory)]
        [TestCase(FontFormat.Collection, Ttc, TtcHeaderSize, FontDiagnosticCodes.InvalidCollection)]
        [TestCase(FontFormat.Woff, Woff, WoffHeaderSize, FontDiagnosticCodes.InvalidContainer)]
        [TestCase(FontFormat.Woff2, Woff2, Woff2HeaderSize, FontDiagnosticCodes.InvalidContainer)]
        [TestCase(FontFormat.Eot, 0u, EotMinimumSize, FontDiagnosticCodes.InvalidEotHeader)]
        public void EveryTruncatedHeaderLengthReportsOnlyCompleteFields(FontFormat format, uint signature, int size, string code) {
            var data = new byte[size];
            U32(data, 0, signature);
            if(format == FontFormat.Sfnt)
                U16(data, SfntCountOffset, 4097);
            else if(format is FontFormat.Woff or FontFormat.Woff2) {
                U32(data, WebFlavorOffset, Type1);
                U16(data, WebCountOffset, 4097);
            }
            else if(format == FontFormat.Eot)
                "LP"u8.CopyTo(data.AsSpan(EotMagicOffset));
            for(int length = 0; length < size; length++) {
                var result = FontMetadataReader.Probe(data.AsSpan(0, length));
                if(length < (format == FontFormat.Eot ? 36 : 4)) {
                    AssertUnknown(result);
                    continue;
                }
                uint? flavor = format == FontFormat.Sfnt ? TrueType :
                    format is FontFormat.Woff or FontFormat.Woff2 && length >= 8 ? Type1 : null;
                int count = (format == FontFormat.Sfnt && length >= 6) ||
                    (format is FontFormat.Woff or FontFormat.Woff2 && length >= 14) ? 4097 : 0;
                AssertRejected(result, format, code, length, flavor, count);
            }
        }
        [TestCase(TrueType, FontFormat.Sfnt, FontDiagnosticCodes.InvalidDirectory, 4, TrueType)]
        [TestCase(Ttc, FontFormat.Collection, FontDiagnosticCodes.UnsupportedFormat, 4, null)]
        [TestCase(Woff, FontFormat.Woff, FontDiagnosticCodes.InvalidContainer, 36, 0u)]
        [TestCase(Woff2, FontFormat.Woff2, FontDiagnosticCodes.InvalidContainer, 36, 0u)]
        public void LeadingSignatureTakesPrecedenceOverEotMagic(uint signature, FontFormat format, string code, int offset, uint? flavor) {
            byte[] data = new byte[36];
            U32(data, 0, signature);
            "LP"u8.CopyTo(data.AsSpan(EotMagicOffset));
            AssertRejected(FontMetadataReader.Probe(data), format, code, offset, flavor);
            Assert.That(FontMetadataReader.Inspect(data).Metadata!.Format, Is.EqualTo(format));
        }
        [TestCase(FontFormat.Woff)]
        [TestCase(FontFormat.Woff2)]
        [TestCase(FontFormat.Eot)]
        public void ProbeLengthPreservesInspectionWithPrefixAndSuffix(FontFormat format) {
            byte[] data = Fixture(format);
            byte[] embedded = new byte[7 + data.Length + 13];
            Array.Fill(embedded, (byte)0xab);
            data.CopyTo(embedded, 7);
            ReadOnlySpan<byte> candidate = embedded.AsSpan(7);
            var result = FontMetadataReader.Probe(candidate);
            Assert.That(result.Status, Is.EqualTo(FontProbeStatus.Candidate));
            Assert.That(result.Length, Is.EqualTo(data.Length));
            var options = new FontReadOptions { IncludeTableInventory = true };
            var original = FontMetadataReader.Inspect(data, options);
            var sliced = FontMetadataReader.Inspect(candidate.Slice(0, result.Length), options);
            Assert.That(JsonSerializer.Serialize(sliced), Is.EqualTo(JsonSerializer.Serialize(original)));
        }
        [Test]
        public void ArbitraryAndMutatedCandidatesPreserveResultInvariants() {
            Random random = new Random(6301);
            var data = new byte[200];
            foreach(FontFormat format in new[] { FontFormat.Sfnt, FontFormat.Collection, FontFormat.Woff, FontFormat.Woff2, FontFormat.Eot, FontFormat.Unknown }) {
                byte[] original = Fixture(format);
                for(int i = 0; i < 250; i++) {
                    random.NextBytes(data);
                    original.AsSpan(0, Math.Min(data.Length, original.Length)).CopyTo(data);
                    if(original.Length != 0)
                        data[random.Next(Math.Min(data.Length, original.Length))] = (byte)random.Next(256);
                    int length = random.Next(data.Length + 1);
                    var result = FontMetadataReader.Probe(data.AsSpan(0, length), random.Next(1, 4098));
                    if(result.Status == FontProbeStatus.Candidate) {
                        Assert.That(result.Format, Is.Not.EqualTo(FontFormat.Unknown));
                        Assert.That(result.Length, Is.InRange(1, length));
                        Assert.That(result.DiagnosticCode, Is.Null);
                        Assert.That(result.ByteOffset, Is.Null);
                        Assert.That(result.TableIndex, Is.Null);
                    }
                    else if(result.Status == FontProbeStatus.NotRecognized)
                        AssertUnknown(result);
                    else {
                        Assert.That(result.Status, Is.EqualTo(FontProbeStatus.Rejected));
                        Assert.That(result.Format, Is.Not.EqualTo(FontFormat.Unknown));
                        Assert.That(result.Length, Is.Zero);
                        Assert.That(result.Facts, Is.EqualTo(FontProbeFacts.None));
                        Assert.That(result.DiagnosticCode, Is.Not.Null);
                        Assert.That(result.ByteOffset, Is.InRange(0, length));
                    }
                }
            }
        }
        [TestCase(FontFormat.Sfnt, FontProbeStatus.Candidate)]
        [TestCase(FontFormat.Collection, FontProbeStatus.Candidate)]
        [TestCase(FontFormat.Woff, FontProbeStatus.Candidate)]
        [TestCase(FontFormat.Woff2, FontProbeStatus.Candidate)]
        [TestCase(FontFormat.Eot, FontProbeStatus.Candidate)]
        [TestCase(FontFormat.Sfnt, FontProbeStatus.Rejected)]
        [TestCase(FontFormat.Unknown, FontProbeStatus.NotRecognized)]
        public void WarmedProbeAllocatesNoManagedBytes(FontFormat format, FontProbeStatus status) {
            ReadOnlySpan<byte> data = Fixture(format);
            if(status == FontProbeStatus.Rejected)
                data = data.Slice(0, SfntHeaderSize);
            int candidates = 0;
            for(int i = 0; i < 512; i++)
                candidates += FontMetadataReader.Probe(data).Status == status ? 1 : 0;
            long before = GC.GetAllocatedBytesForCurrentThread();
            for(int i = 0; i < 512; i++)
                candidates += FontMetadataReader.Probe(data).Status == status ? 1 : 0;
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.That(candidates, Is.EqualTo(1024));
            Assert.That(allocated, Is.Zero);
        }
        [TestCase(TrueType)]
        [TestCase(OpenType)]
        [TestCase(AppleTrueType)]
        [TestCase(Type1)]
        public void SfntDirectoryObservationsSurviveRejection(uint flavor) {
            const int count = 256;
            byte[] data = new byte[SfntHeaderSize + SfntRecordSize * count];
            U32(data, 0, flavor);
            U16(data, SfntCountOffset, count);
            var result = FontMetadataReader.Probe(data);
            AssertCandidate(result, FontFormat.Sfnt, data.Length, flavor, count, FontProbeFacts.UnorderedTags | FontProbeFacts.EmptyTable);
            AssertSfntFacts(result, false, true);
            U16(data, 6, 4096);
            U16(data, 8, 8);
            AssertSfntFacts(FontMetadataReader.Probe(data), true, true);
            AssertSfntFacts(FontMetadataReader.Probe(data.AsSpan(0, 5)), null, null);
            AssertSfntFacts(FontMetadataReader.Probe(data.AsSpan(0, 6)), null, false);
            result = FontMetadataReader.Probe(data.AsSpan(0, data.Length - 1));
            AssertRejected(result, FontFormat.Sfnt, FontDiagnosticCodes.InvalidDirectory, data.Length - 1, flavor, count, count - 1);
            AssertSfntFacts(result, true, false);
            result = FontMetadataReader.Probe(data, maxTables: count - 1);
            AssertRejected(result, FontFormat.Sfnt, FontDiagnosticCodes.LimitExceeded, SfntCountOffset, flavor, count);
            AssertSfntFacts(result, true, true);
            Record(data, count - 1, Name, (uint)data.Length, 1);
            result = FontMetadataReader.Probe(data);
            AssertRejected(result, FontFormat.Sfnt, FontDiagnosticCodes.InvalidDirectory, data.Length - 4, flavor, count, count - 1);
            AssertSfntFacts(result, true, true);
        }
        [Test]
        public void SfntSearchFieldsUseWideArithmeticAndCheckEveryField() {
            byte[] data = Convert.FromHexString("000100000003002000010010");
            AssertSfntFacts(FontMetadataReader.Probe(data), true, false);
            foreach(int offset in new[] { 6, 8, 10 }) {
                data[offset + 1] ^= 1;
                AssertSfntFacts(FontMetadataReader.Probe(data), false, false);
                data[offset + 1] ^= 1;
            }
            byte[] wide = Convert.FromHexString("0001000010000000000C0000");
            AssertSfntFacts(FontMetadataReader.Probe(wide), false, false);
            byte[] zero = Convert.FromHexString("000100000000000000000000");
            AssertSfntFacts(FontMetadataReader.Probe(zero), false, true);
        }
        [TestCase(FontFormat.Woff)]
        [TestCase(FontFormat.Woff2)]
        public void WebFontLengthSurvivesTruncationAndUnsupportedFlavor(FontFormat format) {
            byte[] data = Fixture(format);
            Assert.That(FontMetadataReader.Probe(data.AsSpan(0, 11)).DeclaredContainerLength, Is.Null);
            Assert.That(FontMetadataReader.Probe(data.AsSpan(0, 12)).DeclaredContainerLength, Is.EqualTo((uint)data.Length));
            U32(data, WebFlavorOffset, 0);
            var result = FontMetadataReader.Probe(data);
            Assert.That(result.DiagnosticCode, Is.EqualTo(FontDiagnosticCodes.UnsupportedFormat));
            Assert.That(result.DeclaredContainerLength, Is.EqualTo((uint)data.Length));
        }
        [Test]
        public void EotFactsSeparateDeclaredSizesVersionAndAvailablePrefix() {
            byte[] data = new byte[100];
            data[EotMagicOffset] = 0x4c;
            data[EotMagicOffset + 1] = 0x50;
            WebFontFixtures.Little32(data, 0, 99);
            WebFontFixtures.Little32(data, 4, 17);
            WebFontFixtures.Little32(data, EotVersionOffset, 0x00010000);
            var result = FontMetadataReader.Probe(data);
            AssertCandidate(result, FontFormat.Eot, 99);
            AssertEotFacts(result, 99, 0x00010000, true, true, 17, true);
            WebFontFixtures.Little32(data, EotVersionOffset, 0x1234);
            for(int length = 34; length <= 36; length++) {
                result = FontMetadataReader.Probe(data.AsSpan(0, length));
                if(length < 36)
                    Assert.That(result, Is.EqualTo(default(FontProbeResult)));
                else {
                    AssertRejected(result, FontFormat.Eot, FontDiagnosticCodes.InvalidEotHeader, length);
                    AssertEotFacts(result, 99, 0x1234, false, false, 17, true);
                }
            }
            for(int length = 79; length <= 82; length++) {
                result = FontMetadataReader.Probe(data.AsSpan(0, length));
                bool complete = length == EotMinimumSize;
                AssertRejected(result, FontFormat.Eot, complete ? FontDiagnosticCodes.UnsupportedFormat : FontDiagnosticCodes.InvalidEotHeader,
                    complete ? EotVersionOffset : length);
                AssertEotFacts(result, 99, 0x1234, false, complete, 17, true);
            }
            WebFontFixtures.Little32(data, EotVersionOffset, 0x00010000);
            WebFontFixtures.Little32(data, 4, 18);
            result = FontMetadataReader.Probe(data);
            AssertRejected(result, FontFormat.Eot, FontDiagnosticCodes.InvalidEotHeader, 4);
            AssertEotFacts(result, 99, 0x00010000, true, true, 18, false);
            Array.Clear(data, 0, EotMagicOffset);
            result = FontMetadataReader.Probe(data);
            AssertRejected(result, FontFormat.Eot, FontDiagnosticCodes.UnsupportedFormat, EotVersionOffset);
            AssertEotFacts(result, 0, 0, false, true, 0, false);
        }
        [TestCase(FontFormat.Sfnt, 12, 16)]
        [TestCase(FontFormat.Collection, 12, 0)]
        [TestCase(FontFormat.Woff, 44, 0)]
        [TestCase(FontFormat.Woff2, 48, 0)]
        [TestCase(FontFormat.Eot, 82, 0)]
        public void StreamMatchesSpanAtEachTruncationAndReadsOnlyRequiredBytes(FontFormat format, int header, int directory) {
            byte[] data = Fixture(format);
            for(int length = 0; length <= data.Length; length++) {
                int chunks = length % 3 + 1;
                foreach(int origin in new[] { 0, 31 }) {
                    using(var stream = new ProbeInput(data, length, origin, chunks)) {
                        var span = data.AsSpan(0, length);
                        var result = FontMetadataReader.ProbeStream(stream);
                        Assert.That(result, Is.EqualTo(FontMetadataReader.Probe(span)), $"Automatic, length {length}");
                        int expectedBytes = length < 4 ? length : Math.Min(header, length);
                        if(format == FontFormat.Eot && length < 36)
                            expectedBytes = Math.Min(4, length);
                        if(length >= header + directory)
                            expectedBytes += directory;
                        Assert.That(stream.BytesRead, Is.EqualTo(expectedBytes), $"Automatic, length {length}");
                        Assert.That(stream.Position, Is.EqualTo(origin));
                        Assert.That(stream.CanRead, Is.True);
                        Assert.That(FontMetadataReader.ProbeStreamAs(stream, format), Is.EqualTo(FontMetadataReader.ProbeAs(span, format)),
                            $"Explicit, length {length}");
                        Assert.That(stream.Position, Is.EqualTo(origin));
                    }
                }
            }
        }
        [Test]
        public void UnknownInputAndEmptyRangeUseOnlyRecognitionBytes() {
            using(var unknown = new ProbeInput(new byte[36], 1000, 13, 2)) {
                AssertUnknown(FontMetadataReader.ProbeStream(unknown));
                Assert.That(unknown.BytesRead, Is.EqualTo(36));
                AssertUnknown(FontMetadataReader.ProbeStreamAs(unknown, FontFormat.Woff));
                Assert.That(unknown.BytesRead, Is.EqualTo(40));
            }
            using(var pastEnd = new ProbeInput([], -1, 13, 1)) {
                AssertUnknown(FontMetadataReader.ProbeStream(pastEnd));
                Assert.That(pastEnd.BytesRead, Is.Zero);
                Assert.That(pastEnd.Position, Is.EqualTo(13));
            }
        }
        [Test]
        public void StreamValidatesArgumentsAndRestoresPositionOnAllFailures() {
            Assert.Throws<ArgumentNullException>(() => FontMetadataReader.ProbeStream(null!));
            using(var unreadable = new ProbeInput([], 0, 0, 1) { Readable = false }) {
                Assert.Throws<ArgumentException>(() => FontMetadataReader.ProbeStream(unreadable));
            }
            using(var unseekable = new ProbeInput([], 0, 0, 1) { Seekable = false }) {
                Assert.Throws<NotSupportedException>(() => FontMetadataReader.ProbeStream(unseekable));
            }
            using(var stream = new ProbeInput(Fixture(FontFormat.Sfnt), 1000, 17, 1))
            using(var cancellation = new CancellationTokenSource()) {
                Assert.Throws<ArgumentOutOfRangeException>(() => FontMetadataReader.ProbeStream(stream, 0));
                stream.AfterRead = () => {
                    if(stream.BytesRead == SfntHeaderSize + 1)
                        cancellation.Cancel();
                };
                Assert.Throws<OperationCanceledException>(() => FontMetadataReader.ProbeStream(stream, cancellationToken: cancellation.Token));
                Assert.That(stream.BytesRead, Is.EqualTo(SfntHeaderSize + 1));
                Assert.That(stream.Position, Is.EqualTo(17));
                Assert.Throws<OperationCanceledException>(() => FontMetadataReader.ProbeStream(stream, cancellationToken: cancellation.Token));
                Assert.That(stream.BytesRead, Is.EqualTo(SfntHeaderSize + 1));
                stream.AfterRead = null;
                stream.StopAt = 19;
                Assert.Throws<EndOfStreamException>(() => FontMetadataReader.ProbeStream(stream));
                Assert.That(stream.Position, Is.EqualTo(17));
                var failure = new IOException("Read failed.");
                stream.AfterRead = () => throw failure;
                Assert.That(Assert.Throws<IOException>(() => FontMetadataReader.ProbeStream(stream)), Is.SameAs(failure));
                Assert.That(stream.Position, Is.EqualTo(17));
                stream.AfterRead = null;
                stream.StopAt = int.MaxValue;
                stream.RestoreFailure = new IOException("Position restoration failed.");
                Assert.That(Assert.Throws<IOException>(() => FontMetadataReader.ProbeStream(stream)), Is.SameAs(stream.RestoreFailure));
                Assert.That(stream.CanRead, Is.True);
            }
        }
        [TestCase(FontFormat.Sfnt, 28, 24)]
        [TestCase(FontFormat.Collection, 12, null)]
        [TestCase(FontFormat.Woff, 44, 8)]
        [TestCase(FontFormat.Woff2, 48, 8)]
        [TestCase(FontFormat.Eot, 82, 0)]
        public void StreamChecksRepresentableLengthAtTheBoundary(FontFormat format, int readBytes, int? limitOffset) {
            byte[] prefix = Fixture(format).AsSpan(0, readBytes).ToArray();
            const long origin = (long)int.MaxValue + 19;
            for(uint end = int.MaxValue; end <= (uint)int.MaxValue + 1; end++) {
                switch(format) {
                    case FontFormat.Sfnt:
                        Record(prefix, 0, Name, end - 1, 1);
                        break;
                    case FontFormat.Woff:
                    case FontFormat.Woff2:
                        U32(prefix, WebLengthOffset, end);
                        break;
                    case FontFormat.Eot:
                        WebFontFixtures.Little32(prefix, 0, end);
                        break;
                }
                using(var stream = new ProbeInput(prefix, end, origin, 3)) {
                    var result = FontMetadataReader.ProbeStream(stream);
                    Assert.That(result.Format, Is.EqualTo(format));
                    Assert.That(stream.BytesRead, Is.EqualTo(readBytes));
                    Assert.That(stream.Position, Is.EqualTo(origin));
                    if(end == int.MaxValue) {
                        Assert.That(result.Status, Is.EqualTo(FontProbeStatus.Candidate));
                        Assert.That(result.Length, Is.EqualTo(int.MaxValue));
                    }
                    else {
                        Assert.That(result.Status, Is.EqualTo(FontProbeStatus.Rejected));
                        Assert.That(result.DiagnosticCode, Is.EqualTo(FontDiagnosticCodes.LimitExceeded));
                        Assert.That(result.Length, Is.Zero);
                        Assert.That(result.ByteOffset, Is.EqualTo(limitOffset));
                        Assert.That(result.TableIndex, Is.EqualTo(format == FontFormat.Sfnt ? (int?)0 : null));
                    }
                }
            }
        }
        [Test]
        public void SmallWebFontInHugeStreamAndLaterInvalidSfntRecord() {
            const long available = 1L << 33;
            byte[] woff = Fixture(FontFormat.Woff);
            using(var stream = new ProbeInput(woff.AsSpan(0, 44).ToArray(), available, 13, 3)) {
                Assert.That(FontMetadataReader.ProbeStream(stream), Is.EqualTo(FontMetadataReader.Probe(woff)));
                Assert.That(stream.BytesRead, Is.EqualTo(44));
            }
            byte[] sfnt = new byte[SfntHeaderSize + 2 * SfntRecordSize];
            U32(sfnt, 0, TrueType);
            U16(sfnt, SfntCountOffset, 2);
            Record(sfnt, 0, Name, uint.MaxValue, uint.MaxValue);
            Record(sfnt, 1, Head, 0, 1);
            using(var stream = new ProbeInput(sfnt, available, 0, 3)) {
                var result = FontMetadataReader.ProbeStream(stream);
                AssertRejected(result, FontFormat.Sfnt, FontDiagnosticCodes.InvalidDirectory, 36, TrueType, 2, 1);
                AssertSfntFacts(result, false, true);
                Assert.That(stream.BytesRead, Is.EqualTo(sfnt.Length));
            }
        }
        [Test]
        public void LargeDirectoryUsesBoundedChunksAndHonorsTheTableLimit() {
            const int count = 256;
            byte[] data = new byte[SfntHeaderSize + SfntRecordSize * count];
            U32(data, 0, TrueType);
            U16(data, SfntCountOffset, count);
            using(var stream = new ProbeInput(data, data.Length, 12, 3)) {
                Assert.That(FontMetadataReader.ProbeStream(stream, 32), Is.EqualTo(FontMetadataReader.Probe(data, 32)));
                Assert.That(stream.BytesRead, Is.EqualTo(SfntHeaderSize));
                Assert.That(FontMetadataReader.ProbeStream(stream), Is.EqualTo(FontMetadataReader.Probe(data)));
                Assert.That(stream.BytesRead, Is.EqualTo(SfntHeaderSize + data.Length));
                Assert.That(stream.LargestRequest, Is.LessThan(data.Length - SfntHeaderSize));
            }
        }
        [TestCase(FontFormat.Unknown)]
        [TestCase((FontFormat)123)]
        public void InvalidExpectedFormatThrows(FontFormat format) {
            Assert.Throws<ArgumentOutOfRangeException>(() => FontMetadataReader.ProbeAs([], format));
            using(var stream = new MemoryStream()) {
                Assert.Throws<ArgumentOutOfRangeException>(() => FontMetadataReader.ProbeStreamAs(stream, format));
            }
            Assert.Throws<ArgumentOutOfRangeException>(() => FontMetadataReader.Inspect(Array.Empty<byte>(),
                new FontReadOptions { ExpectedFormat = format }));
        }
        [TestCase(FontFormat.Sfnt)]
        [TestCase(FontFormat.Collection)]
        [TestCase(FontFormat.Woff)]
        [TestCase(FontFormat.Woff2)]
        [TestCase(FontFormat.Eot)]
        public void ExpectedFormatRequiresItsOwnSignature(FontFormat format) {
            byte[] data = Fixture(format);
            Assert.That(FontMetadataReader.ProbeAs(data, format), Is.EqualTo(FontMetadataReader.Probe(data)));
            Assert.That(FontMetadataReader.Inspect(data, new FontReadOptions { ExpectedFormat = format }).Metadata!.Format, Is.EqualTo(format));
            foreach(var other in Enum.GetValues<FontFormat>()) {
                if(other == format || other == FontFormat.Unknown)
                    continue;
                AssertUnknown(FontMetadataReader.ProbeAs(data, other));
                using(var stream = new MemoryStream(data)) {
                    AssertUnknown(FontMetadataReader.ProbeStreamAs(stream, other));
                }
                var options = new FontReadOptions { ExpectedFormat = other };
                Assert.That(FontMetadataReader.Inspect(data, options).Status, Is.EqualTo(FontReadStatus.NotRecognized));
                Assert.That(Assert.Throws<FontReadException>(() => FontMetadataReader.Read(data, options))!.Result.Status,
                    Is.EqualTo(FontReadStatus.NotRecognized));
            }
        }
        [TestCase(256, FontFormat.Sfnt, FontReadStatus.Failed)]
        [TestCase(257, FontFormat.Eot, FontReadStatus.Complete)]
        public async Task ExpectedEotResolvesTheLeadingSignatureCollision(int length, FontFormat autoFormat, FontReadStatus autoStatus) {
            byte[] data = CollidingEot(length);
            var options = new FontReadOptions { ExpectedFormat = FontFormat.Eot };
            var automatic = FontMetadataReader.Inspect(data);
            Assert.That(automatic.Status, Is.EqualTo(autoStatus));
            Assert.That(automatic.Metadata!.Format, Is.EqualTo(autoFormat));
            var probe = FontMetadataReader.Probe(data);
            if(length == 256)
                AssertRejected(probe, FontFormat.Sfnt, FontDiagnosticCodes.LimitExceeded, SfntCountOffset, TrueType, data[4] << 8);
            else
                AssertCandidate(probe, FontFormat.Eot, length);
            AssertCandidate(FontMetadataReader.ProbeAs(data, FontFormat.Eot), FontFormat.Eot, length);
            Assert.That(FontMetadataReader.Read(data, options).Faces[0].FamilyName, Is.EqualTo("A"));
            using(var stream = new MemoryStream(data)) {
                AssertCandidate(FontMetadataReader.ProbeStreamAs(stream, FontFormat.Eot), FontFormat.Eot, length);
                Assert.That(FontMetadataReader.Read(stream, options).Faces[0].FamilyName, Is.EqualTo("A"));
                Assert.That((await FontMetadataReader.ReadAsync(stream, options)).Faces[0].FamilyName, Is.EqualTo("A"));
            }
            string path = Path.GetTempFileName();
            try {
                File.WriteAllBytes(path, data);
                Assert.That(FontMetadataReader.ReadFile(path, options).Faces[0].FamilyName, Is.EqualTo("A"));
                Assert.That((await FontMetadataReader.ReadFileAsync(path, options)).Faces[0].FamilyName, Is.EqualTo("A"));
            }
            finally { File.Delete(path); }
        }
        [Test]
        public async Task ExpectedEotChecksMagicVersionTruncationAndInputLimit() {
            byte[] data = CollidingEot(256);
            var options = new FontReadOptions { ExpectedFormat = FontFormat.Eot };
            WebFontFixtures.Little32(data, EotVersionOffset, 0x1234);
            var unsupported = FontMetadataReader.Inspect(data, options);
            Assert.That(unsupported.Status, Is.EqualTo(FontReadStatus.Unsupported));
            Assert.That(unsupported.Metadata!.Format, Is.EqualTo(FontFormat.Eot));
            Assert.That(unsupported.Diagnostics[0].Code, Is.EqualTo(FontDiagnosticCodes.UnsupportedFormat));
            Assert.That(unsupported.Diagnostics[0].ByteOffset, Is.EqualTo(EotVersionOffset));
            Assert.Throws<FontFeatureNotSupportedException>(() => FontMetadataReader.Read(data, options));
            AssertRejected(FontMetadataReader.ProbeAs(data, FontFormat.Eot), FontFormat.Eot, FontDiagnosticCodes.UnsupportedFormat, EotVersionOffset);
            foreach(int length in new[] { 36, 79, 80, 81 }) {
                var truncated = FontMetadataReader.Inspect(data, 0, length, options);
                Assert.That(truncated.Status, Is.EqualTo(FontReadStatus.Failed));
                Assert.That(truncated.Metadata!.Format, Is.EqualTo(FontFormat.Eot));
                Assert.That(truncated.Diagnostics[0].Code, Is.EqualTo(FontDiagnosticCodes.InvalidEotHeader));
                Assert.That(truncated.Diagnostics[0].ByteOffset, Is.EqualTo(length));
            }
            var limited = new FontReadOptions { ExpectedFormat = FontFormat.Eot, Limits = new FontReadLimits { MaxInputBytes = 36 } };
            AssertInputLimit(FontMetadataReader.Inspect(data, limited), FontFormat.Eot);
            using(var stream = new MemoryStream(data)) {
                AssertInputLimit(FontMetadataReader.Inspect(stream, limited), FontFormat.Eot);
                AssertInputLimit(await FontMetadataReader.InspectAsync(stream, limited), FontFormat.Eot);
            }
            var tooShort = new FontReadOptions { ExpectedFormat = FontFormat.Eot, Limits = new FontReadLimits { MaxInputBytes = 35 } };
            AssertInputLimit(FontMetadataReader.Inspect(data, tooShort), null);
            data[EotMagicOffset] = 0;
            AssertUnknown(FontMetadataReader.ProbeAs(data, FontFormat.Eot));
            Assert.That(FontMetadataReader.Inspect(data, options).Status, Is.EqualTo(FontReadStatus.NotRecognized));
            Assert.That(FontMetadataReader.Inspect(data, limited).Status, Is.EqualTo(FontReadStatus.NotRecognized));
        }
        static byte[] CollidingEot(int length) {
            byte[] payload = Sfnt(("name", Convert.FromHexString("0000000100120003000104090001000200000041")));
            byte[] container = WebFontFixtures.Eot(payload, version: 0x00010000, family: "");
            Array.Resize(ref payload, payload.Length + length - container.Length);
            return WebFontFixtures.Eot(payload, version: 0x00010000, family: "");
        }
        static void AssertInputLimit(FontInspectionResult result, FontFormat? format) {
            Assert.That(result.Status, Is.EqualTo(FontReadStatus.Failed));
            Assert.That(result.Metadata?.Format, Is.EqualTo(format));
            Assert.That(result.Diagnostics[0].LimitReason, Is.EqualTo(nameof(FontReadLimits.MaxInputBytes)));
        }
        static void AssertSfntFacts(FontProbeResult result, bool? search, bool? fits) {
            Assert.That(result.SfntSearchFieldsMatch, Is.EqualTo(search));
            Assert.That(result.SfntDirectoryFits, Is.EqualTo(fits));
            Assert.That(result.DeclaredContainerLength, Is.Null);
            Assert.That(result.EotFacts, Is.Null);
        }
        static void AssertEotFacts(FontProbeResult result, uint length, uint version, bool supported, bool complete, uint payload, bool fits) {
            Assert.That(result.DeclaredContainerLength, Is.EqualTo(length));
            Assert.That(result.EotFacts, Is.Not.Null);
            var facts = result.EotFacts!.Value;
            using(Assert.EnterMultipleScope()) {
                Assert.That(facts.Version, Is.EqualTo(version));
                Assert.That(facts.IsVersionSupported, Is.EqualTo(supported));
                Assert.That(facts.HasCompletePrefix, Is.EqualTo(complete));
                Assert.That(facts.FontDataSize, Is.EqualTo(payload));
                Assert.That(facts.DeclaredSizesFit, Is.EqualTo(fits));
            }
        }
        static byte[] Fixture(FontFormat format) {
            byte[] names = WebFontFixtures.NameData();
            return format switch {
                FontFormat.Sfnt => Sfnt(("name", names)),
                FontFormat.Collection => Collection([("name", names)]),
                FontFormat.Woff => WebFontFixtures.Woff(new WebFontFixtures.Table("name", names)),
                FontFormat.Woff2 => WebFontFixtures.Woff2([new WebFontFixtures.Table("name", names)], [[0], [0]]),
                FontFormat.Eot => WebFontFixtures.Eot(Sfnt(("name", names))),
                _ => [],
            };
        }
        static void Record(byte[] data, int index, uint tag, uint start, uint length) {
            int position = SfntHeaderSize + index * SfntRecordSize;
            U32(data, position, tag);
            U32(data, position + 8, start);
            U32(data, position + 12, length);
        }
        static void AssertUnknown(FontProbeResult result) {
            AssertResult(result, FontProbeStatus.NotRecognized, FontFormat.Unknown, 0, null, 0, FontProbeFacts.None, null, null, null);
        }
        static void AssertCandidate(FontProbeResult result, FontFormat format, int length, uint? flavor = null,
            int count = 0, FontProbeFacts facts = FontProbeFacts.None) {
            AssertResult(result, FontProbeStatus.Candidate, format, length, flavor, count, facts, null, null, null);
        }
        static void AssertRejected(FontProbeResult result, FontFormat format, string code, int offset, uint? flavor = null,
            int count = 0, int? tableIndex = null) {
            AssertResult(result, FontProbeStatus.Rejected, format, 0, flavor, count, FontProbeFacts.None, code, offset, tableIndex);
        }
        static void AssertResult(FontProbeResult result, FontProbeStatus status, FontFormat format, int length, uint? flavor,
            int count, FontProbeFacts facts, string? code, int? offset, int? tableIndex) {
            using(Assert.EnterMultipleScope()) {
                Assert.That(result.Status, Is.EqualTo(status));
                Assert.That(result.Format, Is.EqualTo(format));
                Assert.That(result.Length, Is.EqualTo(length));
                Assert.That(result.SfntFlavor, Is.EqualTo(flavor));
                Assert.That(result.TableCount, Is.EqualTo(count));
                Assert.That(result.Facts, Is.EqualTo(facts));
                Assert.That(result.DiagnosticCode, Is.EqualTo(code));
                Assert.That(result.ByteOffset, Is.EqualTo(offset));
                Assert.That(result.TableIndex, Is.EqualTo(tableIndex));
            }
        }
        sealed class ProbeInput : Stream {
            readonly byte[] prefix;
            readonly long available, origin;
            readonly int maxRead;
            long position;
            bool disposed;
            internal ProbeInput(byte[] prefix, long available, long origin, int maxRead) {
                this.prefix = prefix;
                this.available = available;
                this.origin = origin;
                this.maxRead = maxRead;
                position = origin;
            }
            public bool Readable { get; init; } = true;
            public bool Seekable { get; init; } = true;
            public override bool CanRead { get { return Readable && !disposed; } }
            public override bool CanSeek { get { return Seekable; } }
            public override bool CanWrite { get { return false; } }
            public override long Length { get { return origin + available; } }
            public override long Position {
                get { return position; }
                set {
                    if(RestoreFailure != null)
                        throw RestoreFailure;
                    position = value;
                }
            }
            public int BytesRead { get; private set; }
            public int LargestRequest { get; private set; }
            public int StopAt { get; set; } = int.MaxValue;
            public Action? AfterRead { get; set; }
            public IOException? RestoreFailure { get; set; }
            public override int Read(Span<byte> buffer) {
                LargestRequest = Math.Max(LargestRequest, buffer.Length);
                long offset = position - origin;
                Assert.That(offset, Is.GreaterThanOrEqualTo(0));
                Assert.That(offset + buffer.Length, Is.LessThanOrEqualTo(Math.Min(prefix.Length, available)),
                    "Probe requested bytes outside the supplied header or directory.");
                int count = (int)Math.Max(0, Math.Min(Math.Min(buffer.Length, maxRead), StopAt - offset));
                prefix.AsSpan((int)offset, count).CopyTo(buffer);
                position += count;
                BytesRead += count;
                AfterRead?.Invoke();
                return count;
            }
            public override int Read(byte[] buffer, int offset, int count) {
                return Read(buffer.AsSpan(offset, count));
            }
            public override long Seek(long offset, SeekOrigin origin) {
                throw new NotSupportedException();
            }
            public override void Flush() {
                throw new NotSupportedException();
            }
            public override void SetLength(long value) {
                throw new NotSupportedException();
            }
            public override void Write(byte[] buffer, int offset, int count) {
                throw new NotSupportedException();
            }
            protected override void Dispose(bool disposing) {
                disposed = true;
                base.Dispose(disposing);
            }
        }
    }
}
