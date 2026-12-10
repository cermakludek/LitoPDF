using LitoPDF.Infrastructure;
using LitoPDF.Pdf;
using LitoPDF.Pdf.Tagging;

namespace LitoPDF.Elements
{
    /// <summary>
    /// Gives its content a structure type in a tagged PDF (WI-07356): a list, list item, label, body, paragraph, table or a
    /// figure with an alternative text. The element itself is the key of its structure element, so content continuing on
    /// the next page stays in the same element. Without tagging it only draws its child.
    /// </summary>
    internal sealed class StructureElement : ContainerElement
    {
        // Set by the fluent API when the element is created.
        public StructureType Type { get; set; }

        // Alternative text of a figure.
        public string? AlternativeText { get; set; }

        internal override void Draw(Size availableSpace)
        {
            var structure = PdfDocumentCanvas.StructureOf(Canvas);
            var opened = structure != null && structure.Begin(this, Type, AlternativeText);

            base.Draw(availableSpace);

            if (opened)
                structure!.End();
        }
    }

    /// <summary>
    /// Marks its content as an artifact in a tagged PDF (ISO 32000-1 section 14.8.2.2): decoration that is not part of the
    /// document's content, such as running page headers and footers or a decorative image. Without tagging it only draws
    /// its child.
    /// </summary>
    internal sealed class ArtifactElement : ContainerElement
    {
        // Set by the fluent API when the element is created.
        public ArtifactKind Kind { get; set; }

        internal override void Draw(Size availableSpace)
        {
            var structure = PdfDocumentCanvas.StructureOf(Canvas);

            if (structure == null)
            {
                base.Draw(availableSpace);
                return;
            }

            structure.BeginArtifact(Kind);
            base.Draw(availableSpace);
            structure.EndArtifact();
        }
    }
}
