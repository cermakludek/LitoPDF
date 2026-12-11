using LitoPDF.Infrastructure;

namespace LitoPDF.UnitTests.TestEngine.Operations
{
    internal class CanvasDrawStrokedRectangleOperation : OperationBase
    {
        public Position Position { get; }
        public Size Size { get; }
        public float LineWidth { get; }
        public string Color { get; }

        public CanvasDrawStrokedRectangleOperation(Position position, Size size, float lineWidth, string color)
        {
            Position = position;
            Size = size;
            LineWidth = lineWidth;
            Color = color;
        }
    }
}