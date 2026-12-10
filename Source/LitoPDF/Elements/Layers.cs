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
