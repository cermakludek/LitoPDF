using System;
using System.Collections.Generic;
using LitoPDF.Drawing;
using LitoPDF.Infrastructure;
using LitoPDF.Helpers;

namespace LitoPDF.Fluent
{
    public class Document : IDocument
    {
        static Document()
        {
            NativeDependencyCompatibilityChecker.Test();
        }
        
        private Action<IDocumentContainer> ContentSource { get; }
        private DocumentMetadata Metadata { get; set; } = DocumentMetadata.Default;

        private Document(Action<IDocumentContainer> contentSource)
        {
            ContentSource = contentSource;
        }
        
        public static Document Create(Action<IDocumentContainer> handler)
        {
            return new Document(handler);
        }

        /// <summary>
        /// Starts a merge of whole documents into one PDF, in the given order (WI-07357). Add existing PDFs, page
        /// selections, layers and encryption on the returned <see cref="PdfMerge"/>, then call <c>GeneratePdf</c>.
        /// </summary>
        public static PdfMerge Merge(params IDocument[] documents)
        {
            var merge = PdfMerge.Create();
            foreach (var document in documents)
                merge.Add(document);
            return merge;
        }

        /// <summary>Starts a merge of whole existing PDFs into one, in the given order (WI-07357); see <see cref="PdfMerge"/>.</summary>
        public static PdfMerge Merge(params PdfSource[] sources)
        {
            var merge = PdfMerge.Create();
            foreach (var source in sources)
                merge.Add(source);
            return merge;
        }

        public Document WithMetadata(DocumentMetadata metadata)
        {
            Metadata = metadata ?? Metadata;
            return this;
        }
        
        #region IDocument

        public DocumentMetadata GetMetadata() => Metadata;
        public void Compose(IDocumentContainer container) => ContentSource(container);

        #endregion
    }
}
