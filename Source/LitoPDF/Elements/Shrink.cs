using LitoPDF.Drawing;
using LitoPDF.Infrastructure;

namespace LitoPDF.Elements
{
    /// <summary>
    /// Gives its content only the size the content needs, horizontally, vertically or both, instead of the whole space
    /// the parent offers (a background or border then wraps the content tightly). Horizontally shrunk content sits at
    /// the start edge: left, or right in right-to-left content.
    /// </summary>
    internal class Shrink : ContainerElement, IContentDirectionAware
    {
        public ContentDirection ContentDirection { get; set; }

        public bool Horizontal { get; set; } = true;
        public bool Vertical { get; set; } = true;

        internal override void Draw(Size availableSpace)
        {
            var measurement = base.Measure(availableSpace);

            if (measurement.Type == SpacePlanType.Wrap)
                return;

            var size = new Size(
                Horizontal ? measurement.Width : availableSpace.Width,
                Vertical ? measurement.Height : availableSpace.Height);

            var translate = Horizontal && ContentDirection == ContentDirection.RightToLeft
                ? new Position(availableSpace.Width - size.Width, 0)
                : Position.Zero;

            Canvas.Translate(translate);
            base.Draw(size);
            Canvas.Translate(translate.Reverse());
        }
    }
}
