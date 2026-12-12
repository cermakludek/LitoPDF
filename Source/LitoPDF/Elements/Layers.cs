using System;
using System.Collections.Generic;
using System.Linq;
using LitoPDF.Drawing;
using LitoPDF.Infrastructure;

namespace LitoPDF.Elements
{
    internal class Layer : ContainerElement
    {
        public bool IsPrimary { get; set; }
    }
    
    internal class Layers : Element, ICacheable
    {
        public List<Layer> Children { get; set; } = new List<Layer>();
        
        internal override IEnumerable<Element?> GetChildren()
        {
            return Children;
        }
        
        internal override SpacePlan Measure(Size availableSpace)
        {
            return Children
                .Single(x => x.IsPrimary)
                .Measure(availableSpace);
        }

        internal override void Draw(Size availableSpace)
        {
            // a z-index changes the paint order of the layers; only the primary layer is content in a tagged PDF, so the
            // reading order is not affected
            if (PageContext is { UsesZIndex: true })
            {
                var drawn = Children.Where(x => x.Measure(availableSpace).Type != SpacePlanType.Wrap).ToList();
                var order = ZIndexOrder.Plan(this, drawn, static x => x);

                if (order != null)
                {
                    var tags = Pdf.PdfDocumentCanvas.StructureOf(Canvas);

                    foreach (var index in order)
                    {
                        var layer = drawn[index];

                        if (tags != null && !layer.IsPrimary)
                            tags.BeginArtifact(Pdf.Tagging.ArtifactKind.Plain);

                        layer.Draw(availableSpace);

                        if (tags != null && !layer.IsPrimary)
                            tags.EndArtifact();
                    }

                    return;
                }
            }

            // tagged PDF: the layers other than the primary one (page background and foreground, watermarks) are artifacts
            if (Pdf.PdfDocumentCanvas.StructureOf(Canvas) is { } structure)
            {
                // measured before any is drawn, as below
                foreach (var layer in Children.Where(x => x.Measure(availableSpace).Type != SpacePlanType.Wrap).ToList())
                {
                    if (!layer.IsPrimary)
                        structure.BeginArtifact(Pdf.Tagging.ArtifactKind.Plain);

                    layer.Draw(availableSpace);

                    if (!layer.IsPrimary)
                        structure.EndArtifact();
                }

                return;
            }

            Children
                .Where(x => x.Measure(availableSpace).Type != SpacePlanType.Wrap)
                .ToList()
                .ForEach(x => x.Draw(availableSpace));
        }
    }
}
