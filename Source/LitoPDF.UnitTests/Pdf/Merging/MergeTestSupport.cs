#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using LitoPDF.Drawing;
using LitoPDF.Fluent;
using LitoPDF.Helpers;
using LitoPDF.Infrastructure;
using LitoPDF.Pdf.Objects;
using NUnit.Framework;
using SkiaSharp;

namespace LitoPDF.UnitTests.Pdf.Merging
{
    /// <summary>Documents, fixtures and helpers of the merge and encryption tests (WI-07357).</summary>
    internal static class MergeTestSupport
    {
        public static readonly DateTime Date = new(2026, 12, 10, 12, 0, 0, DateTimeKind.Utc);

        public static DocumentMetadata Metadata(string title = "Merge") => new()
        {
            Title = title,
            CreationDate = Date,
            ModifiedDate = Date
        };

        /// <summary>
        /// The PDF fixtures in Resources/Pdf: base.pdf is a LitoPDF document (two A4 pages, a URI link and a link to a named
        /// destination on page 2), the base-* files are base.pdf transformed by qpdf 12.4.3, strings*.pdf a hand-written file
        /// with strings at every nesting level, libreoffice-* PDF/A-2b files of LibreOffice 26.8 (see docs/sources-log.md).
        /// </summary>
        public static byte[] Fixture(string name) =>
            File.ReadAllBytes(Path.Combine(TestContext.CurrentContext.TestDirectory, "Resources", "Pdf", name));

        /// <summary>A document of the given pages, each a line of text on A4.</summary>
        public static IDocument TextDocument(string title, params string[] pages) =>
            Document.Create(document =>
            {
                foreach (var text in pages)
                {
                    document.Page(page =>
                    {
                        page.Size(PageSizes.A4);
                        page.Margin(40);
                        page.Content().Text(text).FontSize(16);
                    });
                }
            }).WithMetadata(Metadata(title));

        /// <summary>A document with text, an image, a URI link, an internal link and headings (outline items).</summary>
        public static IDocument RichDocument(string title, byte[] image) =>
            Document.Create(document => document.Page(page =>
            {
                page.Size(PageSizes.A4);
                page.Margin(40);
                page.Content().Column(column =>
                {
                    column.Item().Heading(1).Text($"{title} chapter").FontSize(20);
                    column.Item().Width(60).Image(image);
                    column.Item().Hyperlink("https://example.com/" + title).Text("web link");
                    column.Item().SectionLink("second").Text("to the second page");
                    column.Item().PageBreak();
                    column.Item().Section("second").Heading(2).Text($"{title} section");
                });
            })).WithMetadata(Metadata(title));

        public static byte[] Png()
        {
            using var bitmap = new SKBitmap(new SKImageInfo(40, 40, SKColorType.Rgba8888, SKAlphaType.Opaque));
            for (var y = 0; y < 40; y++)
            for (var x = 0; x < 40; x++)
                bitmap.SetPixel(x, y, new SKColor((byte)(x * 6), (byte)(y * 6), 128));

            using var data = bitmap.Encode(SKEncodedImageFormat.Png, 90);
            return data.ToArray();
        }

        /// <summary>Generates with the own writer; with <paramref name="keep"/> the file is kept for the external validators.</summary>
        public static byte[] Generate(PdfMerge merge, string? keep = null)
        {
            var pdf = merge.GeneratePdf();
            PdfFileChecks.CheckCrossReferenceTable(pdf);

            if (keep != null)
                PdfWriterScope.Keep(keep, pdf);

            return pdf;
        }

        public static int Count(byte[] pdf, string text)
        {
            var content = System.Text.Encoding.Latin1.GetString(pdf);
            var count = 0;
            for (var index = content.IndexOf(text, StringComparison.Ordinal); index >= 0; index = content.IndexOf(text, index + 1, StringComparison.Ordinal))
                count++;
            return count;
        }
    }

    /// <summary>A predictable byte source for byte-identical encrypted output in tests (never in production).</summary>
    internal sealed class CountingRandom(byte seed) : RandomNumberGenerator
    {
        private byte _next = seed;

        public override void GetBytes(byte[] data) => GetBytes(data.AsSpan());

        public override void GetBytes(Span<byte> data)
        {
            for (var i = 0; i < data.Length; i++)
                data[i] = _next = (byte)(_next * 31 + 17);
        }

        public override void GetNonZeroBytes(byte[] data)
        {
            GetBytes(data);
            for (var i = 0; i < data.Length; i++)
                data[i] = data[i] == 0 ? (byte)1 : data[i];
        }
    }

