using System;
using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Text.Json;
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
    }
}
