using LitoPDF.Drawing;
using LitoPDF.Infrastructure;

namespace LitoPDF.Elements
{
    /// <summary>
    /// Keeps its content on one page when the content fits on an empty page: content that does not fit into the space
    /// left on the current page moves to the next page whole. Content that would not fit even on an empty page is laid
    /// out like any other content: it starts where it is and is split across pages (no page is left half empty).
    /// </summary>
    /// <remarks>
    /// "An empty page" is the content area of the current page (the page size without the margins, header and footer
    /// of the current page). The space of the elements around this one on an empty page is not known in advance (the
    /// padding of a parent, a repeated table header), so content that fits into the content area but not into the
    /// space it gets on the next page moves once and is split there, as <see cref="ShowEntire"/> does; it never moves
    /// on until the page limit.
    /// </remarks>
    internal sealed class PreventPageBreak : ShowEntire
    {
        private protected override bool CouldFitOnAnEmptyPage(Size availableSpace)
        {
            if (PageContext is not PageContext context || context.ContentAreaSize is not { } area || Child == null)
                return true;

            // the content already has (at least) a whole content area: another page would not give it more
            if (availableSpace.Height >= area.Height - Size.Epsilon)
                return false;

            context.BeginProbe();

            try
            {
                return Child.Measure(new Size(availableSpace.Width, area.Height)).Type == SpacePlanType.FullRender;
            }
            finally
            {
                context.EndProbe();
            }
        }
    }

    /// <summary>
    /// The content slot of a page: remembers the size of the page's content area (without margins, header and footer)
    /// while the page is laid out, for <see cref="PreventPageBreak"/>. Draws its content unchanged.
    /// </summary>
    internal sealed class PageContentArea : ContainerElement
    {
        internal override SpacePlan Measure(Size availableSpace)
        {
            if (PageContext is PageContext context && !context.IsProbing)
                context.ContentAreaSize = availableSpace;

            return base.Measure(availableSpace);
        }
    }
}
