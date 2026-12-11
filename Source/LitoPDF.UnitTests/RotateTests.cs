using NUnit.Framework;
using LitoPDF.Elements;
using LitoPDF.Infrastructure;
using LitoPDF.UnitTests.TestEngine;

namespace LitoPDF.UnitTests
{
    [TestFixture]
    public class RotateTests
    {
        [Test]
        public void Measure() => SimpleContainerTests.Measure<Rotate>();

        [Test]
        public void Draw()
        {
            TestPlan
                .For(x => new Rotate
                {
                    Child = x.CreateChild(),
                    Angle = 123
                })
                .DrawElement(new Size(400, 300))
                .ExpectCanvasRotate(123)
                .ExpectChildDraw(new Size(400, 300))
                .ExpectCanvasRotate(-123)
                .CheckDrawResult();
        }

        [Test]
        public void Draw_AroundCenter_RotatesAroundTheMiddleOfTheSpace()
        {
            TestPlan
                .For(x => new Rotate
                {
                    Child = x.CreateChild(),
                    Angle = 45,
                    AroundCenter = true
                })
                .DrawElement(new Size(400, 300))
                .ExpectCanvasTranslate(200, 150)
                .ExpectCanvasRotate(45)
                .ExpectCanvasTranslate(-200, -150)
                .ExpectChildDraw(new Size(400, 300))
                .ExpectCanvasTranslate(200, 150)
                .ExpectCanvasRotate(-45)
                .ExpectCanvasTranslate(-200, -150)
                .CheckDrawResult();
        }
    }
}
