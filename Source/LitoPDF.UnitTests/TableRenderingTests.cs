using System.Linq;
using AwesomeAssertions;
using LitoPDF.Fluent;
using LitoPDF.Helpers;
using LitoPDF.Infrastructure;
using LitoPDF.UnitTests.TestEngine;
using NUnit.Framework;

namespace LitoPDF.UnitTests
{
    [TestFixture]
    public class TableRenderingTests
    {
        private static RenderedPdf Render(float pageWidth, float pageHeight, System.Action<IContainer> content, float margin = 10)
        {
            return RenderedPdf.Render(document => document.Page(page =>
            {
                page.Size(pageWidth, pageHeight);
                page.Margin(margin);
                page.DefaultTextStyle(x => x.FontSize(10));
                page.Content().Element(content);
            }));
        }

        private static double LeftOf(RenderedPage page, string word) => page.Find(word).Single().Left;

        [Test]
        public void Header_IsRepeatedOnEveryPage()
        {
            var pdf = Render(300, 150, container => container.Table(table =>
            {
                table.ColumnsDefinition(columns =>
                {
                    columns.RelativeColumn();
                    columns.RelativeColumn();
                });

                table.Header(header =>
                {
                    header.Cell().Text("HeadA");
                    header.Cell().Text("HeadB");
                });

                for (var i = 1; i <= 40; i++)
                {
                    table.Cell().Text($"A{i:000}");
                    table.Cell().Text($"B{i:000}");
                }
            }));

            pdf.PageCount.Should().BeGreaterThan(2);

            foreach (var page in pdf.Pages)
            {
                page.Find("HeadA").Should().HaveCount(1, $"page {page.Number}");
                page.Find("HeadB").Should().HaveCount(1, $"page {page.Number}");
            }

            // Every row exactly once, in order.
            var rows = pdf.Pages.SelectMany(x => x.Words).Select(x => x.Text).Where(x => x.StartsWith("A0")).ToList();
            rows.Should().Equal(Enumerable.Range(1, 40).Select(i => $"A{i:000}"));
        }

        [Test]
        public void Footer_IsRepeatedOnEveryPage()
        {
            var pdf = Render(300, 150, container => container.Table(table =>
            {
                table.ColumnsDefinition(columns => columns.RelativeColumn());
                table.Footer(footer => footer.Cell().Text("FootX"));

                for (var i = 1; i <= 30; i++)
                    table.Cell().Text($"R{i:000}");
            }));

            pdf.PageCount.Should().BeGreaterThan(1);
            pdf.Pages.Should().OnlyContain(x => x.Find("FootX").Count() == 1);
        }

        [Test]
        public void ColumnSpan_CellCoversTwoColumns()
        {
            var pdf = Render(400, 200, container => container.Table(table =>
            {
                table.ColumnsDefinition(columns =>
                {
                    columns.ConstantColumn(100);
                    columns.ConstantColumn(100);
                    columns.ConstantColumn(100);
                });

                table.Cell().Row(1).Column(1).ColumnSpan(2).Text("Wide Cell Spanning");
                table.Cell().Row(1).Column(3).Text("Third");
                table.Cell().Row(2).Column(1).Text("One");
                table.Cell().Row(2).Column(2).Text("Two");
                table.Cell().Row(2).Column(3).Text("Three");
            }));

            var page = pdf.Pages.Single();

            // The spanning text ("Wide Cell Spanning") is longer than one 100pt column minus nothing,
            // so it only fits on a single line when the cell is 200pt wide.
            page.Lines.Should().Contain(x => x.Contains("Wide Cell Spanning") && x.Contains("Third"));
            LeftOf(page, "Third").Should().BeApproximately(210, 3);
            LeftOf(page, "Two").Should().BeApproximately(110, 3);
            LeftOf(page, "One").Should().BeApproximately(10, 3);
        }

