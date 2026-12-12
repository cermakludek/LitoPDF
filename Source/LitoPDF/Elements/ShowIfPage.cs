using System;
using LitoPDF.Drawing;
using LitoPDF.Infrastructure;

namespace LitoPDF.Elements
{
    /// <summary>
    /// Shows its content only on the pages a condition on the page number (and the total number of pages) accepts; on
    /// the other pages it takes no space and draws nothing.
    /// </summary>
    /// <remarks>
    /// The condition is evaluated for the page the element is measured and drawn on, so it suits content that is laid
    /// out on every page (page header, footer, background, foreground, a repeated table header). Content in the flow
    /// that is hidden on a page counts as done there and is not continued on the next page.
    /// </remarks>
    internal class ShowIfPage : ContainerElement
    {
        // Set by the fluent API when the element is created.
        public Func<PageInfo, bool> Condition { get; set; } = null!;

        /// <summary>
        /// Whether the condition may read <see cref="PageInfo.TotalPages"/>; such a document is laid out twice
        /// (DocumentGenerator.DependsOnLaterPages). The even and odd page conditions do not.
        /// </summary>
        public bool UsesTotalPages { get; set; }

        private bool IsVisible()
        {
            // no page context outside a generation (an element tested alone): page 1 of 1
            var page = PageContext?.CurrentPage ?? 1;

            // the counting pass sees the pages so far, the final pass the total of the counting pass
            var total = UsesTotalPages
                ? PageContext?.GetLocation(Infrastructure.PageContext.DocumentLocation)?.PageEnd ?? page
                : 0;

            return Condition(new PageInfo(page, total));
        }

        internal override SpacePlan Measure(Size availableSpace)
        {
            return IsVisible() ? base.Measure(availableSpace) : SpacePlan.FullRender(0, 0);
        }

        internal override void Draw(Size availableSpace)
        {
            if (IsVisible())
                base.Draw(availableSpace);
        }
    }
}
