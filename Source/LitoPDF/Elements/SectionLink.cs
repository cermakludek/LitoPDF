using LitoPDF.Drawing;
using LitoPDF.Infrastructure;

namespace LitoPDF.Elements
{
    internal class SectionLink : ContainerElement
    {
        // Set by the fluent API when the element is created.
        public string SectionName { get; set; } = null!;
        
        internal override void Draw(Size availableSpace)
        {
            var targetSize = base.Measure(availableSpace);

            if (targetSize.Type == SpacePlanType.Wrap)
                return;

            // tagged PDF: a Link element holding the annotation and the content (PDF/UA-1 section 7.18.5)
            var structure = Pdf.PdfDocumentCanvas.StructureOf(Canvas);
            var opened = structure != null && structure.Begin(this, Pdf.Tagging.StructureType.Link, GetDescription());

            Canvas.DrawSectionLink(SectionName, targetSize);
            base.Draw(availableSpace);

            if (opened)
                structure!.End();
        }

        // the link's description for its annotation: the plain text of its content, computed once
        private string? Description { get; set; }

        private string GetDescription() => Description ??= OutlineElement.NormalizeTitle(Heading.CollectText(Child));
    }
}