        [Test]
        public void RowSpan_CellCoversTwoRows()
        {
            var pdf = Render(400, 200, container => container.Table(table =>
            {
                table.ColumnsDefinition(columns =>
                {
                    columns.ConstantColumn(100);
                    columns.ConstantColumn(100);
                });

                table.Cell().Row(1).Column(1).RowSpan(2).Text("Tall");
                table.Cell().Row(1).Column(2).Text("TopRight");
                table.Cell().Row(2).Column(2).Text("BottomRight");
                table.Cell().Row(3).Column(1).Text("Below");
                table.Cell().Row(3).Column(2).Text("BelowRight");
            }));

            var page = pdf.Pages.Single();
            var top = page.Find("TopRight").Single().Baseline;
            var bottom = page.Find("BottomRight").Single().Baseline;

            page.Find("Tall").Single().Baseline.Should().BeApproximately(top, 1);
            bottom.Should().BeLessThan(top - 5);
            page.Find("Below").Single().Baseline.Should().BeLessThan(bottom - 5);
            LeftOf(page, "Below").Should().BeApproximately(LeftOf(page, "Tall"), 1);
            LeftOf(page, "BottomRight").Should().BeApproximately(110, 1);
        }

        [Test]
        public void RowSpan_AcrossPageBreak_KeepsAllContent()
        {
            var pdf = Render(300, 120, container => container.Table(table =>
            {
                table.ColumnsDefinition(columns =>
                {
                    columns.RelativeColumn();
                    columns.RelativeColumn();
                });

                table.Cell().Row(1).Column(1).RowSpan(8).Text("Spanning");

                for (var i = 1; i <= 8; i++)
                    table.Cell().Row((uint)i).Column(2).Text($"S{i}");
            }));

            pdf.PageCount.Should().BeGreaterThan(1);
            var words = pdf.Pages.SelectMany(x => x.Words).Select(x => x.Text).ToList();
            words.Should().Contain(Enumerable.Range(1, 8).Select(i => $"S{i}"));
            words.Count(x => x == "Spanning").Should().BeGreaterThanOrEqualTo(1);
        }

        [Test]
        [Category("FixedByMerge")]
        public void RowSpan_AcrossPageBreak_DrawsTheSpanningTextOnce()
        {
            // Observed on main: the text of a cell spanning rows that continue on the next page is drawn
            // on both pages. Unclear whether the table merge fixes it; kept as a specification of the intent.
            var pdf = Render(300, 120, container => container.Table(table =>
            {
                table.ColumnsDefinition(columns =>
                {
                    columns.RelativeColumn();
                    columns.RelativeColumn();
                });

                table.Cell().Row(1).Column(1).RowSpan(8).Text("Spanning");

                for (var i = 1; i <= 8; i++)
                    table.Cell().Row((uint)i).Column(2).Text($"S{i}");
            }));

            pdf.Pages.SelectMany(x => x.Words).Count(x => x.Text == "Spanning").Should().Be(1);
        }

        [Test]
        public void RowThatDoesNotFit_MovesToNextPageEntire()
        {
            // A row is a unit: its cells are never split, a row that does not fit goes to the next page entire.
            var pdf = Render(300, 100, container => container.Table(table =>
            {
                table.ColumnsDefinition(columns =>
                {
                    columns.RelativeColumn();
                    columns.RelativeColumn();
                });

                for (var i = 1; i <= 3; i++)
                {
                    table.Cell().Text($"L{i}");
                    table.Cell().ShowEntire().Column(column =>
                    {
                        column.Item().Text($"R{i}a");
                        column.Item().Text($"R{i}b");
                        column.Item().Text($"R{i}c");
                        column.Item().Text($"R{i}d");
                    });
                }
            }));

            foreach (var i in new[] { 1, 2, 3 })
            {
                var pages = pdf.Pages
                    .Where(p => p.Words.Any(w => w.Text.StartsWith($"R{i}")))
                    .Select(p => p.Number).Distinct().ToList();

                pages.Should().HaveCount(1, $"the cell of row {i} must not be split");
            }
        }

