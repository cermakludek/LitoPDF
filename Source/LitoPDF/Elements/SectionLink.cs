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

            Canvas.DrawSectionLink(SectionName, targetSize);
            base.Draw(availableSpace);
        }
    }
}
