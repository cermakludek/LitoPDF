#nullable enable
using System;
using AwesomeAssertions;
using LitoPDF.Drawing;
using LitoPDF.Fluent;
using LitoPDF.Helpers;
using LitoPDF.Infrastructure;
using LitoPDF.UnitTests.TestEngine;
using NUnit.Framework;

namespace LitoPDF.UnitTests
{
    [TestFixture]
    public class DeterminismTests
    {
        private static DocumentMetadata FixedMetadata() => new DocumentMetadata
        {
            Title = "Determinism",
            Author = "Tests",
            CreationDate = new DateTime(2026, 12, 10, 13, 5, 9, DateTimeKind.Utc),
            ModifiedDate = new DateTime(2026, 12, 10, 13, 5, 9, DateTimeKind.Utc)
        };

        private static IDocument CreateDocument(DocumentMetadata? metadata = null) => Document
            .Create(document => document.Page(page =>
            {
                page.Size(PageSizes.A5);
                page.Margin(20);
                page.Header().Text("Header");
                page.Content().Column(column =>
                {
                    for (var i = 1; i <= 40; i++)
                        column.Item().Text($"Row number {i} with some text to fill the page");
                });
                page.Footer().Text(text =>
                {
                    text.Span("Page ");
                    text.CurrentPageNumber();
                    text.Span(" of ");
                    text.TotalPages();
                });
            }))
            .WithMetadata(metadata ?? FixedMetadata());

        [Test]
        public void SameDocumentWithFixedMetadata_GivesIdenticalBytes()
        {
            var first = CreateDocument().GeneratePdf();
            var second = CreateDocument().GeneratePdf();

            second.Should().Equal(first);
        }

        [Test]
        public void SameDocumentInstance_GeneratedTwice_GivesIdenticalBytes()
        {
            var document = CreateDocument();

            document.GeneratePdf().Should().Equal(document.GeneratePdf());
        }

        [Test]
        public void DifferentCreationDate_ChangesTheOutput()
        {
            var changed = CreateDocument(new DocumentMetadata
            {
                Title = "Determinism",
                Author = "Tests",
                CreationDate = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc),
                ModifiedDate = new DateTime(2026, 12, 10, 13, 5, 9, DateTimeKind.Utc)
            }).GeneratePdf();

            changed.Should().NotEqual(CreateDocument().GeneratePdf());
        }
    }
}
