#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using AwesomeAssertions;
using LitoPDF.Drawing;
using LitoPDF.Drawing.Exceptions;
using LitoPDF.Fluent;
using LitoPDF.Infrastructure;
using NUnit.Framework;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Actions;
using UglyToad.PdfPig.Outline;
using static LitoPDF.UnitTests.Pdf.Merging.MergeTestSupport;

namespace LitoPDF.UnitTests.Pdf.Merging
{
    /// <summary>
    /// Merging of LitoPDF documents and existing PDFs (WI-07357), read back with PdfPig as an independent reader. The outputs
    /// are kept in <c>litopdf-writer/merge-*.pdf</c> for <c>scripts/validate-pdfs.ps1 -PdfDir</c> (qpdf, pdfcpu).
    /// </summary>
    [TestFixture]
    public class MergeTests
    {
        private static PdfDocument Open(byte[] pdf, string? password = null) =>
            PdfDocument.Open(pdf, password == null ? new ParsingOptions { UseLenientParsing = false } : new ParsingOptions { UseLenientParsing = false, Password = password });

        [Test]
        public void Merges_LitoPdf_and_Skia_documents_with_their_pages_text_and_links()
        {
            var image = Png();
            byte[] skia;
            using (PdfWriterScope.Use(PdfWriter.Skia))
                skia = RichDocument("skia", image).GeneratePdf();

            var pdf = Generate(PdfMerge.Create()
                .WithMetadata(Metadata("Merged"))
                .Add(RichDocument("lito", image))
                .Add(PdfSource.FromBytes(skia)), "merge-lito-skia");

            using var document = Open(pdf);
            document.NumberOfPages.Should().Be(4);
            document.GetPage(1).Text.Should().StartWith("lito chapter");
            document.GetPage(2).Text.Should().Be("lito section");
            document.GetPage(3).Text.Should().StartWith("skia chapter");
            document.GetPage(4).Text.Should().Be("skia section");
            document.Information.Title.Should().Be("Merged");

            foreach (var (page, title, target) in new[] { (1, "lito", 2), (3, "skia", 4) })
            {
                var current = document.GetPage(page);
                current.Width.Should().BeApproximately(595.4, 0.5);
                current.GetHyperlinks().Select(x => x.Uri).Should().Contain("https://example.com/" + title);
                current.GetAnnotations().Select(x => x.Action).OfType<GoToAction>().Single().Destination.PageNumber.Should().Be(target,
                    "the internal link of each part points to the copy of its own page");
            }
        }

        private static IEnumerable<TestCaseData> QpdfFixtures()
        {
            yield return new TestCaseData("base.pdf", null).SetName("Source written by LitoPDF");
            yield return new TestCaseData("base-objstm.pdf", null).SetName("Source with object streams and a cross-reference stream");
            yield return new TestCaseData("base-linearized.pdf", null).SetName("Linearized source");
            yield return new TestCaseData("base-rc4-128.pdf", null).SetName("Source with RC4-128 and the empty user password");
            yield return new TestCaseData("base-aes128.pdf", null).SetName("Source with AES-128 and the empty user password");
            yield return new TestCaseData("base-aes256.pdf", null).SetName("Source with AES-256 and the empty user password");
            yield return new TestCaseData("base-objstm-aes256.pdf", null).SetName("Source with AES-256 and object streams");
            yield return new TestCaseData("base-aes256-user.pdf", "user").SetName("Source with AES-256 opened with the user password");
            yield return new TestCaseData("base-aes256-user.pdf", "owner").SetName("Source with AES-256 opened with the owner password");
            yield return new TestCaseData("base-rc4-128-user.pdf", "user").SetName("Source with RC4-128 opened with the user password");
            yield return new TestCaseData("base-rc4-128-user.pdf", "owner").SetName("Source with RC4-128 opened with the owner password");
        }

