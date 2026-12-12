using LitoPDF.Infrastructure;

namespace LitoPDF.Elements
{
    /// <summary>
    /// Draws its content with an opacity as one layer (docs/adr/0006-box-appearance.md): the content is composited first and
    /// the result is blended with the page, so overlapping parts of the content do not show through each other (group
    /// opacity, CSS <c>opacity</c>). The own PDF writer draws a transparency group form XObject, the Skia canvases a layer.
    /// Full opacity draws the content as it is, without a layer.
    /// </summary>
    internal sealed class Opacity : ContainerElement
    {
        public float Value { get; set; } = 1;

        internal override void Draw(Size availableSpace)
        {
            if (Value >= 1)
            {
                base.Draw(availableSpace);
                return;
            }

            Canvas.SaveLayer(Value);
            base.Draw(availableSpace);
            Canvas.Restore();
        }

        public override string ToString() => $"Opacity: {Value}";
    }
}
