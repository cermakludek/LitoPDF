using LitoPDF.Infrastructure;

namespace LitoPDF.Elements
{
    /// <summary>
    /// Records where its content is drawn: the page, the bounding box on the page and the identifier, once per page the
    /// content is drawn on. Only the drawing pass records (the layout passes before it do not know the final position), so
    /// every document gives each fragment once. It does not change the layout.
    /// </summary>
    internal sealed class CapturePositionElement : ContainerElement
    {
        // Set by the fluent API when the element is created.
        public string Id { get; set; } = null!;

        internal override void Draw(Size availableSpace)
        {
            if (PageContext is PageContext context && Canvas.TryGetPageBounds(availableSpace, out var topLeft, out var size))
            {
                context.Positions.Add(new ElementPosition(Id, context.CurrentPage, topLeft.X, topLeft.Y, size.Width, size.Height,
                    context.PageSize.Width, context.PageSize.Height));
            }

            base.Draw(availableSpace);
        }
    }
}

namespace LitoPDF.Infrastructure
{
    /// <summary>
    /// Where an element marked with <c>CapturePosition(id)</c> was drawn: one fragment of it on one page. Coordinates are in
    /// points from the top-left corner of the page, Y growing downwards (the layout's own space); in PDF user space (origin
    /// bottom-left) the rectangle is <c>[X, PageHeight − Y − Height, X + Width, PageHeight − Y]</c>.
    /// </summary>
    /// <param name="Id">The identifier given to <c>CapturePosition</c>.</param>
    /// <param name="PageNumber">The page, counted from 1.</param>
    /// <param name="X">Left edge of the bounding box.</param>
    /// <param name="Y">Top edge of the bounding box.</param>
    /// <param name="Width">Width of the bounding box: the space the element was given on this page.</param>
    /// <param name="Height">Height of the bounding box.</param>
    /// <param name="PageWidth">Width of the page.</param>
    /// <param name="PageHeight">Height of the page.</param>
    public sealed record ElementPosition(string Id, int PageNumber, float X, float Y, float Width, float Height, float PageWidth, float PageHeight);
}