    /// <summary>Hand-written source PDFs for cases no generator here produces (form fields, inherited page attributes).</summary>
    internal static class HandMadePdf
    {
        /// <summary>
        /// One page with three widget annotations: a text field ("Filled value", appearance box 100 × 20 on a 200 × 40
        /// rectangle), a hidden field ("Hidden value") and a check box whose state /Yes shows "Yes-state" (and /Off "Off-state").
        /// </summary>
        public static byte[] FormFields()
        {
            using var stream = new MemoryStream();
            using (var writer = new PdfFileWriter(stream) { Compression = PdfCompression.None })
            {
                writer.WriteHeader();
                var pages = writer.Reserve();
                var page = writer.Reserve();
                var font = writer.WriteObject(new PdfDictionary().SetName("Type", "Font").SetName("Subtype", "Type1").SetName("BaseFont", "Helvetica").SetName("Encoding", "WinAnsiEncoding"));
                var fontResources = new PdfDictionary().Set("Font", new PdfDictionary().Set("Helv", font));

                PdfReference Appearance(string text) => writer.WriteStream(
                    new PdfDictionary().SetName("Type", "XObject").SetName("Subtype", "Form").Set("BBox", PdfArray.Reals(0, 0, 100, 20)).Set("Resources", fontResources),
                    System.Text.Encoding.ASCII.GetBytes($"BT /Helv 10 Tf 2 6 Td ({text}) Tj ET"));

                PdfDictionary Widget(string name, double y, int flags) => new PdfDictionary()
                    .SetName("Type", "Annot").SetName("Subtype", "Widget").SetName("FT", "Tx")
                    .Set("T", PdfString.FromText(name)).Set("F", new PdfInteger(flags))
                    .Set("Rect", PdfArray.Reals(100, y, 300, y + 40)).Set("P", page);

                var text = writer.WriteObject(Widget("text", 600, 4).Set("V", PdfString.FromText("Filled value")).Set("AP", new PdfDictionary().Set("N", Appearance("Filled value"))));
                var hidden = writer.WriteObject(Widget("hidden", 500, 2).Set("AP", new PdfDictionary().Set("N", Appearance("Hidden value"))));
                var checkbox = writer.WriteObject(Widget("check", 400, 4).SetName("FT", "Btn").SetName("V", "Yes").SetName("AS", "Yes")
                    .Set("AP", new PdfDictionary().Set("N", new PdfDictionary().Set("Yes", Appearance("Yes-state")).Set("Off", Appearance("Off-state")))));

                var content = writer.WriteStream(new PdfDictionary(), "BT /Helv 12 Tf 72 760 Td (Page text) Tj ET"u8);
                writer.WriteObject(page, new PdfDictionary()
                    .SetName("Type", "Page").Set("Parent", pages)
                    .Set("MediaBox", new PdfArray(0, 0, 612, 792))
                    .Set("Resources", fontResources)
                    .Set("Contents", content)
                    .Set("Annots", new PdfArray(text, hidden, checkbox)));

                writer.WriteObject(pages, new PdfDictionary().SetName("Type", "Pages").Set("Kids", new PdfArray(page)).Set("Count", new PdfInteger(1)));
                var form = writer.WriteObject(new PdfDictionary().Set("Fields", new PdfArray(text, hidden, checkbox)));
                var catalog = writer.WriteObject(new PdfDictionary().SetName("Type", "Catalog").Set("Pages", pages).Set("AcroForm", form));
                writer.Finish(catalog, null);
            }

            return stream.ToArray();
        }

        /// <summary>
        /// Two pages that inherit media box, rotation and resources from the page tree (ISO 32000-1 section 7.7.3.4): page 1
        /// takes /MediaBox [0 0 400 300] and /Rotate 90 from an intermediate node, page 2 overrides both; the content of
        /// page 1 is an array of two streams.
        /// </summary>
        public static byte[] InheritedAttributes()
        {
            using var stream = new MemoryStream();
            using (var writer = new PdfFileWriter(stream) { Compression = PdfCompression.None })
            {
                writer.WriteHeader();
                var root = writer.Reserve();
                var node = writer.Reserve();
                var first = writer.Reserve();
                var second = writer.Reserve();
                var font = writer.WriteObject(new PdfDictionary().SetName("Type", "Font").SetName("Subtype", "Type1").SetName("BaseFont", "Helvetica"));

                var part1 = writer.WriteStream(new PdfDictionary(), "BT /Helv 12 Tf 20 250 Td (Inherited "u8);
                var part2 = writer.WriteStream(new PdfDictionary(), "rotation) Tj ET"u8);
                var content2 = writer.WriteStream(new PdfDictionary(), "BT /Helv 12 Tf 20 100 Td (Own box) Tj ET"u8);

                writer.WriteObject(first, new PdfDictionary().SetName("Type", "Page").Set("Parent", node).Set("Contents", new PdfArray(part1, part2)));
                writer.WriteObject(second, new PdfDictionary().SetName("Type", "Page").Set("Parent", node)
                    .Set("MediaBox", new PdfArray(0, 0, 200, 200)).Set("Rotate", new PdfInteger(0)).Set("Contents", content2));
                writer.WriteObject(node, new PdfDictionary().SetName("Type", "Pages").Set("Parent", root)
                    .Set("Kids", new PdfArray(first, second)).Set("Count", new PdfInteger(2))
                    .Set("MediaBox", new PdfArray(0, 0, 400, 300)).Set("Rotate", new PdfInteger(90)));
                writer.WriteObject(root, new PdfDictionary().SetName("Type", "Pages").Set("Kids", new PdfArray(node)).Set("Count", new PdfInteger(2))
                    .Set("Resources", new PdfDictionary().Set("Font", new PdfDictionary().Set("Helv", font))));

                var catalog = writer.WriteObject(new PdfDictionary().SetName("Type", "Catalog").Set("Pages", root));
                writer.Finish(catalog, null);
            }

            return stream.ToArray();
        }
    }
}
