using System;
using System.IO;
using System.Threading.Tasks;
using AwesomeAssertions;
using LitoPDF.Drawing;
using LitoPDF.Fluent;
using LitoPDF.Helpers;
using LitoPDF.Infrastructure;
using NUnit.Framework;

namespace LitoPDF.UnitTests
{
    /// <summary>
    /// FossPDF issue #8: the second document generated without a subset callback crashed the process with an
    /// AccessViolationException in FontStyleSet.Match, because the first document had disposed the font style sets
    /// it shares with the global FontManager. A document may dispose and change only the font objects it created.
    /// </summary>
    [NonParallelizable]
    public class RepeatedGenerationTests
    {
        [SetUp]
        [TearDown]
        public void RemoveSubsetCallback()
        {
            FontManager.RegisterSubsetCallback(null!);
        }

        private static IDocument CreateDocument(int number)
        {
            return Document.Create(container =>
            {
                container.Page(page =>
                {
                    page.Size(PageSizes.A6);

                    page.Content().Column(column =>
                    {
                        column.Item().Text($"Title: document {number}");
                        column.Item().Text("Description: bold and italic").Bold().Italic();
                        column.Item().Text("Light text").Light();
                        column.Item().Text(text => text.CurrentPageNumber());
                    });
                });
            });
        }

        private static void RunFinalizers()
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
        }

        private static int SharedLatoTypefaceCount()
        {
            return FontManager.MakeDocumentSpecific().StyleSets["Lato"].Count;
        }

        private static Stream OpenLatoRegular()
        {
            return typeof(FontManager).Assembly.GetManifestResourceStream("LitoPDF.Resources.DefaultFont.Lato-Regular.ttf")
                   ?? throw new InvalidOperationException("The default font resource is missing.");
        }

        [Test]
        public void ManyDocumentsWithoutSubsetCallback()
        {
            for (var i = 0; i < 10; i++)
            {
                CreateDocument(i).GeneratePdf().Should().NotBeEmpty();
                CreateDocument(i).GenerateImages().Should().NotBeEmpty();

                // native objects a document left to the finalizers are released before the next document
                RunFinalizers();
            }
        }

        [Test]
        public void ManyDocumentsInParallelWithoutSubsetCallback()
        {
            Parallel.For(0, 40, i => CreateDocument(i).GeneratePdf().Should().NotBeEmpty());
        }

        [Test]
        public void FontRegisteredByDocumentDoesNotChangeSharedFonts()
        {
            var sharedTypefaces = SharedLatoTypefaceCount();

            // a callback that registers a font for the document without clearing the document's caches first:
            // the document must extend the shared "Lato" set, not add its typeface to it
            FontManager.RegisterSubsetCallback((fontManager, _) =>
            {
                using var stream = OpenLatoRegular();
                fontManager.RegisterFont(stream);
            });

            CreateDocument(0).GeneratePdf().Should().NotBeEmpty();
            SharedLatoTypefaceCount().Should().Be(sharedTypefaces);

            // the document disposed its own typeface; the next documents use only the shared ones
            FontManager.RegisterSubsetCallback(null!);
            RunFinalizers();

            for (var i = 1; i < 5; i++)
                CreateDocument(i).GeneratePdf().Should().NotBeEmpty();
        }

        [Test]
        public void DocumentWithoutSubsetCallbackAfterDocumentsWithIt()
        {
            // like the built-in subsetting: clear the document's caches, then register the replacement fonts
            FontManager.RegisterSubsetCallback((fontManager, _) =>
            {
                fontManager.ClearCacheReadyForSubsets();

                using var stream = OpenLatoRegular();
                fontManager.RegisterFont(stream);
            });

            for (var i = 0; i < 3; i++)
                CreateDocument(i).GeneratePdf().Should().NotBeEmpty();

            FontManager.RegisterSubsetCallback(null!);
            RunFinalizers();

            for (var i = 0; i < 3; i++)
                CreateDocument(i).GeneratePdf().Should().NotBeEmpty();
        }
    }
}
