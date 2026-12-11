#nullable enable
using System;
using System.Linq;
using AwesomeAssertions;
using LitoPDF.Drawing;
using LitoPDF.Drawing.Exceptions;
using LitoPDF.Fluent;
using LitoPDF.Helpers;
using LitoPDF.Infrastructure;
using LitoPDF.Pdf.Objects;
using LitoPDF.Pdf.Reading;
using NUnit.Framework;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Exceptions;
using static LitoPDF.UnitTests.Pdf.Merging.MergeTestSupport;

namespace LitoPDF.UnitTests.Pdf.Merging
{
    /// <summary>
    /// AES-256 encryption (standard security handler revision 6) of the own writer and of merges (WI-07357). The files are
    /// kept as <c>litopdf-writer/encrypted-*.pdf</c>; <c>scripts/validate-pdfs.ps1</c> opens them with qpdf and the user
    /// password named in the file name (<c>&lt;name&gt;.password-user.pdf</c>).
    /// </summary>
    [TestFixture]
    public class EncryptionTests
    {
        private static DocumentMetadata Encrypted(PdfEncryption encryption, string title = "Encrypted")
        {
            var metadata = Metadata(title);
            metadata.Encryption = encryption;
            return metadata;
        }

        private static IDocument Sample(DocumentMetadata metadata) =>
            Document.Create(document => document.Page(page =>
            {
                page.Size(PageSizes.A5);
                page.Margin(30);
                page.Content().Column(column =>
                {
                    column.Item().Text("Encrypted text Příliš žluťoučký kůň").FontSize(14);
                    column.Item().Width(50).Image(Png());
                    column.Item().Hyperlink("https://example.com/secret").Text("link");
                    column.Item().Heading(1).Text("Heading");
                });
            })).WithMetadata(metadata);

        [Test]
        public void Encrypted_document_opens_with_the_user_or_the_owner_password_only()
        {
            var pdf = PdfWriterScope.GenerateWithLitoPdf(Sample(Encrypted(new PdfEncryption
            {
                UserPassword = "user",
                OwnerPassword = "owner",
                Permissions = PdfPermissions.Print | PdfPermissions.CopyContent
            })));
            PdfWriterScope.Keep("encrypted-user.password-user", pdf);
            PdfFileChecks.CheckCrossReferenceTable(pdf);

            foreach (var password in new[] { "user", "owner" })
            {
                using var document = PdfDocument.Open(pdf, new ParsingOptions { UseLenientParsing = false, Password = password });
                document.IsEncrypted.Should().BeTrue();
                document.GetPage(1).Text.Should().StartWith("Encrypted text Příliš žluťoučký kůň");
                document.GetPage(1).GetHyperlinks().Select(x => x.Uri).Should().Contain("https://example.com/secret");
                document.Information.Title.Should().Be("Encrypted");
                document.TryGetBookmarks(out var bookmarks).Should().BeTrue();
                bookmarks!.Roots.Single().Title.Should().Be("Heading");
            }

            FluentActions.Invoking(() => PdfDocument.Open(pdf)).Should().Throw<PdfDocumentEncryptedException>();
            FluentActions.Invoking(() => new PdfFileReader(pdf, "wrong")).Should().Throw<PdfReadException>();

            // nothing of the content is readable in the file
            Count(pdf, "LitoPDF").Should().Be(0, "the producer string is encrypted");
            Count(pdf, "xmpmeta").Should().Be(0, "the metadata stream is encrypted");
            Count(pdf, "example.com").Should().Be(0);
        }

        [Test]
        public void Encryption_dictionary_is_revision_6_with_the_permission_bits()
        {
            var pdf = PdfWriterScope.GenerateWithLitoPdf(Sample(Encrypted(new PdfEncryption
            {
                OwnerPassword = "owner",
                Permissions = PdfPermissions.Print | PdfPermissions.CopyContent | PdfPermissions.ExtractForAccessibility
            })));

            var reader = new PdfFileReader(pdf);
            var encrypt = (PdfDictionary)reader.Resolve(reader.Trailer["Encrypt"]);
            ((PdfName)encrypt["Filter"]!).Value.Should().Be("Standard");
            ((PdfInteger)encrypt["V"]!).Value.Should().Be(5);
            ((PdfInteger)encrypt["R"]!).Value.Should().Be(6);
            ((PdfName)encrypt["StmF"]!).Value.Should().Be("StdCF");
            ((PdfName)((PdfDictionary)((PdfDictionary)encrypt["CF"]!)["StdCF"]!)["CFM"]!).Value.Should().Be("AESV3");
            ((PdfString)encrypt["U"]!).Bytes.Should().HaveCount(48);
            ((PdfString)encrypt["O"]!).Bytes.Should().HaveCount(48);
            ((PdfString)encrypt["UE"]!).Bytes.Should().HaveCount(32);
            ((PdfString)encrypt["OE"]!).Bytes.Should().HaveCount(32);
            ((PdfString)encrypt["Perms"]!).Bytes.Should().HaveCount(16);

            // bits 3, 5 and 10 plus the reserved ones (7–8, 13–32)
            ((PdfInteger)encrypt["P"]!).Value.Should().Be(unchecked((int)0xFFFFF2D4));

            var ids = (PdfArray)reader.Trailer["ID"]!;
            ids.Count.Should().Be(2);
            ((PdfString)ids.Items[0]).Bytes.Should().HaveCount(16);

            var extension = (PdfDictionary)((PdfDictionary)reader.Catalog["Extensions"]!)["ADBE"]!;
            ((PdfInteger)extension["ExtensionLevel"]!).Value.Should().Be(3);

            // opened with the empty user password, PdfPig reports the same permissions
            using var document = PdfDocument.Open(pdf, new ParsingOptions { UseLenientParsing = false });
            document.GetPage(1).Text.Should().StartWith("Encrypted text");
            PdfWriterScope.Keep("encrypted-permissions", pdf);
        }