        [TestCaseSource(nameof(QpdfFixtures))]
        public void Imports_pages_of_sources_transformed_by_qpdf(string fixture, string? password)
        {
            var pdf = Generate(PdfMerge.Create().WithMetadata(Metadata()).Add(PdfSource.FromBytes(Fixture(fixture), password)),
                "merge-" + fixture.Replace(".pdf", "") + (password == null ? "" : "-" + password));

            using var document = Open(pdf);
            document.IsEncrypted.Should().BeFalse();
            document.NumberOfPages.Should().Be(2);
            document.GetPage(1).Text.Should().StartWith("Hello merge Příliš žluťoučký kůň");
            document.GetPage(2).Text.Should().Be("Section two");
            document.GetPage(1).GetHyperlinks().Select(x => x.Uri).Should().Contain("https://example.com",
                "the URI string is decrypted correctly, also from object streams");
            document.GetPage(1).GetAnnotations().Select(x => x.Action).OfType<GoToAction>().Single().Destination.PageNumber.Should().Be(2);
        }

        [Test]
        public void A_source_with_a_user_password_needs_it()
        {
            var merge = PdfMerge.Create().Add(PdfSource.FromBytes(Fixture("base-aes256-user.pdf")));
            merge.Invoking(x => x.GeneratePdf()).Should().Throw<PdfReadException>().WithMessage("*needs a password*");

            var wrong = PdfMerge.Create().Add(PdfSource.FromBytes(Fixture("base-rc4-128-user.pdf"), "wrong"));
            wrong.Invoking(x => x.GeneratePdf()).Should().Throw<PdfReadException>().WithMessage("*neither its user nor its owner password*");
        }

        [Test]
        public void Imports_PDF_A_from_LibreOffice_with_links_and_outline()
        {
            var pdf = Generate(PdfMerge.Create()
                .WithMetadata(Metadata())
                .Add(PdfSource.FromBytes(Fixture("libreoffice-writer-pdfa2b.pdf")), bookmark: "Contract")
                .Add(PdfSource.FromBytes(Fixture("libreoffice-calc-pdfa2b.pdf")), bookmark: "Table"), "merge-libreoffice");

            using var document = Open(pdf);
            document.NumberOfPages.Should().Be(2);
            document.GetPage(1).Text.Should().Contain("Smlouva o dílo").And.Contain("Příliš žluťoučký kůň");
            document.GetPage(1).GetHyperlinks().Select(x => x.Uri).Should().Contain("https://example.org/contract");
            document.GetPage(2).Text.Should().Contain("Alpha10Beta20");
            document.GetPage(1).Width.Should().BeApproximately(595.3, 0.1);

            document.TryGetBookmarks(out var bookmarks).Should().BeTrue();
            bookmarks!.Roots.Select(x => x.Title).Should().Equal("Contract", "Table");
            bookmarks.Roots[0].Children.Select(x => x.Title).Should().Contain("Článek 2", "the source outline is kept under the part's bookmark");
            ((DocumentBookmarkNode)bookmarks.Roots[1]).PageNumber.Should().Be(2);
        }

        [Test]
        public void Writes_identical_fonts_and_images_once()
        {
            var image = Png();
            var single = RichDocument("same", image).GeneratePdf();
            var pdf = Generate(PdfMerge.Create().WithMetadata(Metadata())
                .Add(RichDocument("same", image))
                .Add(RichDocument("same", image))
                .Add(PdfSource.FromBytes(single)), "merge-dedup");

            using (var document = Open(pdf))
                document.NumberOfPages.Should().Be(6);

            Count(pdf, "/FontFile2").Should().Be(1, "the same font subset of three documents is embedded once");
            Count(pdf, "/Subtype /Image").Should().Be(1, "the same image is embedded once");
            pdf.Length.Should().BeLessThan(single.Length * 2, "only page objects and contents are repeated");
        }

