using System;
using LitoPDF.Drawing;
using LitoPDF.Elements;
using LitoPDF.Fluent;
using LitoPDF.Helpers;
using LitoPDF.Infrastructure;

namespace LitoPDF.Examples.Engine
{
    public class SimpleDocument : IDocument
    {
        public const int ImageScalingFactor = 2;
        
        private Action<IDocumentContainer> Content { get; }
        private int MaxPages { get; }
        private bool ApplyCaching { get; }
        private bool ApplyDebugging { get; }

        public SimpleDocument(Action<IDocumentContainer> content, int maxPages, bool applyCaching, bool applyDebugging)
        {
            Content = content;
            MaxPages = maxPages;
            ApplyCaching = applyCaching;
            ApplyDebugging = applyDebugging;
        }
        
        public DocumentMetadata GetMetadata()
        {
            // The page limit, caching and debugging are process-wide settings (they used to be metadata properties).
            Settings.DocumentLayoutExceptionThreshold = MaxPages;
            Settings.EnableCaching = ApplyCaching;
            Settings.EnableDebugging = ApplyDebugging;

            return new DocumentMetadata()
            {
                RasterDpi = PageSizes.PointsPerInch * ImageScalingFactor
            };
        }
        
        public void Compose(IDocumentContainer container)
        {
            Content(container);
        }
    }
}