        [TestCase(PdfPermissions.None, unchecked((int)0xFFFFF0C0))]
        [TestCase(PdfPermissions.All, -4)]
        [TestCase(PdfPermissions.Print | PdfPermissions.PrintHighQuality, unchecked((int)0xFFFFF8C4))]
        [TestCase(PdfPermissions.FillForms | PdfPermissions.Annotate | PdfPermissions.Assemble | PdfPermissions.Modify, unchecked((int)0xFFFFF5E8))]
        public void Permission_value_sets_the_bits_of_table_22(PdfPermissions permissions, int expected)
        {
            new PdfEncryption { Permissions = permissions }.PermissionValue.Should().Be(expected);
        }

        [Test]
        public void Metadata_stays_readable_when_asked()
        {
            // a document without PDF/A gets an XMP packet only for properties of its own
            var metadata = Encrypted(new PdfEncryption { UserPassword = "user", EncryptMetadata = false });
            metadata.XmpProperties.Add(new XmpProperty("https://example.com/ns/", "ex", "Kind", "test"));
            var pdf = PdfWriterScope.GenerateWithLitoPdf(Sample(metadata));
            PdfWriterScope.Keep("encrypted-plain-metadata.password-user", pdf);

            Count(pdf, "<x:xmpmeta").Should().Be(1, "the XMP packet is not encrypted");
            Count(pdf, "/EncryptMetadata false").Should().Be(1);

            using var document = PdfDocument.Open(pdf, new ParsingOptions { UseLenientParsing = false, Password = "user" });
            document.GetPage(1).Text.Should().StartWith("Encrypted text");
            new PdfFileReader(pdf, "user").Pages.Should().HaveCount(1);
        }

        [Test]
        public void Injected_random_numbers_give_byte_identical_output()
        {
            byte[] Generate(byte seed) => PdfWriterScope.GenerateWithLitoPdf(Sample(Encrypted(new PdfEncryption
            {
                UserPassword = "user",
                OwnerPassword = "owner",
                RandomNumberGenerator = new CountingRandom(seed)
            })));

            Generate(1).Should().Equal(Generate(1));
            Generate(1).Should().NotEqual(Generate(2));

            var secure = new PdfEncryption { UserPassword = "user" };
            PdfWriterScope.GenerateWithLitoPdf(Sample(Encrypted(secure))).Should()
                .NotEqual(PdfWriterScope.GenerateWithLitoPdf(Sample(Encrypted(secure))), "the default generator is random");
        }

        [Test]
        public void PDF_A_and_encryption_are_refused()
        {
            var metadata = Encrypted(new PdfEncryption { UserPassword = "user" });
            metadata.PdfConformance = PdfConformance.PdfA3b;

            FluentActions.Invoking(() => PdfWriterScope.GenerateWithLitoPdf(Sample(metadata)))
                .Should().Throw<InvalidOperationException>().WithMessage("*PDF/A forbids encryption*");
        }

        [Test]
        public void Skia_writer_refuses_encryption()
        {
            using var _ = PdfWriterScope.Use(PdfWriter.Skia);
            FluentActions.Invoking(() => Sample(Encrypted(new PdfEncryption())).GeneratePdf())
                .Should().Throw<NotSupportedException>();
        }

        [Test]
        public void Merge_output_is_encrypted_and_its_parts_are_not()
        {
            var part = Sample(Encrypted(new PdfEncryption { UserPassword = "part" }, "Part"));

            var pdf = Generate(PdfMerge.Create()
                .WithMetadata(Metadata("Merged"))
                .Add(part)
                .Add(PdfSource.FromBytes(Fixture("base-objstm-aes256.pdf")))
                .Encrypt(new PdfEncryption { UserPassword = "user", OwnerPassword = "owner", RandomNumberGenerator = new CountingRandom(7) }),
                "encrypted-merge.password-user");

            using var document = PdfDocument.Open(pdf, new ParsingOptions { UseLenientParsing = false, Password = "user" });
            document.NumberOfPages.Should().Be(3);
            document.GetPage(1).Text.Should().StartWith("Encrypted text");
            document.GetPage(2).GetHyperlinks().Select(x => x.Uri).Should().Contain("https://example.com");
            document.Information.Title.Should().Be("Merged");

            // our own reader reads it back too, with either password
            new PdfFileReader(pdf, "owner").Pages.Should().HaveCount(3);
        }
    }
}
