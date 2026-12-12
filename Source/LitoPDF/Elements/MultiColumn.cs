using System;
using System.Collections.Generic;
using LitoPDF.Drawing;
using LitoPDF.Helpers;
using LitoPDF.Infrastructure;

namespace LitoPDF.Elements
{
    /// <summary>
    /// Flows one content through several columns of equal width on each page, column by column, and continues on the
    /// next page. Sequential filling (default): every column is filled before the next one starts, the last page
    /// included. Balanced filling: on the page where the content ends, the columns get the smallest equal height that
    /// still holds the rest, so they end at about the same height.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Measuring a page means laying out the columns one after another, and laying out a column changes the state of the
    /// content (where a text or table continues). The layout engine measures without changing state, so the element keeps
    /// a second instance of the content, composed by the same handler (the <em>probe</em>): the probe is laid out on a
    /// canvas that draws nothing to find how much of the content each column takes, and the real content is then drawn
    /// with exactly those column heights. After a page is drawn the probe is where the real content is; when the element
    /// is measured again with another size on the same page, or when balancing tries several heights, the probe is reset
    /// and replays the columns of the earlier pages. The content is therefore laid out about twice; balancing adds a few
    /// layouts of the last page.
    /// </para>
    /// <para>
    /// Inside the columns a column plays the role of a page: a table repeats its header at the top of each column, a page
    /// break moves to the next column. Content is drawn column by column, so a tagged PDF reads it column by column.
    /// </para>
    /// </remarks>
    internal sealed class MultiColumnElement : Element, IStateResettable, IContentDirectionAware
    {
        // Set by the fluent API when the element is created.
        internal Element Content { get; set; } = Empty.Instance;
        internal Element Probe { get; set; } = Empty.Instance;
        internal int ColumnCount { get; set; } = 2;
        internal float Spacing { get; set; }
        internal float DividerThickness { get; set; }
        internal string DividerColor { get; set; } = Colors.Black;
        internal bool Balanced { get; set; }

        public ContentDirection ContentDirection { get; set; }

        // the columns drawn on earlier pages since the content began: what the probe replays after a reset
        private readonly List<ColumnRecord> _history = [];

        // whether the probe's state equals the real content's state at the start of the page being laid out
        private bool _probeSynchronized = true;

        // the plan whose simulation the probe has just run (its state is then the state after that plan)
        private PagePlan? _probeAdvancedBy;

        private PagePlan? _cachedPlan;
        private Size _cachedSize;
        private int _cachedPage;

        private static readonly FreeCanvas ProbeCanvas = new();

        internal override IEnumerable<Element?> GetChildren()
        {
            yield return Content;
            yield return Probe;
        }

        internal override void CreateProxy(Func<Element?, Element> create)
        {
            Content = create(Content);
            Probe = create(Probe);
        }

        public void ResetState()
        {
            _history.Clear();
            _probeSynchronized = true;
            _probeAdvancedBy = null;
            _cachedPlan = null;

            // the probe lays out on a canvas that draws nothing, with a page context that does not register sections; the
            // walk before a pass gave it the real ones (children are prepared before their parent)
            Probe.InjectDependencies(PageContext == null ? null! : new ProbePageContext(PageContext), ProbeCanvas);
        }

        internal override SpacePlan Measure(Size availableSpace)
        {
            var plan = PlanFor(availableSpace);

            if (plan.Columns.Count == 0)
                return SpacePlan.Wrap();

            var size = new Size(availableSpace.Width, plan.Height);

            return plan.IsComplete
                ? SpacePlan.FullRender(size)
                : SpacePlan.PartialRender(size);
        }

        internal override void Draw(Size availableSpace)
        {
            var plan = _cachedPlan != null && IsCachedFor(availableSpace, exactHeight: false)
                ? _cachedPlan
                : PlanFor(availableSpace);

            _cachedPlan = null;

            if (plan.Columns.Count == 0)
                return;

            var width = plan.ColumnWidth;

            for (var i = 0; i < plan.Columns.Count; i++)
            {
                var offset = new Position(ColumnLeft(i, width, availableSpace.Width), 0);

                Canvas.Translate(offset);
                Content.Measure(new Size(width, plan.ColumnHeight));
                Content.Draw(new Size(width, plan.Columns[i]));
                Canvas.Translate(offset.Reverse());

                _history.Add(new ColumnRecord(width, plan.ColumnHeight, plan.Columns[i]));
            }

            if (DividerThickness > 0 && plan.Height > 0)
            {
                for (var i = 0; i + 1 < plan.Columns.Count; i++)
                {
                    // in the middle of the gap after column i (to its left in a right-to-left layout)
                    var gapLeft = ContentDirection == ContentDirection.LeftToRight
                        ? ColumnLeft(i, width, availableSpace.Width) + width
                        : ColumnLeft(i + 1, width, availableSpace.Width) + width;

                    var x = gapLeft + (Spacing - DividerThickness) / 2;
                    Canvas.DrawRectangle(new Position(x, 0), new Size(DividerThickness, plan.Height), DividerColor);
                }
            }

            // the probe ran exactly this page: it is now where the real content is
            _probeSynchronized = ReferenceEquals(_probeAdvancedBy, plan);
            _probeAdvancedBy = null;

            if (plan.IsComplete)
                _history.Clear();
        }

