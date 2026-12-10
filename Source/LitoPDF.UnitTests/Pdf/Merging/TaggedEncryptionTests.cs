#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Text;
using AwesomeAssertions;
using LitoPDF.Drawing;
using LitoPDF.Fluent;
using LitoPDF.Helpers;
using LitoPDF.Infrastructure;
using LitoPDF.Pdf.Objects;
using LitoPDF.Pdf.Reading;
using NUnit.Framework;
using UglyToad.PdfPig;
using static LitoPDF.UnitTests.Pdf.Merging.MergeTestSupport;

namespace LitoPDF.UnitTests.Pdf.Merging
{
    /// <summary>
    /// Encryption of tagged documents (WI-07357 with WI-07356): the structure objects are packed into object streams, which
    /// are encrypted as whole streams while the objects in them are written plain (ISO 32000-1 sections 7.5.7, 7.6.2); the
    /// cross-reference stream and the encryption dictionary are never encrypted. PDF/UA allows encryption (PDF/A does not).
    /// </summary>
    [TestFixture]
    public class TaggedEncryptionTests
    {
        private static DocumentMetadata Metadata(PdfEncryption? encryption) => new()
        {
            Title = "Tagged and encrypted",
            Language = "cs-CZ",
            CreationDate = Date,
            ModifiedDate = Date,
            Accessibility = PdfAccessibility.PdfUA1,
            Encryption = encryption
        };

        private static IDocument Tagged(PdfEncryption? encryption, byte[] png) =>
            Document.Create(document => document.Page(page =>
            {
                page.Size(PageSizes.A5);
                page.Margin(30);
                page.Content().Column(column =>
                {
                    column.Item().Heading(1).Text("Smlouva o dílo").FontSize(16);
                    column.Item().Text("Příliš žluťoučký kůň úpěl ďábelské ódy.");
                    column.Item().Text(text =>
                    {
                        text.Span("Odkaz na ");
                        text.Hyperlink("web", "https://example.com/smlouva");
                    });
                    column.Item().Width(40).AlternativeText("Logo firmy – modrý čtverec").Image(png);
                    column.Item().Hyperlink("https://example.com/podpis").Border(1).Padding(4).Text("Podepsat");
                });
            })).WithMetadata(Metadata(encryption));

        private static PdfEncryption Encryption() => new()
        {
            UserPassword = "user",
            OwnerPassword = "owner",
            Permissions = PdfPermissions.Print | PdfPermissions.ExtractForAccessibility,
            RandomNumberGenerator = new CountingRandom(3)
        };

        [Test]
        public void Tagged_PDF_UA_document_is_encrypted_with_its_structure_readable()
        {
            var png = Png();
            var plain = PdfWriterScope.GenerateWithLitoPdf(Tagged(null, png));
            var encrypted = PdfWriterScope.GenerateWithLitoPdf(Tagged(Encryption(), png));
            PdfWriterScope.Keep("encrypted-tagged-pdfua.password-user", encrypted);

            // the file ends with a cross-reference stream, which is not encrypted: its /ID and /Encrypt are readable in the file
            var text = Encoding.Latin1.GetString(encrypted);
            text.Should().Contain("/Type /XRef").And.Contain("/Type /ObjStm");
            Count(encrypted, "Logo firmy").Should().Be(0, "the object stream holding the structure is encrypted");

            // PdfPig with the user password: the same text and the link texts of the annotations
            using (var original = PdfDocument.Open(plain))
            using (var document = PdfDocument.Open(encrypted, new ParsingOptions { UseLenientParsing = false, Password = "user" }))
            {
                document.IsEncrypted.Should().BeTrue();
                document.GetPage(1).Text.Should().Be(original.GetPage(1).Text);
                document.GetPage(1).GetHyperlinks().Select(x => x.Uri).Should().Equal(original.GetPage(1).GetHyperlinks().Select(x => x.Uri));
                document.GetPage(1).GetAnnotations().Select(x => x.Content).Should().Equal("web", "Podepsat");
                document.Information.Title.Should().Be("Tagged and encrypted");
                document.TryGetBookmarks(out var bookmarks).Should().BeTrue("the outline of the headings is encrypted string by string");
                bookmarks!.Roots.Single().Title.Should().Be("Smlouva o dílo");
            }

            // the own reader: the structure tree, packed and encrypted, comes back with the right strings
            foreach (var password in new[] { "user", "owner" })
            {
                var reader = new PdfFileReader(encrypted, password);
                var tree = Structure(reader);
                tree.Types.Should().Contain(["Document", "H1", "P", "Link", "Figure"]);
                tree.Alt.Should().Equal("Logo firmy – modrý čtverec");
                tree.LinkContents.Should().Equal("web", "Podepsat");

                var extensions = (PdfDictionary)reader.Resolve(reader.Catalog["Extensions"]);
                ((PdfInteger)((PdfDictionary)extensions["ADBE"]!)["ExtensionLevel"]!).Value.Should().Be(3);
                reader.Resolve(reader.Catalog["StructTreeRoot"]).Should().BeOfType<PdfDictionary>();
            }

            // the same structure as in the unencrypted document
            var unencrypted = Structure(new PdfFileReader(plain));
            unencrypted.Alt.Should().Equal("Logo firmy – modrý čtverec");
            unencrypted.LinkContents.Should().Equal("web", "Podepsat");
        }

