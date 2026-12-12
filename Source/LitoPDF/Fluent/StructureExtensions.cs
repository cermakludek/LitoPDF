using System;
using LitoPDF.Elements;
using LitoPDF.Helpers;
using LitoPDF.Infrastructure;

namespace LitoPDF.Fluent
{
    /// <summary>Configures a <see cref="StructureExtensions.MultiColumn"/> element.</summary>
    public sealed class MultiColumnDescriptor
    {
        internal MultiColumnElement Element { get; } = new();
        internal Container ContentContainer { get; } = new();
        private bool _contentTaken;

        /// <summary>The number of columns, at least 1 (default 2).</summary>
        public void Columns(int count = 2)
        {
            if (count < 1)
                throw new ArgumentOutOfRangeException(nameof(count), count, "A multi-column element needs at least one column.");

            Element.ColumnCount = count;
        }

        /// <summary>The gap between two columns (default 0).</summary>
        public void Spacing(float value, Unit unit = Unit.Point)
        {
            var points = value.ToPoints(unit);

            if (points < 0)
                throw new ArgumentOutOfRangeException(nameof(value), value, "The spacing must not be negative.");

            Element.Spacing = points;
        }

        /// <summary>
        /// A vertical line in the middle of the gap between two columns that both have content on the page, as tall as the
        /// longest column of the page. Give the columns a spacing at least as wide as the line.
        /// </summary>
        public void Divider(float thickness = 1, string color = Colors.Black)
        {
            if (thickness <= 0)
                throw new ArgumentOutOfRangeException(nameof(thickness), thickness, "The divider must be thicker than zero.");

            ColorValidator.Validate(color);
            Element.DividerThickness = thickness;
            Element.DividerColor = color;
        }

        /// <summary>
        /// Balanced filling: on the page where the content ends, the columns get the smallest equal height that still holds
        /// the rest of the content. Without it (the default) the columns are filled one after another, each to the bottom
        /// of the page.
        /// </summary>
        public void Balanced(bool balanced = true)
        {
            Element.Balanced = balanced;
        }

        /// <summary>The content that flows through the columns.</summary>
        public IContainer Content()
        {
            if (_contentTaken)
                throw new InvalidOperationException("The content of a multi-column element is set once.");

            _contentTaken = true;
            return ContentContainer;
        }
    }

    /// <summary>Elements that structure content: multiple columns, lazy content, z-index and position capture.</summary>
    public static class StructureExtensions
    {
        /// <summary>
        /// Flows content through several columns per page (newspaper columns) and continues on the next page. The columns
        /// are filled one after another; <see cref="MultiColumnDescriptor.Balanced"/> evens them out on the last page.
        /// </summary>
        /// <remarks>
        /// <paramref name="handler"/> is called twice: LitoPDF keeps a second copy of the content to find out how much of it
        /// fits into each column before drawing (layout is otherwise free of side effects). The handler must build the same
        /// content both times; create a stateful dynamic component inside the handler, not outside it.
        /// </remarks>
        public static void MultiColumn(this IContainer element, Action<MultiColumnDescriptor> handler)
        {
            ArgumentNullException.ThrowIfNull(handler);

            var descriptor = new MultiColumnDescriptor();
            handler(descriptor);

            var probe = new MultiColumnDescriptor();
            handler(probe);

            var multiColumn = descriptor.Element;
            multiColumn.Content = descriptor.ContentContainer;
            multiColumn.Probe = probe.ContentContainer;
            element.Element(multiColumn);
        }

        /// <summary>
        /// Content composed only when the layout reaches it and released once it is drawn completely, so a very large
        /// document need not hold the elements of all its pages at once (e.g. a long table split into chunks of a few
        /// hundred rows, each chunk lazy). The output is the same as with the content composed up front.
        /// </summary>
        /// <remarks>
        /// <paramref name="content"/> is called at least once per layout pass, and again whenever the content is drawn
        /// again (a repeated header): it must build the same content every time. A page number of a later page (the total,
        /// a section's pages) inside lazy content needs the document to count its pages first, e.g. "page X of Y" in the
        /// footer.
        /// </remarks>
        public static void Lazy(this IContainer element, Action<IContainer> content)
        {
            ArgumentNullException.ThrowIfNull(content);
            element.Element(new LazyElement { Handler = content });
        }

        /// <summary>
        /// Paints the content after its siblings with a lower z-index and before those with a higher one (default 0;
        /// siblings with the same z-index keep their order). Siblings are the items of the nearest column, row, layers or
        /// table; the layout does not change and a tagged PDF keeps the logical reading order.
        /// </summary>
        public static IContainer ZIndex(this IContainer element, int zIndex)
        {
            return element.Element(new ZIndexElement { Value = zIndex });
        }

        /// <summary>
        /// Records where the content is drawn: page number, position and size on the page under <paramref name="id"/>, one
        /// entry for every page the content is drawn on. Read the positions with <c>document.GetPositions()</c> or
        /// <see cref="Drawing.DocumentSettings.PositionsCaptured"/>, e.g. to place form fields or to build a table of contents.
        /// </summary>
        public static IContainer CapturePosition(this IContainer element, string id)
        {
            ArgumentNullException.ThrowIfNull(id);
            return element.Element(new CapturePositionElement { Id = id });
        }
    }
}
