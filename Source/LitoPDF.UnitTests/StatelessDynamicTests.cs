#nullable enable
using System;
using System.Linq;
using AwesomeAssertions;
using LitoPDF.Drawing;
using LitoPDF.Elements;
using LitoPDF.Fluent;
using LitoPDF.Helpers;
using LitoPDF.Infrastructure;
using LitoPDF.UnitTests.Pdf;
using NUnit.Framework;
using UglyToad.PdfPig;

namespace LitoPDF.UnitTests
{
    /// <summary>The stateless dynamic component (<see cref="IDynamicComponent"/>) and its delegate forms.</summary>
    [TestFixture]
    public class StatelessDynamicTests
    {
        private static readonly DateTime Date = new(2026, 12, 12, 9, 0, 0, DateTimeKind.Utc);

        private static IDocument Create(Action<PageDescriptor> page) =>
            Document.Create(document => document.Page(p =>
            {
                p.Size(PageSizes.A5);
                p.Margin(30);
                page(p);
            })).WithMetadata(new DocumentMetadata { Title = "Dynamic", CreationDate = Date, ModifiedDate = Date });

        private static string[] PageTexts(IDocument document)
        {
            using var pdf = PdfDocument.Open(PdfWriterScope.GenerateWithLitoPdf(document));
            return pdf.GetPages().Select(x => x.Text).ToArray();
        }

        [Test]
        public void ContentPerPage_SeesThePageNumberAndTheTotal()
        {
            var texts = PageTexts(Create(page =>
            {
                page.Content().Column(column =>
                {
                    for (var i = 0; i < 3; i++)
                    {
                        column.Item().Text($"Strana obsahu {i + 1}");
                        if (i < 2)
                            column.Item().PageBreak();
                    }
                });

                page.Footer().Dynamic((context, footer) => footer.Text(context.PageNumber == context.TotalPages
                    ? $"Poslední strana {context.PageNumber}"
                    : $"Strana {context.PageNumber} z {context.TotalPages}, pokračování"));
            }));

            texts.Should().HaveCount(3);
            texts[0].Should().Contain("Strana 1 z 3, pokračování");
            texts[1].Should().Contain("Strana 2 z 3, pokračování");
            texts[2].Should().Contain("Poslední strana 3");
        }

        /// <summary>Shows numbered lines from a range, as many as fit on a page, without any state of its own.</summary>
        private sealed class NumberedLines(int count, int perPage) : IDynamicComponent
        {
            public DynamicComponentComposeResult Compose(DynamicContext context)
            {
                var first = context.ComponentPageIndex * perPage;
                var last = Math.Min(count, first + perPage);

                return new DynamicComponentComposeResult
                {
                    Content = context.CreateElement(container => container.Column(column =>
                    {
                        for (var i = first; i < last; i++)
                            column.Item().Text($"Řádek {i + 1}");
                    })),
                    HasMoreContent = last < count
                };
            }
        }

        [Test]
        public void StatelessComponent_ContinuesOverPages_ByTheComponentPageIndex()
        {
            var texts = PageTexts(Create(page => page.Content().Dynamic(new NumberedLines(25, 10))));

            texts.Should().HaveCount(3);
            texts[0].Should().Contain("Řádek 1").And.Contain("Řádek 10").And.NotContain("Řádek 11");
            texts[1].Should().Contain("Řádek 11").And.Contain("Řádek 20").And.NotContain("Řádek 21");
            texts[2].Should().Contain("Řádek 21").And.Contain("Řádek 25");
        }

        [Test]
        public void OneInstance_CanBeUsedInSeveralPlacesAndDocuments()
        {
            var component = new NumberedLines(3, 10);

            IDocument Build() => Create(page => page.Content().Column(column =>
            {
                column.Item().Dynamic(component);
                column.Item().Text("—");
                column.Item().Dynamic(component);
            }));

            var first = PdfWriterScope.GenerateWithLitoPdf(Build());
            var second = PdfWriterScope.GenerateWithLitoPdf(Build());

            second.Should().Equal(first);
            using var pdf = PdfDocument.Open(first);
            pdf.GetPage(1).GetWords().Count(x => x.Text == "Řádek").Should().Be(6);
        }

        [Test]
        public void FunctionForm_StartsAgainWhenTheContentIsDrawnAgain()
        {
            // a header drawn on every page: the content ends on each page, so every page shows index 0
            var texts = PageTexts(Create(page =>
            {
                page.Header().Dynamic(context => new DynamicComponentComposeResult
                {
                    Content = context.CreateElement(x => x.Text($"Hlavička {context.PageNumber}, část {context.ComponentPageIndex}")),
                    HasMoreContent = false
                });
                page.Content().Column(column =>
                {
                    column.Item().Text("A");
                    column.Item().PageBreak();
                    column.Item().Text("B");
                });
            }));

            texts[0].Should().Contain("Hlavička 1, část 0");
            texts[1].Should().Contain("Hlavička 2, část 0");
        }

        [Test]
        public void StatefulComponent_StillWorks()
        {
            var texts = PageTexts(Create(page => page.Content().Dynamic(new CountingComponent())));

            texts.Should().HaveCount(2);
            texts[0].Should().Contain("Stav 0");
            texts[1].Should().Contain("Stav 1");
        }

        private sealed class CountingComponent : IDynamicComponent<int>
        {
            public int State { get; set; }

            public DynamicComponentComposeResult Compose(DynamicContext context)
            {
                var content = context.CreateElement(x => x.Text($"Stav {State}"));
                State++;

                return new DynamicComponentComposeResult { Content = content, HasMoreContent = State < 2 };
            }
        }
    }
}
