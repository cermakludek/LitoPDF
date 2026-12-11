#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using AwesomeAssertions;
using LitoPDF.Drawing;
using LitoPDF.Drawing.Exceptions;
using LitoPDF.Elements;
using LitoPDF.Fluent;
using LitoPDF.Helpers;
using LitoPDF.Infrastructure;
using NUnit.Framework;

namespace LitoPDF.UnitTests
{
    /// <summary>
    /// Per-document settings, cancellation, the time limit and output to a stream without seeking (WI-07358).
    /// </summary>
    public class GenerationSettingsTests
    {
        private static readonly DateTime Fixed = new(2026, 12, 11, 8, 0, 0, DateTimeKind.Utc);

        private static Document Pages(int pages, Action<TextDescriptor>? footer = null) => Document.Create(document =>
        {
            for (var i = 0; i < pages; i++)
            {
                var number = i + 1;
                document.Page(page =>
                {
                    page.Size(PageSizes.A6);
                    page.Content().Text($"Page {number} of a test document");

                    if (footer != null)
                        page.Footer().Text(footer);
                });
            }
        }).WithMetadata(new DocumentMetadata { CreationDate = Fixed, ModifiedDate = Fixed });

        private const string Paragraph = "Lorem ipsum dolor sit amet, consectetur adipiscing elit, sed do eiusmod tempor incididunt ut labore et dolore magna aliqua. Ut enim ad minim veniam, quis nostrud exercitation ullamco laboris nisi ut aliquip ex ea commodo consequat.";

        // a text of the given number of paragraphs, flowing over many A6 pages
        private static Document LongText(int paragraphs) => Document.Create(document => document.Page(page =>
        {
            page.Size(PageSizes.A6);
            page.Margin(20);
            page.Content().Column(column =>
            {
                for (var i = 0; i < paragraphs; i++)
                    column.Item().Text(Paragraph);
            });
            page.Footer().Text(text =>
            {
                text.CurrentPageNumber();
                text.Span(" / ");
                text.TotalPages();
            });
        })).WithMetadata(new DocumentMetadata { CreationDate = Fixed, ModifiedDate = Fixed });

        [Test]
        public void CancelledToken_StopsBeforeTheFirstPage()
        {
            using var cancellation = new CancellationTokenSource();
            cancellation.Cancel();

            var act = () => Pages(3).GeneratePdf(cancellation.Token);

            act.Should().Throw<OperationCanceledException>();
        }

        [Test]
        public void TokenCancelledDuringGeneration_StopsAfterThePageBeingDrawn()
        {
            using var cancellation = new CancellationTokenSource();
            var complete = Pages(200).GeneratePdf();

            // the own writer writes every finished page to the stream: cancel once the first block has arrived
            var output = new CallbackStream(_ => cancellation.Cancel());
            var act = () => Pages(200).GeneratePdf(output, cancellation.Token);

            act.Should().Throw<OperationCanceledException>();
            output.Length.Should().BeGreaterThan(0).And.BeLessThan(complete.Length);
        }

        [Test]
        public void TimeLimit_ThrowsTimeoutException()
        {
            var settings = new DocumentSettings { Timeout = TimeSpan.FromMilliseconds(1), MaxPages = 100_000 };

            var act = () => LongText(3_000).GeneratePdf(settings);

            act.Should().Throw<TimeoutException>().WithMessage("*DocumentSettings.Timeout*");
        }

        [Test]
        public void PageLimitOfTheDocument_AllowsExactlyThatManyPages()
        {
            Pages(5).GeneratePdf(new DocumentSettings { MaxPages = 5 }, out var pages);
            pages.Should().Be(5);

            var act = () => Pages(5).GeneratePdf(new DocumentSettings { MaxPages = 4 });
            act.Should().Throw<DocumentLayoutException>().WithMessage("*4 pages*");
        }

        [Test]
        public void PageLimit_ComesFromTheMetadata_WhenTheCallGivesNone()
        {
            var document = Pages(5);
            var metadata = document.GetMetadata();
            metadata.Settings = new DocumentSettings { MaxPages = 2 };
            document.WithMetadata(metadata);

            var act = () => document.GeneratePdf();
            act.Should().Throw<DocumentLayoutException>();

            // a call's settings replace the document's
            document.GeneratePdf(new DocumentSettings { MaxPages = 10 }).Should().NotBeEmpty();
        }