        [Test]
        public void RelativeColumns_ShareTheWidthByTheirRatio()
        {
            var pdf = Render(410, 100, container => container.Table(table =>
            {
                table.ColumnsDefinition(columns =>
                {
                    columns.RelativeColumn(1);
                    columns.RelativeColumn(3);
                });

                table.Cell().Text("One");
                table.Cell().Text("Three");
            }), margin: 5);

            // content width 400: columns 100 and 300
            LeftOf(pdf.Pages.Single(), "Three").Should().BeApproximately(5 + 100, 1);
        }

        [Test]
        public void ConstantAndRelativeColumns_RelativeTakesTheRest()
        {
            var pdf = Render(400, 100, container => container.Table(table =>
            {
                table.ColumnsDefinition(columns =>
                {
                    columns.ConstantColumn(60);
                    columns.RelativeColumn();
                    columns.ConstantColumn(40);
                });

                table.Cell().Text("C1");
                table.Cell().Text("Rel");
                table.Cell().Text("C3");
            }), margin: 0);

            var page = pdf.Pages.Single();
            LeftOf(page, "Rel").Should().BeApproximately(60, 1);
            LeftOf(page, "C3").Should().BeApproximately(360, 1);
        }

        [Test]
        public void ConstantColumn_InCentimetres_IsConvertedToPoints()
        {
            var pdf = Render(400, 100, container => container.Table(table =>
            {
                table.ColumnsDefinition(columns =>
                {
                    columns.ConstantColumn(2, Unit.Centimetre);
                    columns.RelativeColumn();
                });

                table.Cell().Text("A");
                table.Cell().Text("B");
            }), margin: 0);

            LeftOf(pdf.Pages.Single(), "B").Should().BeApproximately(2 * 72 / 2.54, 1);
        }

        [Test]
        public void ColumnsWithoutExplicitDefinition_AreNotNeededWhenAllColumnsAreDefined_AndCellsFillRowByRow()
        {
            var pdf = Render(300, 100, container => container.Table(table =>
            {
                table.ColumnsDefinition(columns =>
                {
                    columns.RelativeColumn();
                    columns.RelativeColumn();
                });

                foreach (var text in new[] { "a1", "b1", "a2", "b2" })
                    table.Cell().Text(text);
            }), margin: 0);

            var page = pdf.Pages.Single();
            page.Lines.Should().Equal("a1 b1", "a2 b2");
        }

        [Test]
        public void SameTable_LaidOutAtTwoWidths_UsesTheWidthOfEachLayout()
        {
            void Compose(IContainer container) => container.Table(table =>
            {
                table.ColumnsDefinition(columns =>
                {
                    columns.RelativeColumn();
                    columns.RelativeColumn();
                });

                table.Cell().Text("Left");
                table.Cell().Text("Right");
            });

            var pdf = RenderedPdf.Render(document =>
            {
                document.Page(page =>
                {
                    page.Size(300, 100);
                    page.Margin(0);
                    page.Content().Element(Compose);
                });
                document.Page(page =>
                {
                    page.Size(500, 100);
                    page.Margin(0);
                    page.Content().Element(Compose);
                });
            });

            LeftOf(pdf.Pages[0], "Right").Should().BeApproximately(150, 3);
            LeftOf(pdf.Pages[1], "Right").Should().BeApproximately(250, 3);
        }

        [Test]
        public void SameTable_MeasuredAtDifferentWidthsInOneLayout_UsesTheFinalWidth()
        {
            // The table is first measured in a narrow slot (Row item with a constant sibling is measured
            // with a different width than it is drawn at) and drawn wider: column widths must follow.
            var pdf = Render(400, 100, container => container.Row(row =>
            {
                row.ConstantItem(100).Text("Side");
                row.RelativeItem().Table(table =>
                {
                    table.ColumnsDefinition(columns =>
                    {
                        columns.RelativeColumn();
                        columns.RelativeColumn();
                    });

                    table.Cell().Text("Aa");
                    table.Cell().Text("Bb");
                });
            }), margin: 0);

            // content of the table: 300pt wide starting at 100, two columns of 150
            LeftOf(pdf.Pages.Single(), "Bb").Should().BeApproximately(250, 3);
        }
    }
}
