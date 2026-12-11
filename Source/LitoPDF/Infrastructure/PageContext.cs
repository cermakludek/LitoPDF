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

        /// <summary>The settings of the generation (WI-07358); the process-wide defaults unless the document gives its own.</summary>
        public ResolvedSettings Settings { get; init; } = ResolvedSettings.Defaults;

        internal void SetPageNumber(int number)
        {
            CurrentPage = number;
            SetSectionPage(DocumentLocation);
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
