#nullable enable
using System;
using System.Linq;
using System.Text.RegularExpressions;
using AwesomeAssertions;
using LitoPDF.Drawing;
using LitoPDF.Drawing.Exceptions;
using LitoPDF.Fluent;
using LitoPDF.Helpers;
using LitoPDF.Infrastructure;
using NUnit.Framework;
using SkiaSharp;
using UglyToad.PdfPig;

namespace LitoPDF.UnitTests.Pdf
{
    /// <summary>
    /// Tagged PDF and PDF/UA-1 of LitoPDF's own writer (WI-07356): the structure tree read back from the objects, marked
    /// content against the parent tree, artifacts, links, figures, lists, tables over several pages, and the output of
    /// untagged documents unchanged by the semantic calls.
    /// </summary>
    [TestFixture]
    public class TaggingTests
    {
        private static readonly DateTime Date = new(2026, 12, 10, 12, 0, 0, DateTimeKind.Utc);

        private static DocumentMetadata Metadata(PdfAccessibility accessibility, PdfConformance conformance = PdfConformance.None) => new()
        {
            Title = "Tagging",
            Language = "cs-CZ",
            CreationDate = Date,
            ModifiedDate = Date,
            Accessibility = accessibility,
            PdfConformance = conformance,
            Compression = PdfCompression.None
        };

        private static IDocument Create(Action<ColumnDescriptor> content, DocumentMetadata metadata, Action<PageDescriptor>? page = null) =>
            Document.Create(document => document.Page(p =>
            {
                p.Size(PageSizes.A5);
                p.Margin(30);
                page?.Invoke(p);
                p.Content().Column(content);
            })).WithMetadata(metadata);

        private static TaggedPdfReader Read(IDocument document, string? keep = null)
        {
            var bytes = PdfWriterScope.GenerateWithLitoPdf(document);
            if (keep != null)
                PdfWriterScope.Keep(keep, bytes);
            var reader = new TaggedPdfReader(bytes);
            reader.CheckCrossReferenceStream();
            reader.PackedObjects.Should().Contain(reader.Document.Number, "structure objects are packed into object streams");
            return reader;
        }

        private static byte[] Png()
        {
            using var bitmap = new SKBitmap(new SKImageInfo(20, 20, SKColorType.Rgba8888, SKAlphaType.Opaque));
            bitmap.Erase(SKColors.SteelBlue);
            using var image = SKImage.FromBitmap(bitmap);
            return image.Encode(SKEncodedImageFormat.Png, 100).ToArray();
        }

        /// <summary>A document with every kind of content the tagging knows.</summary>
        private static void Everything(ColumnDescriptor column, byte[] png)
        {
            column.Item().Heading(1).Text("Nadpis").FontSize(16);
            column.Item().Text("První odstavec.");
            column.Item().Text(text =>
            {
                text.Span("Odkaz na ");
                text.Hyperlink("web", "https://example.com/").Underline();
                text.Span(".");
            });
            column.Item().List().Column(list =>
            {
                foreach (var item in new[] { "jedna", "dva" })
                {
                    list.Item().ListItem().Row(row =>
                    {
                        row.ConstantItem(12).ListLabel().Text("•");
                        row.RelativeItem().Text(item);
                    });
                }
            });
            column.Item().Width(40).AlternativeText("Logo firmy").Image(png);
            column.Item().Width(20).Decorative().Image(png);
            column.Item().Hyperlink("https://example.com/podpis").Border(1).Padding(4).Text("Podepsat");
        }

        [Test]
        public void StructureTree_DescribesHeadingsParagraphsLinksListsAndFigures()
        {
            var png = Png();
            var pdf = Read(Create(c => Everything(c, png), Metadata(PdfAccessibility.PdfUA1)), "tagging-everything");

            pdf.Describe().Should().Be("Document(H1 P P(Link) L(LI(Lbl LBody(P)) LI(Lbl LBody(P))) Figure Link)");

            pdf.Catalog.Should().Contain("/MarkInfo <</Marked true>>")
                .And.Contain("/ViewerPreferences <</DisplayDocTitle true>>")
                .And.Contain("/Lang (cs-CZ)")
                .And.MatchRegex(@"/StructTreeRoot \d+ 0 R");

            pdf.All("Figure").Single().Dictionary.Should().Contain("/Alt (Logo firmy)");
        }

