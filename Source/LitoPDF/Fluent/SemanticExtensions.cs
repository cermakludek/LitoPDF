using System;
using LitoPDF.Elements;
using LitoPDF.Infrastructure;
using LitoPDF.Pdf.Tagging;

namespace LitoPDF.Fluent
{
    /// <summary>
    /// Semantics of the content for tagged PDF and PDF/UA (<see cref="Drawing.DocumentMetadata.Accessibility"/>): lists,
    /// paragraphs, alternative texts of images and decorative content. The calls only describe content; they never change
    /// its look, and without tagging they have no effect on the output.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Most of the structure is inferred from the layout without any call: every text block becomes a paragraph
    /// (<c>P</c>), <see cref="OutlineExtensions.Heading(IContainer, int)"/> a heading <c>H1</c>–<c>H6</c>, a table a
    /// <c>Table</c> with its header rows as <c>THead</c> (header cells <c>TH</c> with a column scope), body rows as
    /// <c>TBody</c> and footer rows as <c>TFoot</c>, an image a <c>Figure</c>, a hyperlink or section link a <c>Link</c>.
    /// Reading order is the logical order of the layout. Artifacts (not read as content): page headers and footers, the
    /// page background and foreground layers (watermarks) and other non-primary layers, backgrounds, borders, lines and
    /// underlines, a table header or a decoration repeated on the following pages, and the content of
    /// <see cref="Decorative"/>.
    /// </para>
    /// <para>
    /// The calls are needed for what the layout cannot tell: alternative texts of images and drawings, decorative images,
    /// and lists (a list is laid out as rows or columns like anything else).
    /// </para>
    /// </remarks>
    public static class SemanticExtensions
    {
        /// <summary>
        /// Describes the content of this container as one figure with the given alternative text (<c>Figure</c> with
        /// <c>/Alt</c>): an image, a <c>Canvas</c> drawing, a chart composed of elements, a logo. A screen reader reads the
        /// text instead of the content; text inside the container is part of the figure.
        /// </summary>
        /// <exception cref="ArgumentException">The text is empty or consists of whitespace only.</exception>
        public static IContainer AlternativeText(this IContainer element, string text)
        {
            ArgumentNullException.ThrowIfNull(text);

            if (string.IsNullOrWhiteSpace(text))
                throw new ArgumentException("The alternative text cannot be empty; mark content without meaning with Decorative().", nameof(text));

            return element.Element(new StructureElement
            {
                Type = StructureType.Figure,
                AlternativeText = text.Trim()
            });
        }

        /// <summary>
        /// Marks the content of this container as decoration (an artifact): assistive technology skips it. Use it for
        /// images and drawings without meaning, ornaments, repeated graphics. Links inside stay reachable.
        /// </summary>
        public static IContainer Decorative(this IContainer element)
        {
            return element.Element(new ArtifactElement
            {
                Kind = ArtifactKind.Plain
            });
        }

        /// <summary>
        /// Groups the content of this container into one paragraph (<c>P</c>): the text blocks inside are its text instead
        /// of separate paragraphs. Not needed for a single text block, which is a paragraph by itself.
        /// </summary>
        public static IContainer Paragraph(this IContainer element)
        {
            return element.Element(new StructureElement { Type = StructureType.P });
        }

        /// <summary>
        /// Marks the content of this container as a list (<c>L</c>). Its items are the containers marked with
        /// <see cref="ListItem"/> inside it.
        /// </summary>
        public static IContainer List(this IContainer element)
        {
            return element.Element(new StructureElement { Type = StructureType.L });
        }

        /// <summary>
        /// Marks the content of this container as an item of the enclosing <see cref="List"/> (<c>LI</c>). Mark the bullet
        /// or number with <see cref="ListLabel"/>; the rest of the item is its body (<c>LBody</c>), or mark the body
        /// explicitly with <see cref="ListBody"/>.
        /// </summary>
        /// <example>
        /// <code>
        /// column.Item().List().Column(list =>
        /// {
        ///     foreach (var line in lines)
        ///         list.Item().ListItem().Row(row =>
        ///         {
        ///             row.ConstantItem(12).ListLabel().Text("•");
        ///             row.RelativeItem().Text(line);
        ///         });
        /// });
        /// </code>
        /// </example>
        public static IContainer ListItem(this IContainer element)
        {
            return element.Element(new StructureElement { Type = StructureType.LI });
        }

        /// <summary>Marks the content of this container as the label of a list item (<c>Lbl</c>): its bullet, number or letter.</summary>
        public static IContainer ListLabel(this IContainer element)
        {
            return element.Element(new StructureElement { Type = StructureType.Lbl });
        }

        /// <summary>Marks the content of this container as the body of a list item (<c>LBody</c>).</summary>
        public static IContainer ListBody(this IContainer element)
        {
            return element.Element(new StructureElement { Type = StructureType.LBody });
        }
    }
}
