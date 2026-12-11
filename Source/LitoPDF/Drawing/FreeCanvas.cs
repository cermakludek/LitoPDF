using LitoPDF.Infrastructure;
using SkiaSharp;

namespace LitoPDF.Drawing
{
    internal class FreeCanvas : ICanvas, IRenderingCanvas
    {
        #region IRenderingCanvas

        public void BeginDocument()
        {

        }

        public void EndDocument()
        {

        }

        public void BeginPage(Size size)
        {

        }

        public void EndPage()
        {

        }

        #endregion

        #region ICanvas

        public void Translate(Position vector)
        {

        }

        public void DrawRectangle(Position vector, Size size, string color)
        {

        }

        public void DrawStrokedRectangle(Position vector, Size size, float lineWidth, string color)
        {

        }

        public void DrawText(GlyphRun glyphRun, Position position, TextStyle style, DocumentSpecificFontManager fontManager)
        {

        }

        public void DrawImage(SKImage image, Position position, Size size)
        {

        }

        public void DrawHyperlink(string url, Size size)
        {

        }

        public void DrawSectionLink(string sectionName, Size size)
        {

        }

        public void DrawSection(string sectionName)
        {

        }

        public void DrawBookmark(string title, int level, bool isHeading)
        {

        }

        public void DrawFormField(Elements.FormFieldDefinition field, Size size)
        {

        }

        public void Rotate(float angle)
        {

        }

        public void Scale(float scaleX, float scaleY)
        {

        }

        #endregion
    }
}
