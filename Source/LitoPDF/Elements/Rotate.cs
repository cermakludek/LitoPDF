using LitoPDF.Infrastructure;

namespace LitoPDF.Elements
{
    internal class Rotate : ContainerElement
    {
        public float Angle { get; set; } = 0;

        /// <summary>Rotate around the centre of the available space instead of its top-left corner.</summary>
        public bool AroundCenter { get; set; }

        internal override void Draw(Size availableSpace)
        {
            if (!AroundCenter)
            {
                Canvas.Rotate(Angle);
                Child?.Draw(availableSpace);
                Canvas.Rotate(-Angle);
                return;
            }

            var center = new Position(availableSpace.Width / 2, availableSpace.Height / 2);

            Canvas.Translate(center);
            Canvas.Rotate(Angle);
            Canvas.Translate(center.Reverse());

            Child?.Draw(availableSpace);

            Canvas.Translate(center);
            Canvas.Rotate(-Angle);
            Canvas.Translate(center.Reverse());
        }
    }
}