        private float ColumnLeft(int index, float width, float availableWidth)
        {
            var left = index * (width + Spacing);

            return ContentDirection == ContentDirection.LeftToRight
                ? left
                : availableWidth - left - width;
        }

        private bool IsCachedFor(Size availableSpace, bool exactHeight)
        {
            if (_cachedPlan == null || _cachedPage != (PageContext?.CurrentPage ?? 0))
                return false;

            if (Math.Abs(_cachedSize.Width - availableSpace.Width) > Size.Epsilon)
                return false;

            // the drawing may get just the measured height: the plan fits into it
            return exactHeight
                ? Math.Abs(_cachedSize.Height - availableSpace.Height) < Size.Epsilon
                : availableSpace.Height + Size.Epsilon >= _cachedPlan.Height;
        }

        private PagePlan PlanFor(Size availableSpace)
        {
            if (_cachedPlan != null && IsCachedFor(availableSpace, exactHeight: true))
                return _cachedPlan;

            var count = Math.Max(1, ColumnCount);
            var width = Math.Max(0, (availableSpace.Width - Spacing * (count - 1)) / count);

            var plan = Simulate(width, availableSpace.Height);

            if (Balanced && plan.IsComplete && ColumnCount > 1)
                plan = Balance(plan, width);

            _cachedPlan = plan;
            _cachedSize = availableSpace;
            _cachedPage = PageContext?.CurrentPage ?? 0;
            return plan;
        }

        /// <summary>
        /// The smallest column height (to about a point) at which the rest of the content still fits into the columns,
        /// found by bisection between the height of one column holding everything divided by the column count and the
        /// height of sequential filling.
        /// </summary>
        private PagePlan Balance(PagePlan sequential, float width)
        {
            Synchronize();
            var single = Probe.Measure(new Size(width, Size.Infinity));

            // content that breaks on its own (a page break) is not balanced
            if (single.Type != SpacePlanType.FullRender)
                return sequential;

            var low = single.Height / Math.Max(1, ColumnCount);
            var high = sequential.Height;
            var best = sequential;

            if (low >= high)
                return sequential;

            var attempt = Simulate(width, low);
            if (attempt.IsComplete)
                return attempt;

            for (var i = 0; i < 16 && high - low > 0.5f; i++)
            {
                var middle = (low + high) / 2;
                attempt = Simulate(width, middle);

                if (attempt.IsComplete)
                {
                    best = attempt;
                    high = middle;
                }
                else
                {
                    low = middle;
                }
            }

            return best;
        }

        /// <summary>Lays the probe out into the columns of one page, from the state at the start of the page.</summary>
        private PagePlan Simulate(float width, float columnHeight)
        {
            Synchronize();

            var plan = new PagePlan(width, columnHeight);

            for (var i = 0; i < Math.Max(1, ColumnCount); i++)
            {
                var measurement = Probe.Measure(new Size(width, columnHeight));

                if (measurement.Type == SpacePlanType.Wrap)
                    break;

                plan.Columns.Add(measurement.Height);
                plan.Height = Math.Max(plan.Height, measurement.Height);
                Probe.Draw(new Size(width, measurement.Height));

                if (measurement.Type == SpacePlanType.FullRender)
                {
                    plan.IsComplete = true;
                    break;
                }
            }

            _probeSynchronized = false;
            _probeAdvancedBy = plan;
            return plan;
        }

        /// <summary>Brings the probe to the state of the real content at the start of the page: reset, then replay.</summary>
        private void Synchronize()
        {
            if (_probeSynchronized)
                return;

            Probe.VisitChildren(x => (x as IStateResettable)?.ResetState());

            foreach (var column in _history)
            {
                Probe.Measure(new Size(column.Width, column.ColumnHeight));
                Probe.Draw(new Size(column.Width, column.Height));
            }

            _probeSynchronized = true;
            _probeAdvancedBy = null;
        }

        private readonly record struct ColumnRecord(float Width, float ColumnHeight, float Height);

        /// <summary>The columns of one page: the height of each column's content, in order.</summary>
        private sealed class PagePlan(float columnWidth, float columnHeight)
        {
            public float ColumnWidth { get; } = columnWidth;
            public float ColumnHeight { get; } = columnHeight;
            public List<float> Columns { get; } = [];
            public float Height { get; set; }
            public bool IsComplete { get; set; }
        }

        /// <summary>
        /// The page context of the probe: the real one, except that sections are not registered (the probe's layout runs
        /// ahead of and again behind the drawing, so its section pages would be wrong).
        /// </summary>
        private sealed class ProbePageContext(IPageContext real) : IPageContext
        {
            public int CurrentPage => real.CurrentPage;
            public void SetSectionPage(string name) { }
            public DocumentLocation? GetLocation(string name) => real.GetLocation(name);
            public DocumentSpecificFontManager FontManager => real.FontManager;
            public ResolvedSettings Settings => real.Settings;
            public bool UsesZIndex => real.UsesZIndex;
        }
    }
}
