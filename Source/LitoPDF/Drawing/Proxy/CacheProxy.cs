using System;
using LitoPDF.Infrastructure;

namespace LitoPDF.Drawing.Proxy
{
    /// <summary>
    /// Remembers the last measurement of an element for one space, until the element is drawn. The measurement is kept
    /// for one page only: an element that was not drawn on a page may answer differently on the next one (content kept
    /// together moves once and is then split, see ShowEntire), and a new layout pass starts without cached measurements.
    /// </summary>
    internal class CacheProxy : ElementProxy, IStateResettable
    {
        public Size? AvailableSpace { get; set; }
        public SpacePlan? MeasurementResult { get; set; }
        private int MeasuredOnPage { get; set; }

        public CacheProxy(Element? child)
        {
            Child = child;
        }

        public void ResetState() => Clear();

        internal void Clear()
        {
            AvailableSpace = null;
            MeasurementResult = null;
        }

        internal override SpacePlan Measure(Size availableSpace)
        {
            var page = PageContext?.CurrentPage ?? 0;

            // the diagnosis of a failed page records every measurement with its children
            if (PageContext is Infrastructure.PageContext { BypassCaches: true })
                return base.Measure(availableSpace);

            if (MeasurementResult != null &&
                AvailableSpace != null &&
                MeasuredOnPage == page &&
                IsClose(AvailableSpace.Value.Width, availableSpace.Width) &&
                IsClose(AvailableSpace.Value.Height, availableSpace.Height))
            {
                return MeasurementResult.Value;
            }

            AvailableSpace = availableSpace;
            MeasuredOnPage = page;
            MeasurementResult = base.Measure(availableSpace);

            return MeasurementResult.Value;
        }

        internal override void Draw(Size availableSpace)
        {
            Clear();
            base.Draw(availableSpace);
        }

        private bool IsClose(float x, float y)
        {
            return Math.Abs(x - y) < Size.Epsilon;
        }
    }
}