        [Test]
        public void InvalidLimits_AreRefused()
        {
            var settings = new DocumentSettings();
            ((Action)(() => settings.MaxPages = 0)).Should().Throw<ArgumentOutOfRangeException>();
            ((Action)(() => settings.Timeout = TimeSpan.Zero)).Should().Throw<ArgumentOutOfRangeException>();
        }

        [Test]
        public void TwoThreadsWithDifferentSettings_DoNotInfluenceEachOther()
        {
            // one document refuses a character no font has, the other draws it; both run at once, many times
            var strict = new DocumentSettings { CheckIfAllTextGlyphsAreAvailable = true, MaxPages = 3 };
            var lenient = new DocumentSettings { CheckIfAllTextGlyphsAreAvailable = false, MaxPages = 1 };

            Document Kanji() => Document.Create(document => document.Page(page =>
            {
                page.Size(PageSizes.A6);
                page.Content().Text("Kanji: 漢");
            }));

            var results = new System.Collections.Concurrent.ConcurrentBag<string>();

            Parallel.For(0, 64, new ParallelOptions { MaxDegreeOfParallelism = 8 }, i =>
            {
                if (i % 2 == 0)
                {
                    try
                    {
                        Kanji().GeneratePdf(strict);
                        results.Add("strict generated");
                    }
                    catch (DocumentDrawingException)
                    {
                        results.Add("strict refused");
                    }

                    // the page limit of the strict settings (3) holds, whatever the other thread uses (1)
                    Pages(3).GeneratePdf(strict, out var pages);
                    results.Add($"strict pages {pages}");
                }
                else
                {
                    Kanji().GeneratePdf(lenient);
                    results.Add("lenient generated");
                }
            });

            results.Should().NotContain("strict generated");
            results.Count(x => x == "strict refused").Should().Be(32);
            results.Count(x => x == "strict pages 3").Should().Be(32);
            results.Count(x => x == "lenient generated").Should().Be(32);
            Settings.CheckIfAllTextGlyphsAreAvailable.Should().BeTrue("the static default is not touched");
        }

        [Test]
        public void StreamWithoutSeeking_GetsTheSameBytes()
        {
            var expected = LongText(40).GeneratePdf();

            var output = new CallbackStream(_ => { });
            LongText(40).GeneratePdf(output);

            output.ToArray().Should().Equal(expected);
            output.Writes.Should().BeLessThan(expected.Length / 1024, "small writes are gathered into blocks");
        }