        [Test]
        public void Links_HaveAnObjectReferenceStructParentContentsAndStructureTabOrder()
        {
            var png = Png();
            var pdf = Read(Create(c => Everything(c, png), Metadata(PdfAccessibility.PdfUA1)));
            var parentTree = pdf.ParentTree();
            var links = pdf.All("Link").ToList();
            links.Should().HaveCount(2);

            foreach (var link in links)
            {
                var objr = link.Kids.Single(x => x.Object != null);
                var annotation = pdf.Objects[objr.Object!.Value];
                annotation.Should().Contain("/Subtype /Link");

                var key = int.Parse(Regex.Match(annotation, @"/StructParent (\d+)").Groups[1].Value);
                parentTree[key].Should().Be(link.Number, "the parent tree maps the annotation to its Link element");
                link.Kids.Should().Contain(x => x.Mcid != null, "the link text is part of the Link element");
            }

            pdf.Objects[links[0].Kids.Single(x => x.Object != null).Object!.Value].Should().Contain("/Contents (web)");
            pdf.Objects[links[1].Kids.Single(x => x.Object != null).Object!.Value].Should().Contain("/Contents (Podepsat)");
            pdf.Objects[pdf.Pages[0]].Should().Contain("/Tabs /S");
        }

        [Test]
        public void MarkedContent_MatchesTheParentTree()
        {
            var pdf = Read(Create(column =>
            {
                for (var i = 0; i < 60; i++)
                    column.Item().Background(Colors.Grey.Lighten3).Text($"Odstavec {i} s delším textem, který se zalomí na více řádků a stránek.");
            }, Metadata(PdfAccessibility.Tagged)));

            pdf.Pages.Count.Should().BeGreaterThan(1);
            var parentTree = pdf.ParentTree();

            foreach (var page in pdf.Pages)
            {
                var marked = pdf.MarkedContent(page);
                marked.Select(x => x.Mcid).Should().Equal(Enumerable.Range(0, marked.Count), "MCIDs of a page count from 0 in content order");

                var key = int.Parse(Regex.Match(pdf.Objects[page], @"/StructParents (\d+)").Groups[1].Value);
                var array = TaggedPdfReader.References(pdf.Objects[parentTree[key]]);
                array.Should().HaveCount(marked.Count);

                for (var mcid = 0; mcid < marked.Count; mcid++)
                {
                    var element = pdf.Elements[array[mcid]];
                    element.Type.Should().Be(marked[mcid].Tag);
                    element.Kids.Should().Contain(x => x.Mcid == mcid && x.Page == page, "the element refers back to the MCID on its page");
                }

                // backgrounds are artifacts; BDC/BMC and EMC are balanced and never nested
                var content = pdf.Content(page);
                content.Should().Contain("/Artifact BMC");
                var depth = 0;
                foreach (Match op in Regex.Matches(content, @"\b(BDC|BMC|EMC)\b"))
                {
                    depth += op.Value == "EMC" ? -1 : 1;
                    depth.Should().BeInRange(0, 1);
                }
                depth.Should().Be(0);
            }

            pdf.All("P").Should().HaveCount(60);
        }

        [Test]
        public void TableOverSeveralPages_IsOneTable_AndTheRepeatedHeaderIsAnArtifact()
        {
            var pdf = Read(Create(column => column.Item().Table(table =>
            {
                table.ColumnsDefinition(c =>
                {
                    c.ConstantColumn(60);
                    c.RelativeColumn();
                });
                table.Header(h =>
                {
                    h.Cell().Text("Kód");
                    h.Cell().Text("Název");
                });
                for (var r = 1; r <= 80; r++)
                {
                    table.Cell().BorderBottom(0.5f).Text($"R{r}");
                    table.Cell().BorderBottom(0.5f).Text($"Řádek {r}");
                }
                table.Footer(f => f.Cell().ColumnSpan(2).Text("Celkem 80"));
            }), Metadata(PdfAccessibility.PdfUA1)), "tagging-table");

            pdf.Pages.Count.Should().BeGreaterThan(2);
            pdf.All("Table").Should().HaveCount(1);
            pdf.All("THead").Should().HaveCount(1);
            pdf.All("TFoot").Should().HaveCount(1);
            pdf.All("TR").Should().HaveCount(82);

            var headerCells = pdf.All("TH").ToList();
            headerCells.Should().HaveCount(2);
            headerCells.Should().AllSatisfy(x => x.Dictionary.Should().Contain("/A <</O /Table /Scope /Column>>"));
            pdf.All("TD").Last().Dictionary.Should().Contain("/ColSpan 2");

            // the body rows in order, from all pages
            var body = pdf.All("TBody").Single();
            var firstCells = body.Kids.Select(x => pdf.Elements[pdf.Elements[x.Element!.Value].Kids[0].Element!.Value]).ToList();
            firstCells.Should().HaveCount(80);
            firstCells.Select(x => x.Page).Distinct().Should().HaveCountGreaterThan(2);

            // the header is content on page 1 and a pagination artifact on the following pages, the footer only on the last
            pdf.MarkedContent(pdf.Pages[0]).Should().Contain(x => x.Tag == "TH");
            foreach (var page in pdf.Pages.Skip(1))
            {
                pdf.MarkedContent(page).Should().NotContain(x => x.Tag == "TH");
                pdf.Content(page).Should().Contain("/Artifact <</Type /Pagination>> BDC");
            }

            pdf.Describe().Should().StartWith("Document(Table(THead(TR(TH TH)) TBody(TR(TD TD)");
            pdf.Describe().Should().EndWith("TFoot(TR(TD))))");
        }

