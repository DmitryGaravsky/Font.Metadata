using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Fonts.Metadata.Internal;
using NUnit.Framework;
using static Fonts.Metadata.Tests.FontFixtures;
using static Fonts.Metadata.Tests.WebFontFixtures;

namespace Fonts.Metadata.Tests {
    [TestFixture]
    public sealed class WebXmlMetadataTests {
        static readonly byte[] xml = Encoding.UTF8.GetBytes("""
            <?xml version="1.0" encoding="utf-8"?>
            <metadata version="1.0">
              <uniqueid id="font-1"/>
              <vendor name="Foundry" url="https://example.test/" dir="ltr"/>
              <credits><credit name="Designer" role="design"/><credit name="Editor"/></credits>
              <license id="maker-1.0" url="https://example.test/eula"><text lang="en">A &amp; <span>B</span></text><text xml:lang="fr" lang="en">É</text><text>Common</text><text xml:lang="fr">Encore</text></license>
              <license id="maker-2.0"/>
              <description><text xml:lang="en">Description</text></description>
              <copyright><text>Copyright</text></copyright><trademark><text>Trademark</text></trademark>
              <extension><license id="ignored"/></extension><licensee name="Customer"/>
            </metadata>
            """);
        static byte[] Font(bool brotli, bool compressedTable = false) {
            byte[] name = NameData();
            if(compressedTable)
                Array.Resize(ref name, 512);
            var table = new Table("name", name, Compressed: compressedTable);
            return brotli ? Woff2([table]) : Woff(table);
        }
        static byte[] WithXml(bool brotli, byte[] data) {
            return WithXmlBlock(Font(brotli), Compress(data, brotli), data.Length, brotli);
        }
        [TestCase(false)]
        [TestCase(true)]
        public async Task ReadsVerifiedXmlWithOrderedAttributionAndStableFaces(bool brotli) {
            byte[] data = WithXml(brotli, xml);
            var baseline = FontMetadataReader.Read(Font(brotli));
            var sync = FontMetadataReader.Read(data);
            using(var stream = new MemoryStream(data)) {
                var asyncResult = await FontMetadataReader.ReadAsync(stream);
                Assert.That(asyncResult.XmlMetadata!.XmlBytes, Is.EqualTo(xml));
            }
            Assert.That(baseline.XmlMetadata!.Status, Is.EqualTo(FontSectionStatus.Missing));
            Assert.That(sync.Faces[0].FamilyName, Is.EqualTo(baseline.Faces[0].FamilyName));
            var result = sync.XmlMetadata!;
            Assert.That(result.Status, Is.EqualTo(FontSectionStatus.Complete));
            Assert.That(result.XmlBytes, Is.EqualTo(xml));
            Assert.That(() => ((IList<byte>)result.XmlBytes!)[0] = 0, Throws.TypeOf<NotSupportedException>());
            Array.Clear(data);
            Assert.That(result.XmlBytes, Is.EqualTo(xml));
            Assert.That(result.Fields.Select(field => field.Element), Is.EqualTo(new[] {
                "uniqueid", "vendor", "credits", "license", "license", "description", "copyright", "trademark", "licensee"
            }));
            Assert.That(result.Fields[0].Id, Is.EqualTo("font-1"));
            Assert.That(result.Fields[1].Name, Is.EqualTo("Foundry"));
            Assert.That(result.Fields[1].Direction, Is.EqualTo("ltr"));
            Assert.That(result.Fields[2].Credits.Select(credit => credit.Name), Is.EqualTo(new[] { "Designer", "Editor" }));
            Assert.That(result.Fields[2].Credits[0].Role, Is.EqualTo("design"));
            var license = result.Fields[3];
            Assert.That(license.Id, Is.EqualTo("maker-1.0"));
            Assert.That(license.Url, Is.EqualTo("https://example.test/eula"));
            Assert.That(license.Values.Select(value => (value.Language, value.Value)), Is.EqualTo(new[] {
                ("en", "A & B"), ("fr", "É"), (null, "Common"), ("fr", "Encore")
            }));
            Assert.That(result.Fields[4].Id, Is.EqualTo("maker-2.0"));
        }
        [TestCase(false)]
        [TestCase(true)]
        public void DistinguishesMissingUnreadAndInapplicable(bool brotli) {
            byte[] font = Font(brotli);
            Assert.That(FontMetadataReader.Read(font).XmlMetadata!.Status, Is.EqualTo(FontSectionStatus.Missing));
            Assert.That(FontMetadataReader.Inspect(font.AsSpan(0, 12)).Metadata!.XmlMetadata!.Status,
                Is.EqualTo(FontSectionStatus.NotRead));
            Assert.That(FontMetadataReader.Read(Sfnt(("name", NameData()))).XmlMetadata, Is.Null);
            byte[] data = WithXml(brotli, xml);
            U16(data, 12, 0);
            Assert.That(FontMetadataReader.Inspect(data).Metadata!.XmlMetadata!.Status, Is.EqualTo(FontSectionStatus.NotRead));
            var limited = FontMetadataReader.Inspect(data, new FontReadOptions {
                Limits = new FontReadLimits { MaxInputBytes = 12 }
            });
            Assert.That(limited.Metadata!.XmlMetadata!.Status, Is.EqualTo(FontSectionStatus.NotRead));
        }
        [TestCase(false)]
        [TestCase(true)]
        public void VerifiesExactCompressedInputAndOutput(bool brotli) {
            byte[] compressed = Compress(xml, brotli);
            byte[] corrupted = (byte[])compressed.Clone();
            corrupted[0] = 0xff;
            foreach(var (payload, length) in new[] {
                (compressed[..^1], xml.Length), (compressed.Concat(new byte[] { 0 }).ToArray(), xml.Length),
                (compressed.Concat(compressed).ToArray(), xml.Length), (corrupted, xml.Length),
                (compressed, xml.Length + 1), (compressed, xml.Length - 1)
            }) {
                byte[] data = WithXmlBlock(Font(brotli), payload, length, brotli);
                var result = FontMetadataReader.Inspect(data);
                AssertProblem(result, FontSectionStatus.Invalid, FontDiagnosticCodes.InvalidCompressedData);
                Assert.That(result.Metadata!.XmlMetadata!.XmlBytes, Is.Null);
                var strict = Assert.Throws<FontReadException>(() => FontMetadataReader.Read(data));
                AssertProblem(strict!.Result, FontSectionStatus.Invalid, FontDiagnosticCodes.InvalidCompressedData);
            }
        }
        [TestCase(false)]
        [TestCase(true)]
        public void ReturnsExactBytesOnlyAfterDecodingAndDiscardsUnverifiedFields(bool brotli) {
            foreach(byte[] document in new[] {
                "<metadata version='1.0'><license/></metadato>"u8.ToArray(),
                "<!DOCTYPE metadata SYSTEM 'file:///no-access'><metadata version='1.0'/>"u8.ToArray(),
                "<metadata version='1.0'/><vendor/>"u8.ToArray(),
                "<metadata version='2.0'/>"u8.ToArray(),
                "<?xml version='1.0' encoding='iso-8859-1'?><metadata version='1.0'/>"u8.ToArray(),
                Encoding.Unicode.GetPreamble().Concat(Encoding.Unicode.GetBytes("<metadata version='1.0'/>")).ToArray(),
                "<metadata version='1.0'>"u8.ToArray().Concat(new byte[] { 0xff }).Concat("</metadata>"u8.ToArray()).ToArray()
            }) {
                var result = FontMetadataReader.Inspect(WithXml(brotli, document));
                AssertProblem(result, FontSectionStatus.Invalid, FontDiagnosticCodes.InvalidXmlMetadata);
                Assert.That(result.Metadata!.XmlMetadata!.XmlBytes, Is.EqualTo(document));
            }
            byte[] bom = Encoding.UTF8.GetPreamble().Concat(xml).ToArray();
            Assert.That(FontMetadataReader.Read(WithXml(brotli, bom)).XmlMetadata!.XmlBytes, Is.EqualTo(bom));
        }
        [TestCase(false)]
        [TestCase(true)]
        public void RangeAndOverlapNeverExposeXmlBytes(bool brotli) {
            byte[] data = WithXml(brotli, xml);
            int header = brotli ? 28 : 24;
            U32(data, header + 4, (uint)data.Length);
            var result = FontMetadataReader.Inspect(data);
            AssertProblem(result, FontSectionStatus.Invalid, FontDiagnosticCodes.InvalidContainer);
            Assert.That(result.Metadata!.XmlMetadata!.XmlBytes, Is.Null);
            data = WithXml(brotli, xml);
            uint start = System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(header));
            U32(data, header + 12, start + 4);
            U32(data, header + 16, 1);
            result = FontMetadataReader.Inspect(data);
            AssertProblem(result, FontSectionStatus.Invalid, FontDiagnosticCodes.InvalidContainer);
            Assert.That(result.Metadata!.XmlMetadata!.XmlBytes, Is.Null);
        }
        [TestCase(false)]
        [TestCase(true)]
        public void LimitsAreInclusiveAndShareTableDecompressionWork(bool brotli) {
            byte[] font = Font(brotli, compressedTable: true);
            var document = "<metadata version='1.0'><license><text>X</text></license></metadata>"u8.ToArray();
            byte[] compressed = Compress(document, brotli);
            byte[] data = WithXmlBlock(font, compressed, document.Length, brotli);
            const int tableLength = 512;
            int total = tableLength + document.Length;
            Assert.That(Inspect(data, new FontReadLimits {
                MaxXmlMetadataBytes = document.Length,
                MaxXmlDepth = 3,
                MaxTotalDecodedBytes = total
            }).Status, Is.EqualTo(FontReadStatus.Complete));
            CheckLimit(data, new FontReadLimits { MaxXmlMetadataBytes = document.Length - 1 }, nameof(FontReadLimits.MaxXmlMetadataBytes));
            CheckLimit(data, new FontReadLimits { MaxTotalDecodedBytes = total - 1 }, nameof(FontReadLimits.MaxTotalDecodedBytes));
            CheckLimit(data, new FontReadLimits { MaxXmlDepth = 2 }, nameof(FontReadLimits.MaxXmlDepth), document);
            byte[] underreported = WithXmlBlock(font, compressed, document.Length - 1, brotli);
            CheckLimit(underreported, new FontReadLimits { MaxTotalDecodedBytes = total - 1 }, nameof(FontReadLimits.MaxTotalDecodedBytes));
            AssertProblem(Inspect(underreported, new FontReadLimits { MaxTotalDecodedBytes = total }),
                FontSectionStatus.Invalid, FontDiagnosticCodes.InvalidCompressedData);
        }
        [TestCase(false)]
        [TestCase(true)]
        public void RetainedBuffersAndExpansionAreBounded(bool brotli) {
            byte[] document = Encoding.UTF8.GetBytes("<metadata version='1.0'><description><text>" +
                new string('x', 2048) + "</text></description></metadata>");
            byte[] compressed = Compress(document, brotli);
            byte[] data = WithXmlBlock(Font(brotli), compressed, document.Length, brotli);
            int retained = document.Length + (brotli ? 0 : compressed.Length);
            int ratio = (document.Length + compressed.Length - 1) / compressed.Length;
            CheckLimit(data, new FontReadLimits { MaxRetainedDecodedBytes = retained - 1 }, nameof(FontReadLimits.MaxRetainedDecodedBytes));
            CheckLimit(data, new FontReadLimits { MaxExpansionRatio = ratio - 1 }, nameof(FontReadLimits.MaxExpansionRatio));
            Assert.That(Inspect(data, new FontReadLimits {
                MaxRetainedDecodedBytes = retained,
                MaxExpansionRatio = ratio
            }).Status, Is.EqualTo(FontReadStatus.Complete));
        }
        [Test]
        public void Woff2CollectionHasOneIndependentBlock() {
            var font = Woff2([new Table("name", NameData("One")), new Table("name", NameData("Two"))], [[0], [1]]);
            byte[] document = "<metadata version='1.0'><license id='shared'/></metadata>"u8.ToArray();
            var good = FontMetadataReader.Read(WithXmlBlock(font, Compress(document, true), document.Length, true));
            Assert.That(good.XmlMetadata!.Fields.Single().Id, Is.EqualTo("shared"));
            var broken = FontMetadataReader.Inspect(WithXmlBlock(font, Compress(document, true)[..^1], document.Length, true));
            Assert.That(broken.Status, Is.EqualTo(FontReadStatus.Partial));
            Assert.That(broken.Metadata!.XmlMetadata!.Status, Is.EqualTo(FontSectionStatus.Invalid));
            Assert.That(broken.Faces.Select(face => (face.Index, face.FamilyName)), Is.EqualTo(new[] { (0, "One"), (1, "Two") }));
        }
        [TestCase(false, false)]
        [TestCase(true, false)]
        [TestCase(false, true)]
        [TestCase(true, true)]
        public void CancellationDuringXmlDecodingOrExtractionUsesTheCallerToken(bool brotli, bool duringExtraction) {
            byte[] font = Font(brotli);
            byte[] data = WithXmlBlock(font, Compress(xml, brotli), xml.Length, brotli);
            int header = brotli ? 28 : 24;
            using(var cancelled = new CancellationTokenSource()) {
                ReadingContext? context = null;
                int extractionChecks = 0;
                context = new ReadingContext(new FontReadLimits(), cancelled.Token, () => {
                    // Extraction starts only after compressed completion is verified.
                    if(duringExtraction ? context!.HasUsableMetadata && ++extractionChecks == 5 : context!.DecodedBytes > 0)
                        cancelled.Cancel();
                    cancelled.Token.ThrowIfCancellationRequested();
                });
                var ex = Assert.Throws<OperationCanceledException>(() =>
                    WoffXmlMetadataReader.Read(data, header, header + 12, font.Length, brotli, context));
                Assert.That(ex!.CancellationToken, Is.EqualTo(cancelled.Token));
                Assert.That(context.XmlMetadata, Is.Null);
                Assert.That(context.Diagnostics.Count, Is.Zero);
                Assert.That(context.RetainedBytes, Is.Zero);
            }
        }
        static FontInspectionResult Inspect(byte[] data, FontReadLimits limits) {
            return FontMetadataReader.Inspect(data, new FontReadOptions { Limits = limits });
        }
        static void CheckLimit(byte[] data, FontReadLimits limits, string reason, byte[]? verified = null) {
            var result = Inspect(data, limits);
            AssertProblem(result, FontSectionStatus.NotRead, FontDiagnosticCodes.LimitExceeded);
            Assert.That(result.Diagnostics.Single(d => d.Code == FontDiagnosticCodes.LimitExceeded).LimitReason, Is.EqualTo(reason));
            Assert.That(result.Metadata!.XmlMetadata!.XmlBytes, Is.EqualTo(verified));
        }
        static void AssertProblem(FontInspectionResult result, FontSectionStatus status, string code) {
            Assert.That(result.Status, Is.EqualTo(FontReadStatus.Partial));
            Assert.That(result.Faces[0].FamilyName, Is.EqualTo("Example Sans"));
            Assert.That(result.Metadata!.XmlMetadata!.Status, Is.EqualTo(status));
            Assert.That(result.Metadata.XmlMetadata.Fields, Is.Empty);
            Assert.That(result.Diagnostics.Any(d => d.Code == code && d.FaceIndex == null && d.TableTag == null), Is.True);
        }
    }
}
