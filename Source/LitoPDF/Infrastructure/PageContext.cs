using System;
using System.Collections.Generic;
using System.Linq;
using LitoPDF.Drawing;

namespace LitoPDF.Infrastructure
{
    internal class PageContext : IPageContext
    {
        public const string DocumentLocation = "document";

        private List<DocumentLocation> Locations { get; } = new();
        public int CurrentPage { get; private set; }

        public required DocumentSpecificFontManager FontManager { get; set; }

        /// <summary>The settings of the generation; the process-wide defaults unless the document gives its own.</summary>
        public ResolvedSettings Settings { get; init; } = ResolvedSettings.Defaults;

        /// <summary>Set before a pass when the document contains a z-index (and by lazy content that brings one).</summary>
        public bool UsesZIndex { get; set; }

        /// <summary>
        /// Whether the generation counts the pages in a first pass (the total number of pages or the pages of a section are
        /// shown). Content composed during layout (<see cref="Elements.LazyElement"/>) can show them only then.
        /// </summary>
        internal bool CountsPagesFirst { get; set; }

        /// <summary>The positions captured in the drawing pass (<see cref="Elements.CapturePositionElement"/>), in drawing order.</summary>
        internal List<ElementPosition> Positions { get; } = new();

        /// <summary>The size of the page being drawn.</summary>
        internal Size PageSize { get; set; }

        internal void SetPageNumber(int number)
        {
            CurrentPage = number;
            WrappedContent?.Clear();
            SetSectionPage(DocumentLocation);
        }

        /// <summary>
        /// The size of the content area of the page being laid out (the page without margins, header and footer), as the
        /// page's content slot was last measured; null before the first page or outside a page.
        /// </summary>
        internal Size? ContentAreaSize { get; set; }

        private int ProbeDepth { get; set; }

        /// <summary>
        /// Whether elements are measured only to learn whether content would fit into another space (an empty page):
        /// elements that keep state between pages must not change it then.
        /// </summary>
        internal bool IsProbing => ProbeDepth > 0;

        /// <summary>Set while a failed page is laid out again for the layout exception: cached measurements are not used.</summary>
        internal bool BypassCaches { get; set; }

        internal void BeginProbe() => ProbeDepth++;

        internal void EndProbe() => ProbeDepth--;

        // ShowEntire elements whose content did not fit while the current page was laid out
        private List<Elements.ShowEntire>? WrappedContent { get; set; }

        internal void ReportWrappedContent(Elements.ShowEntire element)
        {
            WrappedContent ??= new List<Elements.ShowEntire>();

            if (!WrappedContent.Contains(element))
                WrappedContent.Add(element);
        }

        /// <summary>
        /// When nothing fits on a page, the content kept together by ShowEntire that did not fit on it is allowed to split
        /// (it would move to the next page forever). Returns whether there was such content, so the page is worth laying
        /// out again.
        /// </summary>
        internal bool AllowSplittingWrappedContent()
        {
            if (WrappedContent == null || WrappedContent.Count == 0)
                return false;

            var allowed = false;

            foreach (var element in WrappedContent)
            {
                allowed |= !element.SplitAllowed;
                element.SplitAllowed = true;
            }

            WrappedContent.Clear();
            return allowed;
        }

        public void SetSectionPage(string name)
        {
            var location = GetLocation(name);

            if (location == null)
            {
                location = new DocumentLocation
                {
                    Name = name,
                    PageStart = CurrentPage,
                    PageEnd = CurrentPage
                };

                Locations.Add(location);
            }

            if (location.PageEnd < CurrentPage)
                location.PageEnd = CurrentPage;
        }

        public DocumentLocation? GetLocation(string name)
        {
            // a handful of locations: a loop, no closure allocated for every page number shown
            foreach (var location in Locations)
            {
                if (location.Name == name)
                    return location;
            }

            return null;
        }

        public int GetPageNumbers()
        {
            return Locations.Max(x => x.PageEnd);
        }
    }
}
