using LitoPDF.Drawing;
using LitoPDF.Infrastructure;

namespace LitoPDF.Elements
{
    /// <summary>
    /// Keeps its content together: content that does not fit into the space left on a page moves to the next page.
    /// Content that is taller than a whole page could move forever, so it is split after all when moving does not help:
    /// on any page after the one where it first did not fit (it has had a fresh area there), and on a page where nothing
    /// at all would fit otherwise (the generator asks again with <see cref="SplitAllowed"/>, see
    /// <see cref="PageContext.AllowSplittingWrappedContent"/>).
    /// </summary>
    /// <remarks>
    /// Not cacheable: its answer for the same space changes from one page to the next.
    /// </remarks>
    internal class ShowEntire : ContainerElement, IStateResettable
    {
        // the page where the content first did not fit; 0 while it has fitted (or has not been measured)
        private int WrappedOnPage { get; set; }

        /// <summary>Set by the generator when the page would stay empty otherwise; cleared when the content is done.</summary>
        internal bool SplitAllowed { get; set; }

        private SpacePlanType LastMeasurement { get; set; }

        public void ResetState()
        {
            WrappedOnPage = 0;
            SplitAllowed = false;
        }

        internal override SpacePlan Measure(Size availableSpace)
        {
            var childMeasurement = base.Measure(availableSpace);
            LastMeasurement = childMeasurement.Type;

            if (childMeasurement.Type != SpacePlanType.PartialRender)
                return childMeasurement;

            var context = PageContext as PageContext;

            // measured only to learn whether an enclosing element fits on an empty page: change no state
            if (context is { IsProbing: true })
                return SpacePlan.Wrap();

            var page = PageContext?.CurrentPage ?? 0;

            if (SplitAllowed || (WrappedOnPage != 0 && page > WrappedOnPage))
                return childMeasurement;

            if (WrappedOnPage == 0 && !CouldFitOnAnEmptyPage(availableSpace))
                return childMeasurement;

            if (WrappedOnPage == 0)
                WrappedOnPage = page;

            context?.ReportWrappedContent(this);
            return SpacePlan.Wrap();
        }

        /// <summary>
        /// Whether moving the content to the next page could help: ShowEntire always tries it once,
        /// <see cref="PreventPageBreak"/> only when the content fits on an empty page.
        /// </summary>
        private protected virtual bool CouldFitOnAnEmptyPage(Size availableSpace) => true;

        internal override void Draw(Size availableSpace)
        {
            base.Draw(availableSpace);

            // the content is finished: a later drawing of the same element (a repeated header) starts afresh
            if (LastMeasurement == SpacePlanType.FullRender)
                ResetState();
        }
    }
}
