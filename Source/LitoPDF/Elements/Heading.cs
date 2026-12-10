using System.Text;
using LitoPDF.Drawing.Exceptions;
using LitoPDF.Elements.Text;
using LitoPDF.Elements.Text.Items;
using LitoPDF.Infrastructure;

namespace LitoPDF.Elements
{
    /// <summary>
    /// A heading of level 1 to 6 (the standard structure types H1–H6 of ISO 32000-1 section 14.8.4.3, which tagged PDF will
    /// use) wrapping its content. With <see cref="Drawing.DocumentMetadata.BookmarksFromHeadings"/> (the default) every
    /// heading becomes an item of the document outline; its title is the explicit title or else the plain text of the
    /// heading's content.
    /// </summary>
    internal sealed class Heading : OutlineElement
    {
        public const int MinLevel = 1;
        public const int MaxLevel = 6;

        // Set by the fluent API when the element is created; null = the text of the content.
        public string? Title { get; set; }

        private string? ResolvedTitle { get; set; }

        protected override bool IsHeading => true;

        internal override void Draw(Size availableSpace)
        {
            // tagged PDF: the content is the heading element H1–H6 of its level (its text blocks add no paragraphs)
            var structure = Pdf.PdfDocumentCanvas.StructureOf(Canvas);
            var opened = structure != null && structure.Begin(this, Pdf.Tagging.StructureTypes.Heading(Level));

            base.Draw(availableSpace);

            if (opened)
                structure!.End();
        }

        protected override string GetTitle()
        {
            if (ResolvedTitle != null)
                return ResolvedTitle;

            var title = Title ?? OutlineElement.NormalizeTitle(CollectText(Child));

            if (title.Length == 0)
            {
                throw new DocumentComposeException(
                    $"A heading of level {Level} contains no text to use as its outline title. " +
                    "Give the title explicitly with Heading(level, title).");
            }

            return ResolvedTitle = title;
        }

        /// <summary>
        /// The text of the text blocks inside <paramref name="element"/> in document order: the spans of one text block joined
        /// as they are, text blocks separated by a space. Page numbers (their text depends on the page) and elements embedded
        /// in text are left out; so is the content of dynamic components, which exists only while they are drawn.
        /// </summary>
        internal static string CollectText(Element? element)
        {
            var builder = new StringBuilder();
            Collect(element);
            return builder.ToString();

            void Collect(Element? current)
            {
                if (current == null)
                    return;

                if (current is TextBlock textBlock)
                {
                    if (builder.Length > 0)
                        builder.Append(' ');

                    foreach (var item in textBlock.Items)
                    {
                        if (item is TextBlockSpan span and not TextBlockPageNumber)
                            builder.Append(span.Text);
                    }

                    return;
                }

                foreach (var child in current.GetChildren())
                    Collect(child);
            }
        }
    }
}
