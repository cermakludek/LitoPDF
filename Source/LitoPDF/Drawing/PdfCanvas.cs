using System;
using System.IO;
using LitoPDF.Drawing.Exceptions;
using LitoPDF.Helpers;
using SkiaSharp;

namespace LitoPDF.Drawing
{
    internal class PdfCanvas : SkiaDocumentCanvasBase
    {
        private readonly Stream _target;
        private readonly Func<byte[]> _readBuffer;
        private readonly DocumentMetadata _metadata;

        public PdfCanvas(Stream stream, DocumentMetadata documentMetadata)
            : this(stream, new MemoryStream(), documentMetadata)
        {

        }

        // The PDF is first written to a buffer, so the dates of the Info dictionary can be corrected
        // before the bytes reach the caller's stream (see PdfDate).
        private PdfCanvas(Stream target, MemoryStream buffer, DocumentMetadata documentMetadata)
            : base(CreatePdf(buffer, documentMetadata))
        {
            _target = target;
            _readBuffer = buffer.ToArray;
            _metadata = documentMetadata;
        }

        public override void EndDocument()
        {
            base.EndDocument();

            var pdf = PdfDate.PatchInfoDates(_readBuffer(), _metadata.CreationDate, _metadata.ModifiedDate);
            _target.Write(pdf, 0, pdf.Length);
        }

        private static SKDocument CreatePdf(Stream stream, DocumentMetadata documentMetadata)
        {
            try
            {
                return SKDocument.CreatePdf(stream, MapMetadata(documentMetadata));
            }
            catch (TypeInitializationException exception)
            {
                throw new InitializationException("PDF", exception);
            }
        }

        private static SKDocumentPdfMetadata MapMetadata(DocumentMetadata metadata)
        {
            // an attachment left out silently would lose e.g. the structured data of an e-invoice
            if (metadata.Attachments is { Count: > 0 })
                throw new NotSupportedException("The SkiaSharp PDF writer cannot embed attachments. Use Settings.PdfWriter = PdfWriter.LitoPdf.");

            return new SKDocumentPdfMetadata
            {
                Title = metadata.Title,
                Author = metadata.Author,
                Subject = metadata.Subject,
                Keywords = metadata.Keywords,
                Creator = metadata.Creator,
                Producer = metadata.Producer,

                // Only the wall-clock fields matter here; the offset Skia appends is corrected in PdfDate.
                Creation = PdfDate.ToDateTimeOffset(metadata.CreationDate).UtcDateTime,
                Modified = PdfDate.ToDateTimeOffset(metadata.ModifiedDate).UtcDateTime,

                RasterDpi = metadata.RasterDpi,
                EncodingQuality = metadata.ImageQuality,
                PdfA = SkiaPdfA(metadata.EffectiveConformance)
            };
        }

        /// <summary>
        /// Skia's PDF/A flag writes the identification of PDF/A-2b; other levels need LitoPDF's own writer.
        /// </summary>
        private static bool SkiaPdfA(PdfConformance conformance) => conformance switch
        {
            PdfConformance.None => false,
            PdfConformance.PdfA2b => true,
            _ => throw new NotSupportedException(
                $"The SkiaSharp PDF writer supports only PDF/A-2b, not {conformance}. Use Settings.PdfWriter = PdfWriter.LitoPdf.")
        };
    }
}
