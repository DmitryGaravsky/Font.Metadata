using System;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using Spdx.Expressions;
using static Fonts.Metadata.Tests.FontFixtures;
using static Fonts.Metadata.Tests.WebFontFixtures;

namespace Fonts.Metadata.Tool.Tests {
    [TestFixture]
    public sealed class LicenseEvidenceCommandTests {
        [Test]
        public async Task JsonPreservesOneXmlSourceAndInvalidDocumentBytes() {
            var temp = Directory.CreateTempSubdirectory("font-evidence-cli-");
            try {
                byte[] xml = """
                    <metadata version="1.0"><license url="https://example.invalid/x"><text xml:lang="en">MIT OR Apache-2.0</text>
                    <text xml:lang="fr">Détails</text></license></metadata>
                    """u8.ToArray();
                var font = Woff(new Table("name", Names(Name.Text(13, "MIT"), Name.Text(14, "https://example.invalid/name"))));
                font = WithXmlBlock(font, Compress(xml, brotli: false), xml.Length, brotli: false);
                File.WriteAllBytes(Path.Combine(temp.FullName, "bad notice"), [0xff]);
                var result = await ToolProcess.Run(
                    ["inspect", "-", "--format", "json", "--license-evidence", "--license-document", "notice", "unknown", "all", "bad notice"],
                    font, temp.FullName);
                Assert.That(result.Code, Is.EqualTo(1));
                Assert.That(result.Error, Is.Empty);
                var entry = result.Json().GetProperty("results")[0];
                Assert.That(entry.GetProperty("status").GetString(), Is.EqualTo("complete"));
                Assert.That(entry.GetProperty("metadata").GetProperty("xmlMetadata").GetProperty("xmlBase64").GetBytesFromBase64(), Is.EqualTo(xml));
                var report = entry.GetProperty("licenseEvidence");
                var names = report.GetProperty("nameSources")[0];
                Assert.That(names.GetProperty("sourceStatus").GetString(), Is.EqualTo("complete"));
                Assert.That(names.GetProperty("records")[1].GetProperty("value").GetString(), Is.EqualTo("https://example.invalid/name"));
                var values = report.GetProperty("xmlSource").GetProperty("values");
                Assert.That(values[0].GetProperty("recognitions").GetArrayLength(), Is.Zero);
                Assert.That(values[1].GetProperty("recognitions")[0].GetProperty("expressionText").GetString(), Is.EqualTo("MIT OR Apache-2.0"));
                Assert.That(values[2].GetProperty("textIndex").GetInt32(), Is.EqualTo(1));
                Assert.That(values[2].GetProperty("language").GetString(), Is.EqualTo("fr"));
                var document = report.GetProperty("documents")[0];
                Assert.That(document.GetProperty("sourceStatus").GetString(), Is.EqualTo("invalidUtf8"));
                Assert.That(document.GetProperty("text").ValueKind, Is.EqualTo(JsonValueKind.Null));
                Assert.That(document.GetProperty("undecodedBase64").GetBytesFromBase64(), Is.EqualTo(new byte[] { 0xff }));
                Assert.That(report.GetProperty("conflicts").GetArrayLength(), Is.Zero);
            }
            finally { temp.Delete(recursive: true); }
        }
        [Test]
        public async Task AggregateByteLimitStillAdmitsAnEmptyDocument() {
            var temp = Directory.CreateTempSubdirectory("font-evidence-limit-");
            try {
                string exact = Path.Combine(temp.FullName, "exact");
                string large = Path.Combine(temp.FullName, "large");
                string empty = Path.Combine(temp.FullName, "empty");
                File.WriteAllBytes(exact, "four"u8.ToArray());
                File.WriteAllBytes(large, "more"u8.ToArray());
                File.WriteAllBytes(empty, []);
                var binding = new FontLicenseDocumentBinding(FontLicenseScope.Unknown);
                var options = new FontLicenseReportOptions { MaxDocumentBytes = 8, MaxTotalDocumentBytes = 4 };
                var inputs = await LicenseDocumentArgument.AcquireAsync([
                    new(exact, FontLicenseDocumentKind.License, binding),
                    new(large, FontLicenseDocumentKind.License, binding),
                    new(empty, FontLicenseDocumentKind.Notice, binding)
                ], options, CancellationToken.None);
                var inspection = FontMetadataReader.Inspect(Sfnt(("name", Names(Name.Text(13, "MIT")))));
                var report = FontLicenseReportAnalyzer.Analyze(inspection, SpdxLicenseRegistry.Default, inputs, options);
                Assert.That(report.Documents[0].Text, Is.EqualTo("four"));
                Assert.That(report.Documents[1].Status, Is.EqualTo(FontLicenseDocumentSourceStatus.LimitExceeded));
                Assert.That(report.Documents[1].Diagnostics[0].Message, Does.Contain("aggregate"));
                Assert.That(report.Documents[2].Status, Is.EqualTo(FontLicenseDocumentSourceStatus.Complete));
                Assert.That(report.Documents[2].Text, Is.Empty);
            }
            finally { temp.Delete(recursive: true); }
        }
        [Test]
        public async Task DocumentArgumentsRequireAnExplicitJsonReportForOneFont() {
            string[][] cases = [
                ["inspect", "one.ttf", "--license-evidence"],
                ["inspect", "one.ttf", "--license-document", "notice", "unknown", "all", "NOTICE", "--format", "json"],
                ["inspect", "one.ttf", "two.ttf", "--license-document", "notice", "unknown", "all", "NOTICE", "--license-evidence", "--format", "json"],
                ["inspect", "one.ttf", "--license-document", "license", "face:container:1", "2147483647:1", "LICENSE", "--license-evidence", "--format", "json"]
            ];
            foreach(var args in cases) {
                var result = await ToolProcess.Run(args);
                Assert.That(result.Code, Is.EqualTo(2));
                Assert.That(result.Output, Is.Empty);
                Assert.That(result.Error, Does.Contain("CLI_INVALID_ARGUMENTS"));
            }
        }
    }
}
