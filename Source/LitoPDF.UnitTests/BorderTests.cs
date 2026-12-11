using NUnit.Framework;
using LitoPDF.Drawing;
using LitoPDF.Elements;
using LitoPDF.Helpers;
using LitoPDF.Infrastructure;
using LitoPDF.UnitTests.TestEngine;

namespace LitoPDF.UnitTests
{
    [TestFixture]
    public class BorderTests
    {
        [Test]
        public void Measure() => SimpleContainerTests.Measure<Border>();
        
        [Test]
        public void ComponentShouldNotAffectLayout()
        {
            TestPlan
                .For(x => new Border
                {
                    Top = 10,
                    Right = 20,
                    Bottom = 30,
                    Left = 40,
                    
                    Child = x.CreateChild()
                })
                .MeasureElement(new Size(400, 300))
                .ExpectChildMeasure(expectedInput: new Size(400, 300), returns: SpacePlan.FullRender(new Size(100, 50)))
                .CheckMeasureResult( SpacePlan.FullRender(new Size(100, 50)));
        }
        
        [Test]
        public void Draw_UniformBorder_IsOneStrokedRectangleAlongTheEdge()
        {
            TestPlan
                .For(x => new Border
                {
                    Top = 2,
                    Right = 2,
                    Bottom = 2,
                    Left = 2,

                    Color = Colors.Red.Medium,

                    Child = x.CreateChild()
                })
                .DrawElement(new Size(400, 300))
                .ExpectChildDraw(new Size(400, 300))
                .ExpectCanvasDrawStrokedRectangle(new Position(0, 0), new Size(400, 300), 2, Colors.Red.Medium)
                .CheckDrawResult();
        }

        [Test]
        public void Draw_HorizontalRight_VerticalTop()
        {
            TestPlan
                .For(x => new Border
                {
                    Top = 10,
                    Right = 20,
                    Bottom = 30,
                    Left = 40,
                    
                    Color = Colors.Red.Medium,
                    
                    Child = x.CreateChild()
                })
                .DrawElement(new Size(400, 300))
                .ExpectChildDraw(new Size(400, 300))
                .ExpectCanvasDrawRectangle(new Position(-20, -5), new Size(430, 10), Colors.Red.Medium) // top
                .ExpectCanvasDrawRectangle(new Position(-20, -5), new Size(40, 320), Colors.Red.Medium) // left
                .ExpectCanvasDrawRectangle(new Position(-20, 285), new Size(430, 30), Colors.Red.Medium) // bottom
                .ExpectCanvasDrawRectangle(new Position(390, -5), new Size(20, 320), Colors.Red.Medium) // right
                .ExpectChildDraw(new Size(400, 300))
                .CheckDrawResult();
        }
    }
}
