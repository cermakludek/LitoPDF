using System.Collections.Generic;
using LitoPDF.Drawing;

namespace LitoPDF.Infrastructure
{
    internal class DocumentLocation
    {
        public required string Name { get; set; }
        public int PageStart { get; set; }
        public int PageEnd { get; set; }
        public int Length => PageEnd - PageStart + 1;
    }

    internal interface IPageContext
    {
        int CurrentPage { get; }
        void SetSectionPage(string name);
        DocumentLocation? GetLocation(string name);
        DocumentSpecificFontManager FontManager { get; }
        ResolvedSettings Settings { get; }

        /// <summary>Whether the document contains a <see cref="Elements.ZIndexElement"/>; containers reorder their painting only then.</summary>
        bool UsesZIndex => false;
    }
}