        [Test]
        public void Takes_selected_pages_in_the_given_order()
        {
            var source = TextDocument("pages", "One", "Two", "Three", "Four").GeneratePdf();

            byte[] Merge(PageSelection pages) => Generate(PdfMerge.Create().WithMetadata(Metadata()).Add(PdfSource.FromBytes(source), pages));

            string[] Texts(byte[] pdf)
            {
                using var document = Open(pdf);
                return document.GetPages().Select(x => x.Text).ToArray();
            }

            Texts(Merge(PageSelection.Pages(3, 1, 3))).Should().Equal("Three", "One", "Three");
            Texts(Merge(PageSelection.Range(2, 3))).Should().Equal("Two", "Three");
            Texts(Merge(PageSelection.From(3))).Should().Equal("Three", "Four");
            Texts(Merge(PageSelection.Parse("4, 1-2"))).Should().Equal("Four", "One", "Two");

            PdfMerge.Create().Add(PdfSource.FromBytes(source), PageSelection.Range(3, 5))
                .Invoking(x => x.GeneratePdf()).Should().Throw<ArgumentException>().WithMessage("*has 4 page(s)*page 5*");
            FluentActions.Invoking(() => PageSelection.Parse("2-1")).Should().Throw<FormatException>();
            FluentActions.Invoking(() => PageSelection.Parse("x")).Should().Throw<FormatException>();
        }

        [Test]
        public void Keeps_inherited_media_box_rotation_and_resources()
        {
            var pdf = Generate(PdfMerge.Create().WithMetadata(Metadata()).Add(PdfSource.FromBytes(HandMadePdf.InheritedAttributes())), "merge-inherited");

            using var document = Open(pdf);
            var first = document.GetPage(1);
            first.Rotation.Value.Should().Be(90);
            first.MediaBox.Bounds.Width.Should().Be(400);
            first.MediaBox.Bounds.Height.Should().Be(300);
            first.Text.Replace("\n", "").Should().Be("Inherited rotation", "both content streams of the page are kept in order");

            var second = document.GetPage(2);
            second.Rotation.Value.Should().Be(0);
            second.MediaBox.Bounds.Width.Should().Be(200);
            second.Text.Should().Be("Own box", "the resources come from the root of the page tree");
        }

        [Test]
        public void Underlays_and_overlays_pages_of_another_PDF()
        {
            var letterhead = PdfSource.FromDocument(TextDocument("letterhead", "LETTERHEAD"));
            var stamp = PdfSource.FromBytes(TextDocument("stamp", "STAMP").GeneratePdf());

            var pdf = Generate(PdfMerge.Create().WithMetadata(Metadata())
                .Add(TextDocument("body", "Body one", "Body two", "Body three"))
                .Underlay(PdfLayer.Repeat(letterhead).OnPages(PageSelection.Range(1, 2)))
                .Overlay(PdfLayer.PerPage(stamp)), "merge-layers");

            using var document = Open(pdf);
            document.GetPage(1).Text.Should().Be("LETTERHEADBody oneSTAMP", "the underlay is drawn before the page, the overlay after it");
            document.GetPage(2).Text.Should().Be("LETTERHEADBody two", "page 2 of the per-page layer does not exist");
            document.GetPage(3).Text.Should().Be("Body three", "the underlay is restricted to pages 1-2");

            Count(pdf, "/Subtype /Form").Should().Be(2, "each layer page is one Form XObject, shared by the pages that draw it");
        }

        [Test]
        public void Layer_page_must_exist()
        {
            PdfMerge.Create()
                .Add(TextDocument("body", "Body"))
                .Underlay(PdfLayer.Repeat(PdfSource.FromDocument(TextDocument("letterhead", "L")), page: 2))
                .Invoking(x => x.GeneratePdf()).Should().Throw<ArgumentException>().WithMessage("*page 2 does not exist*");
        }

        [Test]
        public void Flattens_form_fields_into_the_page()
        {
            var flattened = Generate(PdfMerge.Create().WithMetadata(Metadata()).Add(PdfSource.FromBytes(HandMadePdf.FormFields())), "merge-flattened");

            using (var document = Open(flattened))
            {
                var page = document.GetPage(1);
                page.GetAnnotations().Should().BeEmpty("the fields are part of the content now");
                page.Text.Should().Be("Page textFilled valueYes-state", "hidden fields and the inactive check box state are not drawn");

                var letters = page.Letters;
                var start = string.Concat(letters.Select(x => x.Value)).IndexOf("Filled", StringComparison.Ordinal);
                var filled = letters.Skip(start).ToList();
                // the 100 × 20 appearance is scaled to the 200 × 40 rectangle at (100, 600): its text origin (2, 6) lands at (104, 612)
                filled[0].StartBaseLine.X.Should().BeApproximately(104, 0.01);
                filled[0].StartBaseLine.Y.Should().BeApproximately(612, 0.01);
            }

            Count(flattened, "/AcroForm").Should().Be(0);

            var dropped = Generate(PdfMerge.Create().WithMetadata(Metadata()).FormFields(PdfFormFields.Drop).Add(PdfSource.FromBytes(HandMadePdf.FormFields())));
            using (var document = Open(dropped))
                document.GetPage(1).Text.Should().Be("Page text");
        }