        [Test]
        public void TableCellWithoutContent_StillGivesATd_SoRowsKeepTheirColumnCount()
        {
            var pdf = Read(Create(column => column.Item().Table(table =>
            {
                table.ColumnsDefinition(c =>
                {
                    c.RelativeColumn();
                    c.RelativeColumn();
                    c.RelativeColumn();
                });
                table.Cell().Text("A");
                table.Cell().Text("B");
                table.Cell().Text("C");
                table.Cell().ColumnSpan(2).Text("Celkem");
                table.Cell().Text("");
            }), Metadata(PdfAccessibility.PdfUA1)));

            pdf.Describe().Should().Be("Document(Table(TBody(TR(TD TD TD) TR(TD TD))))");
        }
        [Test]
        public void TableWithHeaderButNoBody_HasItsRowsDirectlyInTheTable()
        {
            var pdf = Read(Create(column => column.Item().Table(table =>
            {
                table.ColumnsDefinition(c => c.RelativeColumn());
                table.Header(h => h.Cell().Text("Kód"));
            }), Metadata(PdfAccessibility.PdfUA1)));

            pdf.Describe().Should().Be("Document(Table(TR(TH)))");
        }

        [Test]
        public void PageHeaderFooterAndForeground_AreArtifacts()
        {
            var pdf = Read(Create(column =>
            {
                column.Item().Text("Obsah");
            }, Metadata(PdfAccessibility.PdfUA1), page =>
            {
                page.Header().Text("Hlavička");
                page.Footer().Text(t => t.CurrentPageNumber());
                page.Foreground().AlignCenter().AlignMiddle().Text("NÁVRH").FontSize(60).FontColor("#40FF0000");
            }));

            pdf.Describe().Should().Be("Document(P)");
            var content = pdf.Content(pdf.Pages[0]);
            content.Should().Contain("/Artifact <</Type /Pagination /Subtype /Header>> BDC")
                .And.Contain("/Artifact <</Type /Pagination /Subtype /Footer>> BDC")
                .And.Contain("/Artifact BMC");
            pdf.MarkedContent(pdf.Pages[0]).Should().HaveCount(1);
        }

        [Test]
        public void Headings_NeverSkipALevel()
        {
            var pdf = Read(Create(column =>
            {
                column.Item().Heading(2).Text("Začíná dvojkou");
                column.Item().Heading(1).Text("Kapitola");
                column.Item().Heading(3).Text("Přímo trojka");
                column.Item().Heading(3).Text("Další trojka");
                column.Item().Heading(2).Text("Dvojka");
            }, Metadata(PdfAccessibility.PdfUA1)));

            pdf.Describe().Should().Be("Document(H1 H1 H2 H2 H2)");
        }