        [Test]
        public void Readable_metadata_stays_plain_in_a_tagged_encrypted_document()
        {
            var encryption = new PdfEncryption { UserPassword = "user", EncryptMetadata = false, RandomNumberGenerator = new CountingRandom(5) };
            var pdf = PdfWriterScope.GenerateWithLitoPdf(Tagged(encryption, Png()));
            PdfWriterScope.Keep("encrypted-tagged-plain-metadata.password-user", pdf);

            Count(pdf, "<x:xmpmeta").Should().Be(1);
            Count(pdf, "pdfuaid:part").Should().BeGreaterThan(0, "the PDF/UA identification is readable without the password");
            Structure(new PdfFileReader(pdf, "user")).Alt.Should().Equal("Logo firmy – modrý čtverec");
        }

        [Test]
        public void Encrypted_merge_of_tagged_documents_drops_the_tags()
        {
            var png = Png();
            var pdf = Generate(PdfMerge.Create()
                .WithMetadata(Metadata(null))
                .Add(Tagged(null, png))
                .Add(PdfSource.FromBytes(PdfWriterScope.GenerateWithLitoPdf(Tagged(Encryption(), png)), "user"))
                .Encrypt(Encryption()), "encrypted-merge-tagged.password-user");

            using var document = PdfDocument.Open(pdf, new ParsingOptions { UseLenientParsing = false, Password = "user" });
            document.NumberOfPages.Should().Be(2);
            document.GetPage(2).Text.Should().Be(document.GetPage(1).Text);
            document.GetPage(2).GetHyperlinks().Select(x => x.Uri).Should().Contain("https://example.com/podpis");

            var reader = new PdfFileReader(pdf, "owner");
            reader.Catalog["StructTreeRoot"].Should().BeNull("a merge does not keep the logical structure");
        }

        private sealed record StructureSummary(List<string> Types, List<string> Alt, List<string> LinkContents);

        /// <summary>The structure element types in order, the /Alt texts and the /Contents of the annotations linked by OBJR.</summary>
        private static StructureSummary Structure(PdfFileReader reader)
        {
            var summary = new StructureSummary([], [], []);
            var root = (PdfDictionary)reader.Resolve(reader.Catalog["StructTreeRoot"]);
            var visited = new HashSet<int>();
            Walk(root["K"]);
            return summary;

            void Walk(PdfObject? kids)
            {
                if (kids is PdfIndirect reference && !visited.Add(reference.Number))
                    return;

                switch (reader.Resolve(kids))
                {
                    case PdfArray array:
                        foreach (var item in array.Items)
                            Walk(item);
                        break;
                    case PdfDictionary { } element when element["Type"] is PdfName { Value: "OBJR" }:
                        if (reader.Resolve(element["Obj"]) is PdfDictionary annotation && reader.Resolve(annotation["Contents"]) is PdfString contents)
                            summary.LinkContents.Add(Text(contents));
                        break;
                    case PdfDictionary element when element["S"] is PdfName type:
                        summary.Types.Add(type.Value);
                        if (reader.Resolve(element["Alt"]) is PdfString alt)
                            summary.Alt.Add(Text(alt));
                        Walk(element["K"]);
                        break;
                }
            }

            static string Text(PdfString value) => LitoPDF.Pdf.Merging.PdfMergeWriter.DecodeText(value.Bytes);
        }
    }
}
