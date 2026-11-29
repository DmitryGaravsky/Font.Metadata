using System;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using NUnit.Framework;
using Spdx.Expressions;
using static Fonts.Metadata.Tests.FontFixtures;
using static Fonts.Metadata.Tests.WebFontFixtures;

namespace Fonts.Metadata.Spdx.Tests {
    [TestFixture]
    public sealed class LicenseReportTests {
        static readonly FontLicenseScope firstFace = FontLicenseScope.ForFace(FontFaceSource.Container, 0);
        [Test]
        public void RawNamesAndXmlRoundTripToSingleCollectionSource() {
            const string unknownUrl = "https://example.invalid/terms";
            byte[] xml = """
                <metadata version="1.0"><uniqueid id="publisher"/><license id="org.sil.ofl.1.1" url="https://example.invalid/terms">
                <text>MIT OR Apache-2.0</text><text xml:lang="fr">Conditions &amp; détails</text><text lang="fr">Autres conditions</text>
                </license><license id="custom.publisher"/></metadata>
                """u8.ToArray();
            var inspection = InspectCollection(xml);
            var shared = new FontLicenseDocumentInput("archive/LICENSE", FontLicenseDocumentKind.License,
                "SPDX-License-Identifier: BSD-3-Clause"u8.ToArray(), new FontLicenseDocumentBinding(FontLicenseScope.Container));
            var report = FontLicenseReportAnalyzer.Analyze(inspection, SpdxLicenseRegistry.Default, [shared]);
            Assert.That(report.Inspection, Is.SameAs(inspection));
            Assert.That(report.IsSourceComplete && report.IsAnalysisComplete, Is.True);
            Assert.That(report.NameSources.Select(source => source.Face.Index), Is.EqualTo(new[] { 0, 1 }));
            Assert.That(report.NameSources[0].Records.Select(record => record.NameId), Is.EqualTo(new[] { 13, 14 }));
            Assert.That(report.NameSources[0].Records[1], Is.SameAs(inspection.Faces[0].NameRecords[2]));
            Assert.That(report.NameSources[0].Records[1].Value, Is.EqualTo(unknownUrl));
            Assert.That(report.NameSources[0].SpdxAnalysis.Declarations.Single().ExpressionText, Is.EqualTo("MIT"));
            var source = report.XmlSource!;
            Assert.That(source.Metadata, Is.SameAs(inspection.Metadata!.XmlMetadata));
            Assert.That(source.Metadata.XmlBytes, Is.EqualTo(xml));
            Assert.That(source.Values.Select(value => (value.FieldIndex, value.Kind, value.TextIndex)),
                Is.EqualTo(new (int, FontLicenseXmlValueKind, int?)[] {
                    (1, FontLicenseXmlValueKind.Id, null), (1, FontLicenseXmlValueKind.Url, null),
                    (1, FontLicenseXmlValueKind.Text, 0), (1, FontLicenseXmlValueKind.Text, 1), (1, FontLicenseXmlValueKind.Text, 2),
                    (2, FontLicenseXmlValueKind.Id, null)
                }));
            Assert.That(source.Values[0].Value, Is.EqualTo("org.sil.ofl.1.1"));
            Assert.That(source.Values[0].Recognitions.Single().Identifier, Is.EqualTo("OFL-1.1"));
            Assert.That(source.Values[1].Value, Is.EqualTo(unknownUrl));
            Assert.That(source.Values[1].Recognitions, Is.Empty);
            Assert.That(source.Values[2].Recognitions.Single().ParseResult!.Expression!.Root, Is.TypeOf<SpdxOrExpression>());
            Assert.That(source.Values[3].Value, Is.EqualTo("Conditions & détails"));
            Assert.That(source.Values.Skip(2).Select(value => value.Language), Is.EqualTo(new[] { null, "fr", "fr", null }));
            Assert.That(source.Values[5].Value, Is.EqualTo("custom.publisher"));
            Assert.That(source.Values[5].Recognitions, Is.Empty);
            // The shared document only compares with the shared XML on this two-face collection.
            var crossSource = report.Conflicts.Where(conflict => conflict.Second.Kind == FontLicenseEvidenceKind.Document);
            Assert.That(crossSource.Count(), Is.EqualTo(2));
            Assert.That(crossSource.Select(conflict => conflict.First.Kind), Is.All.EqualTo(FontLicenseEvidenceKind.Xml));
        }
        [TestCase(true)]
        [TestCase(false)]
        public void ExplicitLinesInSameDocumentCompareOnlyWhenTheirBindingsAgree(bool sameFace) {
            const string intro = "\uFEFF🎵 component notices\r\n";
            const string firstLine = "SPDX-License-Identifier: MIT OR Apache-2.0";
            const string secondLine = "SPDX-License-Identifier: BSD-3-Clause";
            const string trailing = "\r\nSPDX-License-Identifier: MPL-2.0\r\n";
            const string text = intro + firstLine + "\r\n" + secondLine + trailing;
            byte[] bytes = Encoding.UTF8.GetBytes(text);
            var document = new FontLicenseDocumentInput("archive.jar!/META-INF/LICENSE", FontLicenseDocumentKind.License, bytes,
                new FontLicenseDocumentBinding(firstFace, new FontLicenseTextRange(intro.Length, firstLine.Length), "Upstream section A"),
                new FontLicenseDocumentBinding(sameFace ? firstFace : FontLicenseScope.ForFace(FontFaceSource.Container, 1),
                    new FontLicenseTextRange(intro.Length + firstLine.Length + 2, secondLine.Length)));
            var font = Woff2([new Table("name", Names(Name.Text(1, "One"))), new Table("name", Names(Name.Text(1, "Two")))], [[0], [1]]);
            var report = FontLicenseReportAnalyzer.Analyze(FontMetadataReader.Inspect(font), SpdxLicenseRegistry.Default, [document]);
            var source = report.Documents.Single();
            Assert.That(source.Identity, Is.EqualTo(document.Identity));
            Assert.That(source.Sha256, Is.EqualTo(Convert.ToHexStringLower(SHA256.HashData(bytes))));
            Assert.That(source.Text, Is.EqualTo(text));
            Assert.That(source.Bindings[0].Basis, Is.EqualTo("Upstream section A"));
            Assert.That(source.Evidence[0].Evidence.ParseResult!.Expression!.Root, Is.TypeOf<SpdxOrExpression>());
            Assert.That(source.Evidence[0].BindingIndexes, Is.EqualTo(new[] { 0 }));
            Assert.That(source.Evidence[1].BindingIndexes, Is.EqualTo(new[] { 1 }));
            Assert.That(source.Evidence[2].BindingIndexes, Is.Empty);
            foreach(var fragment in source.Evidence) {
                var evidence = fragment.Evidence;
                Assert.That(text.Substring(evidence.SourceStart, evidence.SourceLength), Is.EqualTo(evidence.SourceText));
                Assert.That(text.Substring(evidence.ExpressionStart!.Value, evidence.ExpressionLength!.Value), Is.EqualTo(evidence.ExpressionText));
            }
            Assert.That(report.Conflicts.Count, Is.EqualTo(sameFace ? 1 : 0));
            if(sameFace) {
                var conflict = report.Conflicts.Single();
                Assert.That(conflict.First.BindingIndex, Is.Zero);
                Assert.That(conflict.Second.BindingIndex, Is.EqualTo(1));
                Assert.That(conflict.First.SourceIndex, Is.EqualTo(conflict.Second.SourceIndex));
            }
        }
        [Test]
        public void ChoicesOverlapAndCompositeHeadingsRemainIndependent() {
            var font = Sfnt(("name", Names(Name.Text(13, "MIT OR Apache-2.0"))));
            var inspection = FontMetadataReader.Inspect(font);
            var container = new FontLicenseDocumentBinding(FontLicenseScope.Container);
            var compatible = new FontLicenseDocumentInput("with-overlap", FontLicenseDocumentKind.License,
                "SPDX-License-Identifier: Apache-2.0"u8.ToArray(), container);
            var unknown = new FontLicenseDocumentInput("nearby", FontLicenseDocumentKind.License,
                "SPDX-License-Identifier: BSD-3-Clause"u8.ToArray());
            var report = FontLicenseReportAnalyzer.Analyze(inspection, SpdxLicenseRegistry.Default, [compatible, unknown]);
            Assert.That(report.Conflicts, Is.Empty);
            var composite = new FontLicenseDocumentInput("multi-component", FontLicenseDocumentKind.License,
                "Apache License, Version 2.0\n\nSIL OPEN FONT LICENSE Version 1.1\n"u8.ToArray(), container);
            var noNames = FontMetadataReader.Inspect(Sfnt(("name", Names(Name.Text(1, "Example")))));
            report = FontLicenseReportAnalyzer.Analyze(noNames, SpdxLicenseRegistry.Default, [composite]);
            Assert.That(report.Documents.Single().Evidence.Select(fragment => fragment.Evidence.Identifier),
                Is.EqualTo(new[] { "Apache-2.0", "OFL-1.1" }));
            Assert.That(report.Conflicts, Is.Empty);
        }
        [Test]
        public void InvalidXmlPreservesBytesAndIndependentFaces() {
            byte[] broken = "<metadata version='1.0'><license id='MIT'>"u8.ToArray();
            var inspection = InspectCollection(broken);
            var report = FontLicenseReportAnalyzer.Analyze(inspection, SpdxLicenseRegistry.Default);
            Assert.That(report.IsSourceComplete, Is.False);
            Assert.That(report.IsAnalysisComplete, Is.True);
            Assert.That(report.NameSources, Has.Count.EqualTo(2));
            Assert.That(report.XmlSource!.Metadata.Status, Is.EqualTo(FontSectionStatus.Invalid));
            Assert.That(report.XmlSource.Metadata.XmlBytes, Is.EqualTo(broken));
            Assert.That(report.XmlSource.Values, Is.Empty);
            Assert.That(report.Inspection.Diagnostics.Select(diagnostic => diagnostic.Code), Does.Contain(FontDiagnosticCodes.InvalidXmlMetadata));
        }
        [Test]
        public void MultipleDocumentLimitsAreInclusiveAndPreserveLaterInputs() {
            var inspection = FontMetadataReader.Inspect(Sfnt(("name", Names(Name.Text(1, "Example")))));
            var report = FontLicenseReportAnalyzer.Analyze(inspection, SpdxLicenseRegistry.Default, [
                new("large", FontLicenseDocumentKind.License, new byte[5]),
                new("exact", FontLicenseDocumentKind.Notice, "four"u8.ToArray()),
                new("aggregate", FontLicenseDocumentKind.Notice, "no"u8.ToArray()),
                new("invalid", FontLicenseDocumentKind.Notice, new byte[] { 0xff }),
                new("count", FontLicenseDocumentKind.Notice, ReadOnlyMemory<byte>.Empty)
            ], new FontLicenseReportOptions { MaxDocuments = 4, MaxDocumentBytes = 4, MaxTotalDocumentBytes = 5 });
            Assert.That(report.IsSourceComplete || report.IsAnalysisComplete, Is.False);
            Assert.That(report.Diagnostics.Single().Code, Is.EqualTo("FLR_DOCUMENT_COUNT_LIMIT"));
            Assert.That(report.Documents.Select(source => source.Status), Is.EqualTo(new[] {
                FontLicenseDocumentSourceStatus.LimitExceeded, FontLicenseDocumentSourceStatus.Complete,
                FontLicenseDocumentSourceStatus.LimitExceeded, FontLicenseDocumentSourceStatus.InvalidUtf8
            }));
            Assert.That(report.Documents[0].Diagnostics.Single().Code, Is.EqualTo("FLR_DOCUMENT_BYTE_LIMIT"));
            Assert.That(report.Documents[1].Text, Is.EqualTo("four"));
            Assert.That(report.Documents[1].Evidence, Is.Empty);
            Assert.That(report.Documents[2].Diagnostics.Single().Code, Is.EqualTo("FLR_TOTAL_DOCUMENT_BYTE_LIMIT"));
            Assert.That(report.Documents[3].UndecodedBytes, Is.EqualTo(new byte[] { 0xff }));
            Assert.That(report.Documents[3].Sha256, Is.EqualTo(Convert.ToHexStringLower(SHA256.HashData(new byte[] { 0xff }))));
        }
        [Test]
        public void InvalidAndPartiallyOverlappingRangesDoNotClaimFragments() {
            byte[] bytes = "SPDX-License-Identifier: MIT"u8.ToArray();
            var binding = new FontLicenseDocumentBinding(firstFace, new FontLicenseTextRange(1, bytes.Length - 1));
            var invalid = new FontLicenseDocumentBinding(firstFace, new FontLicenseTextRange(0, bytes.Length + 1));
            var input = new FontLicenseDocumentInput("LICENSE", FontLicenseDocumentKind.License, bytes, binding, invalid);
            var inspection = FontMetadataReader.Inspect(Sfnt(("name", Names(Name.Text(13, "BSD-3-Clause")))));
            var report = FontLicenseReportAnalyzer.Analyze(inspection, SpdxLicenseRegistry.Default, [input]);
            Assert.That(report.IsSourceComplete, Is.True);
            Assert.That(report.IsAnalysisComplete, Is.False);
            Assert.That(report.Documents.Single().Evidence.Single().BindingIndexes, Is.Empty);
            Assert.That(report.Documents.Single().Diagnostics.Single().BindingIndex, Is.EqualTo(1));
            Assert.That(report.Conflicts, Is.Empty);
            Assert.Throws<OperationCanceledException>(() => FontLicenseReportAnalyzer.Analyze(inspection,
                SpdxLicenseRegistry.Default, [input], cancellationToken: new CancellationToken(canceled: true)));
        }
        static FontInspectionResult InspectCollection(byte[] xml) {
            var font = Woff2([
                new Table("name", Names(Name.Text(1, "One"), Name.Text(13, "MIT"), Name.Text(14, "https://example.invalid/terms"))),
                new Table("name", Names(Name.Text(1, "Two"), Name.Text(13, "Apache-2.0")))
            ], [[0], [1]]);
            return FontMetadataReader.Inspect(WithXmlBlock(font, Compress(xml, brotli: true), xml.Length, brotli: true));
        }
    }
}