        [Test]
        public void PdfUA_RequiresTitleLanguageAndAlternativeTexts()
        {
            var noTitle = Metadata(PdfAccessibility.PdfUA1);
            noTitle.Title = null;
            FluentActions.Invoking(() => PdfWriterScope.GenerateWithLitoPdf(Create(c => c.Item().Text("x"), noTitle)))
                .Should().Throw<InvalidOperationException>().WithMessage("*title*");

            var noLanguage = Metadata(PdfAccessibility.PdfUA1);
            noLanguage.Language = null;
            FluentActions.Invoking(() => PdfWriterScope.GenerateWithLitoPdf(Create(c => c.Item().Text("x"), noLanguage)))
                .Should().Throw<InvalidOperationException>().WithMessage("*language*");

            var png = Png();
            FluentActions.Invoking(() => PdfWriterScope.GenerateWithLitoPdf(Create(c => c.Item().Width(20).Image(png), Metadata(PdfAccessibility.PdfUA1))))
                .Should().Throw<DocumentDrawingException>().WithInnerException<InvalidOperationException>().WithMessage("*alternative text*");

            // only tagged: an image without alternative text is a figure without /Alt
            var tagged = Read(Create(c => c.Item().Width(20).Image(png), Metadata(PdfAccessibility.Tagged)));
            tagged.Describe().Should().Be("Document(Figure)");
            tagged.All("Figure").Single().Dictionary.Should().NotContain("/Alt");
        }

        [Test]
        public void PdfA3aWithPdfUA_DeclaresBothInXmp()
        {
            var pdf = Read(Create(c => c.Item().Text("x"), Metadata(PdfAccessibility.PdfUA1, PdfConformance.PdfA3a)));
            var xmp = pdf.Objects.Values.Single(x => x.StartsWith("<</Type /Metadata", StringComparison.Ordinal));

            xmp.Should().Contain("<pdfaid:part>3</pdfaid:part>")
                .And.Contain("<pdfaid:conformance>A</pdfaid:conformance>")
                .And.Contain("<pdfuaid:part>1</pdfuaid:part>")
                .And.Contain("<pdfaSchema:namespaceURI>http://www.aiim.org/pdfua/ns/id/</pdfaSchema:namespaceURI>");

            // a level A implies tagging even without Accessibility
            var levelA = Read(Create(c => c.Item().Text("x"), Metadata(PdfAccessibility.None, PdfConformance.PdfA2a)));
            levelA.Describe().Should().Be("Document(P)");
            levelA.Objects.Values.Single(x => x.StartsWith("<</Type /Metadata", StringComparison.Ordinal)).Should().NotContain("pdfuaid");
        }

        [Test]
        public void SemanticCalls_DoNotChangeAnUntaggedDocument()
        {
            var png = Png();

            var plain = PdfWriterScope.GenerateWithLitoPdf(Create(column =>
            {
                column.Item().Text("Odstavec");
                column.Item().Column(list =>
                {
                    list.Item().Row(row =>
                    {
                        row.ConstantItem(12).Text("•");
                        row.RelativeItem().Text("jedna");
                    });
                });
                column.Item().Width(40).Image(png);
                column.Item().Width(20).Image(png);
            }, Metadata(PdfAccessibility.None)));

            var withSemantics = PdfWriterScope.GenerateWithLitoPdf(Create(column =>
            {
                column.Item().Paragraph().Text("Odstavec");
                column.Item().List().Column(list =>
                {
                    list.Item().ListItem().Row(row =>
                    {
                        row.ConstantItem(12).ListLabel().Text("•");
                        row.RelativeItem().ListBody().Text("jedna");
                    });
                });
                column.Item().Width(40).AlternativeText("Logo").Image(png);
                column.Item().Width(20).Decorative().Image(png);
            }, Metadata(PdfAccessibility.None)));

            withSemantics.Should().Equal(plain);
            new TaggedPdfReader(plain).Text.Should().NotContain("/StructTreeRoot").And.NotContain("BDC").And.NotContain("/MarkInfo").And.NotContain("/Type /XRef");
            PdfFileChecks.CheckCrossReferenceTable(plain);
        }

        [Test]
        public void TaggedOutput_IsDeterministic_AndReadableByPdfPig()
        {
            var png = Png();
            var metadata = Metadata(PdfAccessibility.PdfUA1, PdfConformance.PdfA3a);
            metadata.Compression = PdfCompression.Optimal;

            var first = PdfWriterScope.GenerateWithLitoPdf(Create(c => Everything(c, png), metadata));
            var second = PdfWriterScope.GenerateWithLitoPdf(Create(c => Everything(c, png), metadata));
            first.Should().Equal(second);

            using var document = PdfDocument.Open(first);
            document.GetPage(1).Text.Should().Contain("Nadpis").And.Contain("Podepsat");
        }

        [Test]
        public void AlternativeText_RejectsAnEmptyText()
        {
            FluentActions.Invoking(() => Create(c => c.Item().AlternativeText(" ").Text("x"), Metadata(PdfAccessibility.PdfUA1)).GeneratePdf())
                .Should().Throw<ArgumentException>();
        }
    }
}
