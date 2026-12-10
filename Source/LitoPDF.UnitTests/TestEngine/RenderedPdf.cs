#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using LitoPDF.Fluent;
using LitoPDF.Infrastructure;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;

namespace LitoPDF.UnitTests.TestEngine
{
    /// <summary>
    /// A document rendered to real PDF bytes and read back with PdfPig, so tests can assert on what
    /// ended up on which page (text, positions, fonts) instead of on layout internals.
    /// </summary>
    internal sealed class RenderedPdf
    {
        public byte[] Bytes { get; }

        private RenderedPdf(byte[] bytes)
        {
            Bytes = bytes;
        }

        public static RenderedPdf Render(IDocument document) => new RenderedPdf(document.GeneratePdf());

        public static RenderedPdf Render(Action<IDocumentContainer> compose) => Render(Document.Create(compose));

        private IReadOnlyList<RenderedPage>? _pages;

        public int PageCount => Pages.Count;

        public IReadOnlyList<RenderedPage> Pages
        {
            get
            {
                if (_pages != null)
                    return _pages;

                using var pdf = PdfDocument.Open(Bytes);
                return _pages = pdf.GetPages().Select(RenderedPage.From).ToList();
            }
        }

        public IReadOnlyList<string> FontNames => Pages.SelectMany(x => x.Words).Select(x => x.FontName).Distinct().ToList();

        /// <summary>Raw PDF text (Latin-1), for inspecting the trailer, the Info dictionary etc.</summary>
        public string RawText => Encoding.Latin1.GetString(Bytes);
    }

    internal sealed class RenderedPage
    {
        public int Number { get; private init; }
        public double Width { get; private init; }
        public double Height { get; private init; }
        public IReadOnlyList<RenderedWord> Words { get; private init; } = Array.Empty<RenderedWord>();
        public int ImageCount { get; private init; }

        /// <summary>Words joined in reading order, lines split by newline.</summary>
        public string Text => string.Join("\n", Lines);

        /// <summary>Lines of words with the same baseline, top to bottom, left to right.</summary>
        public IReadOnlyList<string> Lines => Words
            .GroupBy(x => Math.Round(x.Baseline, 0))
            .OrderByDescending(x => x.Key)
            .Select(x => string.Join(" ", x.OrderBy(w => w.Left).Select(w => w.Text)))
            .ToList();

        public IEnumerable<RenderedWord> Find(string text) => Words.Where(x => x.Text == text);

        internal static RenderedPage From(Page page)
        {
            return new RenderedPage
            {
                Number = page.Number,
                Width = page.Width,
                Height = page.Height,
                ImageCount = page.GetImages().Count(),
                Words = page.GetWords().Select(w => new RenderedWord(
                    w.Text,
                    w.BoundingBox.Left,
                    w.BoundingBox.Right,
                    w.Letters.First().StartBaseLine.Y,
                    w.BoundingBox.Top,
                    w.Letters.FirstOrDefault()?.FontName ?? string.Empty)).ToList()
            };
        }
    }

    /// <summary>Word with PDF coordinates (points, origin bottom-left).</summary>
    internal sealed record RenderedWord(string Text, double Left, double Right, double Baseline, double Top, string FontName);
}
