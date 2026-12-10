#nullable enable
using System;
using System.IO;
using LitoPDF.Fluent;
using LitoPDF.Infrastructure;
using NUnit.Framework;

namespace LitoPDF.UnitTests.Pdf
{
    /// <summary>Selects the PDF writer for the duration of a test and restores the previous one.</summary>
    internal sealed class PdfWriterScope : IDisposable
    {
        private readonly PdfWriter _previous;

        private PdfWriterScope(PdfWriter writer)
        {
            _previous = Settings.PdfWriter;
            Settings.PdfWriter = writer;
        }

        public static PdfWriterScope Use(PdfWriter writer) => new(writer);

        public void Dispose() => Settings.PdfWriter = _previous;

        /// <summary>Generates the document with LitoPDF's own writer.</summary>
        public static byte[] GenerateWithLitoPdf(IDocument document)
        {
            using var _ = Use(PdfWriter.LitoPdf);
            return document.GeneratePdf();
        }

        /// <summary>
        /// Keeps a generated PDF in the test output folder (<c>litopdf-writer/</c>), so the external validators can check it:
        /// <c>pwsh scripts/validate-pdfs.ps1 -PdfDir &lt;bin&gt;/litopdf-writer</c>.
        /// </summary>
        public static void Keep(string name, byte[] pdf)
        {
            var directory = Path.Combine(TestContext.CurrentContext.WorkDirectory, "litopdf-writer");
            Directory.CreateDirectory(directory);
            File.WriteAllBytes(Path.Combine(directory, name + ".pdf"), pdf);
        }
    }
}
