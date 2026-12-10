using System;
using LitoPDF.Elements;
using LitoPDF.Infrastructure;

namespace LitoPDF.Fluent
{
    /// <summary>
    /// Document outline (bookmarks): explicit bookmarks and semantic headings.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Each outline item points to the top-left corner of its element on the first page where the element is drawn. Items
    /// are ordered as they are drawn, and their levels make the hierarchy: an item nests under the nearest preceding item of
    /// a lower level (a level-3 item after a level-1 item is its child even without a level-2 item between them).
    /// </para>
    /// <para>
    /// An element drawn more than once, e.g. in a page header repeated on every page or continuing over several pages, adds
    /// a single item (its first occurrence). Elements created anew for every page by a dynamic component add an item each
    /// time they are drawn.
    /// </para>
    /// <para>
    /// Outlines are written by LitoPDF's own PDF writer (<see cref="PdfWriter.LitoPdf"/>, the default). The SkiaSharp writer
    /// (<see cref="PdfWriter.Skia"/>), images, SVG and XPS ignore bookmarks and headings; the content is drawn unchanged.
    /// </para>
    /// </remarks>
    public static class OutlineExtensions
    {
        /// <summary>
        /// Adds an item with the given <paramref name="title"/> to the document outline, pointing to where this container is
        /// drawn. <paramref name="level"/> 1 is the top level. Bookmarks are written regardless of
        /// <see cref="Drawing.DocumentMetadata.BookmarksFromHeadings"/>.
        /// </summary>
        /// <exception cref="ArgumentException">The title is empty or consists of whitespace only.</exception>
        /// <exception cref="ArgumentOutOfRangeException">The level is less than 1.</exception>
        public static IContainer Bookmark(this IContainer element, string title, int level = 1)
        {
            ArgumentNullException.ThrowIfNull(title);
            var normalized = OutlineElement.NormalizeTitle(title);

            if (normalized.Length == 0)
                throw new ArgumentException("The bookmark title cannot be empty.", nameof(title));

            ArgumentOutOfRangeException.ThrowIfLessThan(level, 1);

            return element.Element(new Bookmark
            {
                Title = normalized,
                Level = level
            });
        }

        /// <summary>
        /// Marks the content of this container as a heading of the given <paramref name="level"/> (1 to 6, the standard
        /// structure types H1 to H6 of tagged PDF). With <see cref="Drawing.DocumentMetadata.BookmarksFromHeadings"/> (the
        /// default) the heading becomes an item of the document outline at its level, titled with the plain text of its
        /// content (the text of its text blocks; page numbers and elements embedded in text are left out).
        /// The heading only describes its content: it does not change its look.
        /// </summary>
        /// <remarks>Drawing fails with a <see cref="Drawing.Exceptions.DocumentDrawingException"/> when the content has no
        /// text; use <see cref="Heading(IContainer, int, string)"/> then.</remarks>
        /// <exception cref="ArgumentOutOfRangeException">The level is outside 1 to 6.</exception>
        public static IContainer Heading(this IContainer element, int level)
        {
            ValidateHeadingLevel(level);

            return element.Element(new Heading
            {
                Level = level
            });
        }

        /// <summary>
        /// Marks the content of this container as a heading of the given <paramref name="level"/> (1 to 6) with an explicit
        /// outline <paramref name="title"/>, for a heading whose content has no text (an image) or whose bookmark should read
        /// differently from the text.
        /// </summary>
        /// <exception cref="ArgumentException">The title is empty or consists of whitespace only.</exception>
        /// <exception cref="ArgumentOutOfRangeException">The level is outside 1 to 6.</exception>
        public static IContainer Heading(this IContainer element, int level, string title)
        {
            ValidateHeadingLevel(level);
            ArgumentNullException.ThrowIfNull(title);
            var normalized = OutlineElement.NormalizeTitle(title);

            if (normalized.Length == 0)
                throw new ArgumentException("The heading title cannot be empty.", nameof(title));

            return element.Element(new Heading
            {
                Level = level,
                Title = normalized
            });
        }

        private static void ValidateHeadingLevel(int level)
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(level, Elements.Heading.MinLevel);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(level, Elements.Heading.MaxLevel);
        }
    }
}
