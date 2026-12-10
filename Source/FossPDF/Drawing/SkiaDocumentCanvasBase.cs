using System.Diagnostics.CodeAnalysis;
using System.IO;
using FossPDF.Infrastructure;
using SkiaSharp;

namespace FossPDF.Drawing
{
    internal class SkiaDocumentCanvasBase : SkiaCanvasBase
    {
        // Owned: created by the derived class for this canvas only, closed and disposed in EndDocument.
        // If EndDocument is never reached, SKDocument's own finalizer releases the native document.
        private SKDocument Document { get; }

        protected SkiaDocumentCanvasBase(SKDocument document)
        {
            Document = document;
        }

        public override void BeginDocument()
        {

        }

        [SuppressMessage("IDisposableAnalyzers.Correctness", "IDISP007:Don't dispose injected",
            Justification = "Ownership transfer: the document is not injected from outside, the derived PdfCanvas/XpsCanvas create it in their constructor solely for this canvas, which is its only owner.")]
        public override void EndDocument()
        {
            Canvas?.Dispose();

            Document.Close();
            Document.Dispose();
        }

        public override void BeginPage(Size size)
        {
            Canvas?.Dispose();
            Canvas = Document.BeginPage(size.Width, size.Height);
        }

        public override void EndPage()
        {
            Document.EndPage();
            Canvas?.Dispose();
            Canvas = null;
        }
    }
}
