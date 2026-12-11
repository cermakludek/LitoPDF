using LitoPDF.Helpers;
using LitoPDF.Infrastructure;

namespace LitoPDF.Elements
{
    internal class Border : ContainerElement
    {
        public string Color { get; set; } = Colors.Black;

        public float Top { get; set; }
        public float Right { get; set; }
        public float Bottom { get; set; }
        public float Left { get; set; }

        internal override void Draw(Size availableSpace)
        {
            base.Draw(availableSpace);

            // the same width on every side: one rectangle stroked along the edge of the space, the line centred on it,
            // covers exactly what the four bars below cover (outer edge half the width outside the space), and viewers
            // draw a stroked outline as one line instead of four abutting filled bars
            if (Top > 0 && Top == Right && Top == Bottom && Top == Left &&
                availableSpace.Width >= Size.Epsilon && availableSpace.Height >= Size.Epsilon)
            {
                Canvas.DrawStrokedRectangle(new Position(0, 0), availableSpace, Top, Color);
                return;
            }

            Canvas.DrawRectangle(
                new Position(-Left/2, -Top/2), 
                new Size(availableSpace.Width + Left/2 + Right/2, Top), 
                Color);
            
            Canvas.DrawRectangle(
                new Position(-Left/2, -Top/2), 
                new Size(Left, availableSpace.Height + Top/2 + Bottom/2), 
                Color);
            
            Canvas.DrawRectangle(
                new Position(-Left/2, availableSpace.Height-Bottom/2), 
                new Size(availableSpace.Width + Left/2 + Right/2, Bottom), 
                Color);
            
            Canvas.DrawRectangle(
                new Position(availableSpace.Width-Right/2, -Top/2), 
                new Size(Right, availableSpace.Height + Top/2 + Bottom/2), 
                Color);
        }

        public override string ToString()
        {
            return $"Border: Top({Top}) Right({Right}) Bottom({Bottom}) Left({Left}) Color({Color})";
        }
    }
}