        [Test]
        public void Drops_annotations_when_asked()
        {
            var pdf = Generate(PdfMerge.Create().WithMetadata(Metadata()).KeepAnnotations(false).Add(PdfSource.FromBytes(Fixture("base.pdf"))));

            using var document = Open(pdf);
            document.GetPage(1).GetAnnotations().Should().BeEmpty();
            document.GetPage(1).Text.Should().StartWith("Hello merge");
        }

        [Test]
        public void Nests_the_outlines_of_the_parts_under_their_bookmarks()
        {
            var image = Png();
            var pdf = Generate(PdfMerge.Create().WithMetadata(Metadata())
                .Add(RichDocument("first", image), bookmark: "Part A")
                .Add(RichDocument("second", image)), "merge-outline");

            using var document = Open(pdf);
            document.TryGetBookmarks(out var bookmarks).Should().BeTrue();
            bookmarks!.Roots.Select(x => x.Title).Should().Equal("Part A", "second chapter");

            var partA = bookmarks.Roots[0];
            partA.Children.Single().Title.Should().Be("first chapter");
            partA.Children.Single().Children.Single().Title.Should().Be("first section");
            ((DocumentBookmarkNode)partA.Children.Single().Children.Single()).PageNumber.Should().Be(2);
            ((DocumentBookmarkNode)bookmarks.Roots[1].Children.Single()).PageNumber.Should().Be(4);

            var withoutOutlines = Generate(PdfMerge.Create().KeepOutlines(false).Add(RichDocument("first", image)));
            using var plain = Open(withoutOutlines);
            plain.TryGetBookmarks(out _).Should().BeFalse();
        }

        [Test]
        public void Merge_output_is_deterministic()
        {
            var image = Png();
            byte[] Merge() => PdfMerge.Create().WithMetadata(Metadata())
                .Add(RichDocument("a", image))
                .Add(PdfSource.FromBytes(Fixture("base-objstm-aes256.pdf")))
                .Underlay(PdfLayer.Repeat(PdfSource.FromBytes(Fixture("libreoffice-calc-pdfa2b.pdf"))))
                .GeneratePdf();

            Merge().Should().Equal(Merge());
        }

        [Test]
        public void Refuses_PDF_A_conformance_and_an_empty_merge()
        {
            var metadata = Metadata();
            metadata.PdfConformance = PdfConformance.PdfA2b;

            PdfMerge.Create().WithMetadata(metadata).Add(TextDocument("a", "A"))
                .Invoking(x => x.GeneratePdf()).Should().Throw<InvalidOperationException>().WithMessage("*cannot declare PdfA2b*");

            PdfMerge.Create().Invoking(x => x.GeneratePdf()).Should().Throw<InvalidOperationException>().WithMessage("Nothing to merge*");
        }

        [Test]
        public void Rejects_data_that_is_not_a_PDF()
        {
            PdfMerge.Create().Add(PdfSource.FromBytes(Encoding.ASCII.GetBytes("hello")))
                .Invoking(x => x.GeneratePdf()).Should().Throw<PdfReadException>().WithMessage("*not a PDF*");
        }

        [Test]
        public void Document_Merge_concatenates_documents()
        {
            var pdf = Document.Merge(TextDocument("a", "First"), TextDocument("b", "Second")).WithMetadata(Metadata()).GeneratePdf();

            using var document = Open(pdf);
            document.GetPages().Select(x => x.Text).Should().Equal("First", "Second");
        }
    }
}
