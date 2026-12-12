#nullable enable
using System;
using System.Linq;
using System.Text.RegularExpressions;
using AwesomeAssertions;
using LitoPDF.Drawing;
using LitoPDF.Fluent;
using LitoPDF.Helpers;
using LitoPDF.Infrastructure;
using LitoPDF.UnitTests.Pdf;
using NUnit.Framework;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Tokens;

namespace LitoPDF.UnitTests
{
    /// <summary>
    /// Box appearance (group opacity, clipped content, shadows, rounded corners) together with the structure and paging
    /// elements: <c>MultiColumn</c> (whose probe copy only measures), <c>Lazy</c>, <c>ZIndex</c>, page conditions and
    /// <c>PreventPageBreak</c>. The layout must not change, every box is painted once, the paint order follows the z-index,
    /// and the own writer, its tagged PDF/A-3a + PDF/UA-1 variant and the Skia raster all draw the document.
    /// </summary>
    [TestFixture]
    public class BoxAppearanceStructureTests
    {
        private static readonly DateTime Date = new(2026, 12, 12, 9, 0, 0, DateTimeKind.Utc);

        private static IDocument Create(Action<PageDescriptor> page, PdfAccessibility accessibility = PdfAccessibility.None,
            PdfConformance conformance = PdfConformance.None) =>
            Document.Create(document => document.Page(descriptor =>
            {
                descriptor.Size(PageSizes.A5);
                descriptor.Margin(30);
                descriptor.DefaultTextStyle(x => x.FontSize(9));
                page(descriptor);
            })).WithMetadata(new DocumentMetadata
            {
                Title = "Vzhled boxů ve struktuře",
                Language = "cs-CZ",
                CreationDate = Date,
                ModifiedDate = Date,
                Accessibility = accessibility,
                PdfConformance = conformance,
                Compression = PdfCompression.None
            });

        /// <summary>The transparency group forms a page paints directly (one per <c>Opacity</c> box drawn on it).</summary>
        private static int[] GroupFormsPerPage(byte[] pdf)
        {
            using var document = PdfDocument.Open(pdf);
            return document.GetPages().Select(page =>
            {
                var resources = page.Dictionary.Get<DictionaryToken>(NameToken.Resources, document.Structure.TokenScanner);
                if (!resources.TryGet(NameToken.Xobject, document.Structure.TokenScanner, out DictionaryToken? xObjects))
                    return 0;

                return xObjects.Data.Values.Count(x => x is IndirectReferenceToken reference &&
                    document.Structure.GetObject(reference.Data).Data is StreamToken stream &&
                    stream.StreamDictionary.Data.TryGetValue(NameToken.Subtype.Data, out var subtype) && Equals(subtype, NameToken.Form) &&
                    stream.StreamDictionary.Data.ContainsKey(NameToken.Group.Data));
            }).ToArray();
        }

        private static Action<PageDescriptor> Cards(bool styled, int count = 30, bool balanced = false) => page =>
            page.Content().MultiColumn(multi =>
            {
                multi.Columns(2);
                multi.Spacing(12);
                multi.Balanced(balanced);
                multi.Content().Column(column =>
                {
                    column.Spacing(8);

                    for (var i = 0; i < count; i++)
                    {
                        var index = i;
                        var card = column.Item().CapturePosition($"card-{i}");

                        if (styled)
                            card = card.Shadow("#55000000", 0, 2, 4).CornerRadius(6).ClipContent().Opacity(0.85f);

                        card.Background(Colors.Blue.Lighten4).Border(1).BorderColor(Colors.Blue.Darken2).Padding(6).Height(42)
                            .Lazy(content => content.Column(text =>
                            {
                                text.Item().Text($"Karta {index}").Bold();
                                text.Item().Text("Obsah sestavený až při kreslení.");
                            }));
                    }
                });
            });

        [TestCase(false)]
        [TestCase(true)]
        public void InMultiColumnWithLazyContent_TheLayoutIsUnchanged_AndEveryBoxIsPaintedOnce(bool balanced)
        {
            var plain = Create(Cards(styled: false, balanced: balanced)).GetPositions()
                .Select(x => (x.Id, x.PageNumber, x.X, x.Y, x.Width, x.Height)).ToArray();
            var styledDocument = Create(Cards(styled: true, balanced: balanced));
            var styled = styledDocument.GetPositions().Select(x => (x.Id, x.PageNumber, x.X, x.Y, x.Width, x.Height)).ToArray();

            styled.Should().Equal(plain, "shadows, rounded corners, clipping and opacity do not change the layout");
            plain.Select(x => x.PageNumber).Distinct().Should().HaveCount(2, "the columns continue on the next page");

            var pdf = PdfWriterScope.GenerateWithLitoPdf(styledDocument);
            var forms = GroupFormsPerPage(pdf);
            forms.Sum().Should().Be(30, "each card is painted once as a transparency group; the probe copy of MultiColumn only measures");
            forms.Should().Equal(plain.GroupBy(x => x.PageNumber).OrderBy(x => x.Key).Select(x => x.Count()).ToArray());

            using var document = PdfDocument.Open(pdf);
            var text = string.Join(" ", document.GetPages().Select(x => x.Text));
            for (var i = 0; i < 30; i++)
                text.Should().Contain($"Karta {i}");

            styledDocument.GenerateImages().Should().HaveCount(2, "the Skia canvas draws the same layers and clips");
        }

