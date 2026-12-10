namespace LitoPDF.Drawing
{
    /// <summary>
    /// Accessibility of the PDF written by LitoPDF's own writer (<see cref="LitoPDF.PdfWriter.LitoPdf"/>): whether the
    /// document is tagged (has a logical structure tree, ISO 32000-1 section 14.8) and whether it declares PDF/UA-1
    /// (ISO 14289-1). Ignored by the SkiaSharp writer, images, SVG and XPS.
    /// </summary>
    /// <remarks>
    /// A tagged document describes its content for assistive technology and for reflow: text blocks become paragraphs,
    /// headings become H1–H6, tables become tables with header cells, images become figures with their alternative text,
    /// links become links, and page headers, footers, backgrounds, borders and lines are marked as artifacts (not part of
    /// the content). See <see cref="Fluent.SemanticExtensions"/> for the calls that add meaning the layout cannot infer.
    /// Tagging is independent of <see cref="DocumentMetadata.PdfA"/>; a PDF/A level "a" implies it.
    /// </remarks>
    public enum PdfAccessibility
    {
        /// <summary>No structure tree; the output is the same as without any semantic calls. The default.</summary>
        None,

        /// <summary>A tagged PDF: structure tree, marked content and artifacts, <c>/MarkInfo</c>. No PDF/UA requirements are enforced.</summary>
        Tagged,

        /// <summary>
        /// A tagged PDF that declares conformance to PDF/UA-1 (ISO 14289-1). The writer enforces what it can check: the
        /// document needs a <see cref="DocumentMetadata.Title"/>, and every image needs an alternative text
        /// (<see cref="Fluent.SemanticExtensions.AlternativeText"/>) or must be marked as decorative
        /// (<see cref="Fluent.SemanticExtensions.Decorative"/>); otherwise generation fails.
        /// </summary>
        PdfUA1,
    }
}
