using System.Linq;
using NUnit.Framework;
using static Fonts.Metadata.Tests.FontFixtures;
using static Fonts.Metadata.Tests.WebFontFixtures;

namespace Fonts.Metadata.Tests {
    [TestFixture]
    public sealed class FaceDirectoryStatusTests {
        [TestCase("sfnt")]
        [TestCase("ttc")]
        [TestCase("woff")]
        [TestCase("woff2")]
        [TestCase("woff2-collection")]
        [TestCase("eot")]
        public void CompleteDirectoryCanProveAbsenceOfMetadataTables(string format) {
            (string, byte[])[] sfntTable = [("prep", new byte[4])];
            var table = new Table("prep", new byte[4]);
            byte[] data = format switch {
                "sfnt" => Sfnt(sfntTable),
                "ttc" => Collection(sfntTable),
                "woff" => Woff(table),
                "woff2" => Woff2([table]),
                "woff2-collection" => Woff2([table], [[0]]),
                _ => Eot(Sfnt(sfntTable), eudc: Sfnt(sfntTable))
            };
            foreach(bool includeInventory in new[] { false, true }) {
                var metadata = FontMetadataReader.Read(data, new FontReadOptions { IncludeTableInventory = includeInventory });
                Assert.That(metadata.Faces.Count, Is.EqualTo(format == "eot" ? 2 : 1));
                foreach(var face in metadata.Faces) {
                    AssertDirectory(face, FontSectionStatus.Complete, includeInventory, "prep");
                    Assert.That(face.NameTableStatus, Is.EqualTo(FontSectionStatus.Missing));
                    Assert.That(face.Os2TableStatus, Is.EqualTo(FontSectionStatus.Missing));
                }
            }
        }
        [Test]
        public void TableDataFailureDoesNotInvalidateItsDeclaration([Values] bool includeInventory) {
            byte[] data = Sfnt(("name", new byte[1]));
            var result = FontMetadataReader.Inspect(data, new FontReadOptions { IncludeTableInventory = includeInventory });
            var face = result.Faces.Single();
            Assert.That(result.Status, Is.EqualTo(FontReadStatus.Failed));
            Assert.That(face.NameTableStatus, Is.EqualTo(FontSectionStatus.Invalid));
            AssertDirectory(face, FontSectionStatus.Complete, includeInventory, "name");
        }
        [TestCase("sfnt", false)]
        [TestCase("sfnt", true)]
        [TestCase("woff", false)]
        [TestCase("woff", true)]
        public void DuplicateTagsLeaveOnlyUnambiguousDeclarations(string format, bool keepSibling) {
            Table[] tables = keepSibling
                ? [new("name", NameData()), new("prep", [1]), new("prep", [2])]
                : [new("prep", [1]), new("prep", [2])];
            byte[] data = format == "sfnt" ? Sfnt(tables.Select(t => (t.Tag, t.Data)).ToArray()) : Woff(tables);
            foreach(bool includeInventory in new[] { false, true }) {
                var result = FontMetadataReader.Inspect(data, new FontReadOptions { IncludeTableInventory = includeInventory });
                var status = keepSibling ? FontSectionStatus.Partial : FontSectionStatus.Invalid;
                string[] tags = keepSibling ? ["name"] : [];
                AssertDirectory(result.Faces.Single(), status, includeInventory, tags);
            }
        }
        [TestCase("ttc", FontSectionStatus.Invalid)]
        [TestCase("ttc", FontSectionStatus.NotRead)]
        [TestCase("ttc", FontSectionStatus.Unsupported)]
        [TestCase("woff2", FontSectionStatus.Invalid)]
        [TestCase("woff2", FontSectionStatus.NotRead)]
        [TestCase("woff2", FontSectionStatus.Unsupported)]
        public void UnavailableCollectionFaceKeepsItsIndex(string format, FontSectionStatus status) {
            byte[] data;
            if(format == "ttc") {
                data = Collection([("name", NameData()), ("prep", [0])], [("name", NameData("Sibling"))]);
                if(status == FontSectionStatus.Invalid)
                    U32(data, CollectionFacePosition(0), (uint)data.Length);
                if(status == FontSectionStatus.Unsupported)
                    U32(data, ReadOffset(data, CollectionFacePosition(0)), 0x12345678);
            }
            else {
                ushort[] references = status == FontSectionStatus.Invalid ? [2] : [0, 1];
                data = Woff2([new Table("name", NameData("Sibling")), new Table("prep", [0])], [references, [0]]);
                // 48-byte header, two 6-byte table records, collection version, face count and first face's table count.
                const int firstFaceFlavorOffset = 48 + 2 * 6 + 4 + 1 + 1;
                if(status == FontSectionStatus.Unsupported)
                    U32(data, firstFaceFlavorOffset, 0x12345678);
            }
            var limits = new FontReadLimits { MaxTablesPerFace = 1 };
            foreach(bool includeInventory in new[] { false, true }) {
                var result = FontMetadataReader.Inspect(data,
                    new FontReadOptions { IncludeTableInventory = includeInventory, Limits = limits });
                Assert.That(result.Faces.Select(f => (f.Index, f.Source)),
                    Is.EqualTo(new[] { (0, FontFaceSource.Container), (1, FontFaceSource.Container) }));
                AssertDirectory(result.Faces[0], status, includeInventory);
                AssertDirectory(result.Faces[1], FontSectionStatus.Complete, includeInventory, "name");
                Assert.That(result.Faces[1].FamilyName, Is.EqualTo("Sibling"));
            }
        }
        [TestCase(0u, FontSectionStatus.Invalid)]
        [TestCase(0x80000000u, FontSectionStatus.Unsupported)]
        [TestCase(0x10000000u, FontSectionStatus.NotRead)]
        public void UnavailableEotMainPreservesEudcAndHeader(uint flags, FontSectionStatus status) {
            byte[] data = Eot(Sfnt(), flags: flags, eudc: Sfnt(("name", NameData("EUDC"))));
            var limits = new FontReadLimits { MaxRetainedDecodedBytes = 1 };
            foreach(bool includeInventory in new[] { false, true }) {
                var result = FontMetadataReader.Inspect(data,
                    new FontReadOptions { IncludeTableInventory = includeInventory, Limits = limits });
                Assert.That(result.Status, Is.EqualTo(FontReadStatus.Partial));
                Assert.That(result.Metadata!.Eot!.FamilyName, Is.EqualTo("Container Family"));
                Assert.That(result.Metadata.EotHeaderStatus, Is.EqualTo(FontSectionStatus.Complete));
                Assert.That(result.Faces.Select(f => (f.Index, f.Source)),
                    Is.EqualTo(new[] { (0, FontFaceSource.EotMain), (1, FontFaceSource.EotEudc) }));
                AssertDirectory(result.Faces[0], status, includeInventory);
                AssertDirectory(result.Faces[1], FontSectionStatus.Complete, includeInventory, "name");
                Assert.That(result.Faces[1].FamilyName, Is.EqualTo("EUDC"));
            }
        }
        static void AssertDirectory(FontMetadata.Face face, FontSectionStatus status, bool included, params string[] tags) {
            Assert.That(face.DirectoryStatus, Is.EqualTo(status));
            if(included) {
                Assert.That(face.TableInventory, Is.Not.Null);
                Assert.That(face.TableInventory!.Status, Is.EqualTo(status));
                Assert.That(face.TableInventory.Entries.Select(t => t.Tag), Is.EqualTo(tags));
            }
            else
                Assert.That(face.TableInventory, Is.Null);
        }
    }
}