        [Test]
        public void FilePath_ReplacesTheFileOnlyWhenTheDocumentIsComplete()
        {
            var directory = Path.Combine(Path.GetTempPath(), "litopdf-settings-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);

            try
            {
                var path = Path.Combine(directory, "out.pdf");
                File.WriteAllText(path, "previous");

                var act = () => Pages(5).GeneratePdf(path, new DocumentSettings { MaxPages = 2 });
                act.Should().Throw<DocumentLayoutException>();
                File.ReadAllText(path).Should().Be("previous");

                Pages(5).GeneratePdf(path);
                File.ReadAllBytes(path).Should().Equal(Pages(5).GeneratePdf());
                Directory.GetFiles(directory).Should().ContainSingle("no temporary file is left behind");
            }
            finally
            {
                Directory.Delete(directory, recursive: true);
            }
        }

        [Test]
        public void FontsOfTheDocument_AreUsedByThatDocument()
        {
            var font = File.ReadAllBytes(Path.Combine(TestContext.CurrentContext.TestDirectory, "Resources", "Fonts", "SourceSans3-Regular.otf"));
            var settings = new DocumentSettings { Fonts = [font] };

            var pdf = Document.Create(document => document.Page(page =>
            {
                page.Size(PageSizes.A6);
                page.Content().Text("Source Sans").FontFamily("Source Sans 3");
            })).GeneratePdf(settings);

            Encoding.Latin1.GetString(pdf).Should().Contain("+SourceSans3-Regular");
        }

        [Test]
        public void OnlyPageNumbersOfLaterPages_NeedTheCountingPass()
        {
            static Element Compose(Action<IDocumentContainer> handler)
            {
                var container = new DocumentContainer();
                handler(container);
                return container.Compose();
            }

            Element WithFooter(Action<TextDescriptor> footer) => Compose(document => document.Page(page =>
            {
                page.Content().Text("Content");
                page.Footer().Text(footer);
            }));

            Drawing.DocumentGenerator.DependsOnLaterPages(WithFooter(text => text.CurrentPageNumber())).Should().BeFalse();
            Drawing.DocumentGenerator.DependsOnLaterPages(WithFooter(text => text.TotalPages())).Should().BeTrue();
            Drawing.DocumentGenerator.DependsOnLaterPages(WithFooter(text => text.EndPageNumberOfSection("x"))).Should().BeTrue();

            // a page number inside an element embedded in text
            Drawing.DocumentGenerator.DependsOnLaterPages(WithFooter(text => text.Element().Text(inner => inner.TotalPages()))).Should().BeTrue();
        }

        [Test]
        public void OnePassAndTwoPassDocuments_GiveTheSameFirstPages()
        {
            // the same content with the current page number only (one pass) and with the total (two passes): the pages
            // differ only in the footer, so the page counts are equal
            Pages(4, text => text.CurrentPageNumber()).GeneratePdf(null, out var onePass);
            Pages(4, text => text.TotalPages()).GeneratePdf(null, out var twoPasses);

            onePass.Should().Be(4);
            twoPasses.Should().Be(4);
        }

        [Test]
        public void ManyDocumentsInParallel_DoNotGrowTheMemory()
        {
            static void Batch() => Parallel.For(0, 200, new ParallelOptions { MaxDegreeOfParallelism = 8 }, i =>
                (i % 3 == 0 ? LongText(8) : Pages(3, text => text.TotalPages())).GeneratePdf().Should().NotBeEmpty());

            Batch();
            var afterFirst = Live();

            Batch();
            Batch();
            var afterThird = Live();

            // nothing of a finished document stays (caches are per document); allow the runtime's own noise
            (afterThird - afterFirst).Should().BeLessThan(8 * 1024 * 1024);

            static long Live()
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
                return GC.GetTotalMemory(forceFullCollection: true);
            }
        }

        [Test]
        public void SharedImage_IsEncodedOncePerInstanceAndOptions()
        {
            using var bitmap = new SkiaSharp.SKBitmap(16, 16);
            bitmap.Erase(SkiaSharp.SKColors.CornflowerBlue);
            using var image = SkiaSharp.SKImage.FromBitmap(bitmap);

            var encodings = new System.Collections.Concurrent.ConcurrentBag<object>();
            Parallel.For(0, 32, _ => encodings.Add(global::LitoPDF.Pdf.Images.ImageEncoder.EncodeCached(image, allowCmyk: true, PdfCompression.Optimal)));

            encodings.Distinct().Should().ContainSingle("every document drawing the image shares one encoding");
            global::LitoPDF.Pdf.Images.ImageEncoder.EncodeCached(image, allowCmyk: true, PdfCompression.None)
                .Should().NotBeSameAs(encodings.First(), "other options give another encoding");
        }

        /// <summary>A write-only stream that cannot seek and calls back on every write.</summary>
        private sealed class CallbackStream(Action<int> onWrite) : Stream
        {
            private readonly MemoryStream _data = new();

            public int Writes { get; private set; }

            public override bool CanRead => false;
            public override bool CanSeek => false;
            public override bool CanWrite => true;
            public override long Length => _data.Length;

            public override long Position
            {
                get => throw new NotSupportedException();
                set => throw new NotSupportedException();
            }

            public byte[] ToArray() => _data.ToArray();

            public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));

            public override void Write(ReadOnlySpan<byte> buffer)
            {
                _data.Write(buffer);
                Writes++;
                onWrite(buffer.Length);
            }

            public override void Flush() { }
            public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
            public override void SetLength(long value) => throw new NotSupportedException();

            protected override void Dispose(bool disposing)
            {
                if (disposing)
                    _data.Dispose();

                base.Dispose(disposing);
            }
        }
    }
}
