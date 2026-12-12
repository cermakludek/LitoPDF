using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using LitoPDF.Drawing;
using LitoPDF.Infrastructure;

namespace LitoPDF.Fluent
{
    public static class GenerateExtensions
    {
        #region PDF
        
        public static byte[] GeneratePdf(this IDocument document)
        {
            return document.GeneratePdf(out var _);
        }

        public static byte[] GeneratePdf(this IDocument document, out int totalPages)
        {
            return document.GeneratePdf(null, out totalPages);
        }

        /// <summary>
        /// Generates the PDF into memory with the given settings (null: the document's own, <see cref="DocumentMetadata.Settings"/>)
        /// and stops with an <see cref="OperationCanceledException"/> when <paramref name="cancellationToken"/> is cancelled
        /// (checked once per page) or with a <see cref="TimeoutException"/> after <see cref="DocumentSettings.Timeout"/>.
        /// </summary>
        public static byte[] GeneratePdf(this IDocument document, DocumentSettings? settings, CancellationToken cancellationToken = default)
        {
            return document.GeneratePdf(settings, out _, cancellationToken);
        }

        /// <inheritdoc cref="GeneratePdf(IDocument, DocumentSettings, CancellationToken)"/>
        public static byte[] GeneratePdf(this IDocument document, CancellationToken cancellationToken)
        {
            return document.GeneratePdf(null, out _, cancellationToken);
        }

        /// <inheritdoc cref="GeneratePdf(IDocument, DocumentSettings, CancellationToken)"/>
        public static byte[] GeneratePdf(this IDocument document, DocumentSettings? settings, out int totalPages, CancellationToken cancellationToken = default)
        {
            using var stream = new MemoryStream();
            totalPages = DocumentGenerator.GeneratePdf(stream, document, settings, cancellationToken);
            return stream.ToArray();
        }

        /// <summary>
        /// Writes the PDF to a file. With LitoPDF's own writer the pages go to the file as they are finished (into a temporary
        /// file next to it, which replaces <paramref name="filePath"/> only when the document is complete, so a failed
        /// generation leaves an existing file as it was).
        /// </summary>
        public static void GeneratePdf(this IDocument document, string filePath)
        {
            document.GeneratePdf(filePath, null);
        }

        /// <inheritdoc cref="GeneratePdf(IDocument, string)"/>
        public static void GeneratePdf(this IDocument document, string filePath, DocumentSettings? settings, CancellationToken cancellationToken = default)
        {
            var fullPath = Path.GetFullPath(filePath);
            var temporaryPath = Path.Combine(Path.GetDirectoryName(fullPath) ?? ".", $".{Path.GetFileName(fullPath)}.{Guid.NewGuid():N}.tmp");

            try
            {
                using (var stream = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, bufferSize: 1))
                    DocumentGenerator.GeneratePdf(stream, document, settings, cancellationToken);

                File.Move(temporaryPath, fullPath, overwrite: true);
            }
            finally
            {
                if (File.Exists(temporaryPath))
                    File.Delete(temporaryPath);
            }
        }

        /// <summary>
        /// Writes the PDF to <paramref name="stream"/>. LitoPDF's own writer (the default) writes the pages as they are
        /// finished and only appends, so the stream needs no seeking (a network response, a blob upload); it is not closed.
        /// When the generation fails, what was written so far stays in the stream. The SkiaSharp writer needs a seekable stream.
        /// </summary>
        public static void GeneratePdf(this IDocument document, Stream stream)
        {
            document.GeneratePdf(stream, null);
        }

        /// <inheritdoc cref="GeneratePdf(IDocument, Stream)"/>
        public static void GeneratePdf(this IDocument document, Stream stream, CancellationToken cancellationToken)
        {
            document.GeneratePdf(stream, null, cancellationToken);
        }

        /// <inheritdoc cref="GeneratePdf(IDocument, Stream)"/>
        public static int GeneratePdf(this IDocument document, Stream stream, DocumentSettings? settings, CancellationToken cancellationToken = default)
        {
            return DocumentGenerator.GeneratePdf(stream, document, settings, cancellationToken);
        }

        #endregion

        #region Positions

        /// <summary>
        /// Lays the document out without writing any output and returns where the elements marked with
        /// <c>CapturePosition(id)</c> were placed: one <see cref="ElementPosition"/> per page an element is drawn on, in
        /// drawing order. The layout is the one <c>GeneratePdf</c> produces with the same settings, so the positions can be
        /// used to build a table of contents (generate twice) or to place fields or stamps into the PDF afterwards.
        /// </summary>
        public static IReadOnlyList<ElementPosition> GetPositions(this IDocument document, DocumentSettings? settings = null)
        {
            return DocumentGenerator.GetPositions(document, settings);
        }

        #endregion

        #region XPS
        
        public static byte[] GenerateXps(this IDocument document)
        {
            using var stream = new MemoryStream();
            document.GenerateXps(stream);
            return stream.ToArray();
        }
        
        public static void GenerateXps(this IDocument document, string filePath)
        {
            using var stream = new FileStream(filePath, FileMode.Create);
            document.GenerateXps(stream);
        }

        public static void GenerateXps(this IDocument document, Stream stream)
        {
            DocumentGenerator.GenerateXps(stream, document);
        }
        
        #endregion

        #region Images

        public static IEnumerable<byte[]> GenerateImages(this IDocument document)
        {
            return DocumentGenerator.GenerateImages(document);
        }
        
        /// <param name="document">The document to render.</param>
        /// <param name="filePath">Method should return fileName for given index</param>
        public static void GenerateImages(this IDocument document, Func<int, string> filePath)
        {
            var index = 0;
            
            foreach (var imageData in document.GenerateImages())
            {
                var path = filePath(index);
                
                if (File.Exists(path))
                    File.Delete(path);
                
                File.WriteAllBytes(path, imageData);
                index++;
            }
        }

        #endregion

        #region SVG

        public static IEnumerable<string> GenerateSvg(this IDocument document)
        {
            return DocumentGenerator.GenerateSvg(document);
        }

        /// <param name="document">The document to render.</param>
        /// <param name="filePath">Method should return fileName for given index</param>
        public static void GenerateSvg(this IDocument document, Func<int, string> filePath)
        {
            var index = 0;

            foreach (var svgString in document.GenerateSvg())
            {
                var path = filePath(index);

                if (File.Exists(path))
                    File.Delete(path);

                File.WriteAllText(path, svgString);
                index++;
            }
        }

        #endregion
    }
}