        private static Action<PageDescriptor> Mixed => page =>
        {
            // an odd-page watermark under opacity, drawn on pages 1 and 3 only
            page.Foreground().ShowOnOddPages().AlignCenter().AlignMiddle().Opacity(0.3f).RotateAroundCenter(-30)
                .Text("KONCEPT").FontSize(48).Bold().FontColor(Colors.Red.Medium);

            page.Content().Column(column =>
            {
                // two overlapping cards: the first lies on top (z-index 1) and is translucent, so it is painted last
                column.Item().Height(70).Row(row =>
                {
                    row.ConstantItem(150).ZIndex(1).AlternativeText("A-top").Opacity(0.6f).CornerRadius(8).Background("#0000FF").Padding(8)
                        .Text("Karta nahoře");
                    row.ConstantItem(150).TranslateX(-40).AlternativeText("B-bottom").Background("#00FF00").Padding(8).PaddingLeft(48)
                        .Text("Karta dole");
                });

                // a filler that leaves too little room for the card below on page 1
                column.Item().Height(420).Text("Výplň");

                // kept whole: moves to page 2 with its shadow, clip and opacity
                column.Item().CapturePosition("kept").PreventPageBreak().Shadow("#66000000", 0, 3, 6).CornerRadius(10).ClipContent()
                    .Opacity(0.9f).Background(Colors.Grey.Lighten3).Padding(10).Column(card =>
                    {
                        for (var i = 0; i < 6; i++)
                            card.Item().Text($"Řádek nedělitelné karty {i + 1}");
                    });

                // shown only on even pages of a continued block, inside a layer of its own
                column.Item().ShowIf(info => info.IsEven).Opacity(0.5f).Background(Colors.Orange.Lighten3).Padding(6)
                    .Text("Jen na sudé straně");

                column.Item().PageBreak();
                column.Item().Text("Třetí strana");
            });
        };

        [Test]
        public void WithZIndexPageConditionsAndPreventPageBreak_LayersFollowThePaintOrderAndThePages()
        {
            var document = Create(Mixed);

            var kept = document.GetPositions().Single(x => x.Id == "kept");
            kept.PageNumber.Should().Be(2, "PreventPageBreak moves the styled card to the next page");
            MathF.Round(kept.Y, 2).Should().Be(30f, "it starts at the top of the content area");

            var pdf = PdfWriterScope.GenerateWithLitoPdf(document);

            // page 1: watermark + top card; page 2: kept card + even-page item; page 3: watermark
            GroupFormsPerPage(pdf).Should().Equal(2, 2, 1);

            var reader = new TaggedPdfReader(pdf);
            var content = reader.Content(reader.Pages[0]);
            var green = content.IndexOf("0 1 0 rg\n", StringComparison.Ordinal);
            green.Should().BeGreaterThanOrEqualTo(0);
            Regex.Matches(content[green..], @"/Fm\d+ Do").Count.Should().Be(2,
                "the translucent card with the higher z-index and the foreground watermark are painted after the lower card");

            document.GenerateImages().Should().HaveCount(3);
        }

        [Test]
        public void WithZIndexPageConditionsAndPreventPageBreak_TaggedPdfA3aAndPdfUa_KeepTheLogicalReadingOrder()
        {
            var pdf = PdfWriterScope.GenerateWithLitoPdf(Create(Mixed, PdfAccessibility.PdfUA1, PdfConformance.PdfA3a));

            var reader = new TaggedPdfReader(pdf);

            // the structure tree in reading order: the card on top (painted last) is still read first
            var figures = new System.Collections.Generic.List<string>();
            void Walk(TaggedPdfReader.Element element)
            {
                if (element.Type == "Figure")
                    figures.Add(Regex.Match(element.Dictionary, @"/Alt \(([^)]*)\)").Groups[1].Value);

                foreach (var kid in element.Kids.Where(x => x.Element != null))
                    Walk(reader.Elements[kid.Element!.Value]);
            }

            Walk(reader.Document);
            figures.Should().Equal("A-top", "B-bottom");

            using var document = PdfDocument.Open(pdf);
            var text = string.Join(" ", document.GetPages().Select(x => x.Text));
            text.Should().Contain("nedělitelné karty 6").And.Contain("Jen na sudé straně").And.Contain("Třetí strana");
            document.NumberOfPages.Should().Be(3);
        }
    }
}
