#nullable enable
using System;
using System.Linq;
using AwesomeAssertions;
using LitoPDF.Drawing.Vector;
using NUnit.Framework;
using SkiaSharp;

namespace LitoPDF.UnitTests
{
    /// <summary>The path model of the vector drawing contract: segments, conversions to cubic curves, shapes and bounds.</summary>
    public class VectorPathTests
    {
        [Test]
        public void QuadraticCurve_IsTheCubicCurveOfTheSameShape()
        {
            var path = new VectorPath().MoveTo(0, 0).QuadTo(30, 60, 60, 0);

            path.Verbs.Should().Equal(PathVerb.Move, PathVerb.Cubic);
            path.Points.Skip(1).Should().Equal(new SKPoint(20, 40), new SKPoint(40, 40), new SKPoint(60, 0));
        }

        [Test]
        public void SegmentWithoutMove_StartsAtTheOrigin()
        {
            var path = new VectorPath().LineTo(5, 5);

            path.Verbs.Should().Equal(PathVerb.Move, PathVerb.Line);
            path.Points[0].Should().Be(new SKPoint(0, 0));
        }

        [Test]
        public void Close_ReturnsToTheStartOfTheSubpath()
        {
            var path = new VectorPath().MoveTo(3, 4).LineTo(10, 4).Close();
            path.CurrentPoint.Should().Be(new SKPoint(3, 4));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void HalfCircleArc_EndsExactly_AndStaysOnTheCircle(bool sweep)
        {
            var path = new VectorPath().MoveTo(0, 50).ArcTo(50, 50, 0, largeArc: false, sweep: sweep, 100, 50);

            path.Verbs.Should().Equal(PathVerb.Move, PathVerb.Cubic, PathVerb.Cubic);
            path.Points[^1].Should().Be(new SKPoint(100, 50));

            // the joint of the two quarter circles lies on the circle, above (sweep, clockwise in Y-down) or below the chord
            var joint = path.Points[3];
            joint.X.Should().BeApproximately(50, 0.001f);
            joint.Y.Should().BeApproximately(sweep ? 0 : 100, 0.001f);
        }

        [Test]
        public void LargeArc_TakesTheLongWayRound()
        {
            var small = new VectorPath().MoveTo(0, 0).ArcTo(50, 50, 0, largeArc: false, sweep: true, 50, 50);
            var large = new VectorPath().MoveTo(0, 0).ArcTo(50, 50, 0, largeArc: true, sweep: true, 50, 50);

            small.Verbs.Count(x => x == PathVerb.Cubic).Should().Be(1);
            large.Verbs.Count(x => x == PathVerb.Cubic).Should().Be(3);
            large.Points[^1].Should().Be(new SKPoint(50, 50));
        }

        [Test]
        public void ArcWithRadiiTooSmall_IsScaledUp_ArcWithZeroRadius_IsALine()
        {
            var scaled = new VectorPath().MoveTo(0, 0).ArcTo(1, 1, 0, false, true, 100, 0);
            scaled.Points[^1].Should().Be(new SKPoint(100, 0));
            scaled.ControlBounds.Height.Should().BeApproximately(50, 0.01f, "a half circle of radius 50");

            new VectorPath().MoveTo(0, 0).ArcTo(0, 10, 0, false, true, 10, 0).Verbs.Should().Equal(PathVerb.Move, PathVerb.Line);
        }

        [Test]
        public void Ellipse_IsFourCurves_WithTheQuarterCircleFactor()
        {
            var path = new VectorPath().AddEllipse(50, 50, 40, 20);

            path.Verbs.Should().Equal(PathVerb.Move, PathVerb.Cubic, PathVerb.Cubic, PathVerb.Cubic, PathVerb.Cubic, PathVerb.Close);
            path.Points[1].Should().Be(new SKPoint(90, 50 + 20 * (float)VectorPath.QuarterCircleKappa));
            path.ControlBounds.Should().Be(new SKRect(10, 30, 90, 70));
        }

        [Test]
        public void RoundedRectangle_ScalesRadiiThatDoNotFit()
        {
            var radii = new CornerRadii(new CornerRadius(60), new CornerRadius(60), new CornerRadius(20), new CornerRadius(20)).FitTo(100, 100);

            // the top side needs 120 for 100: every radius × 5/6
            radii.TopLeft.X.Should().BeApproximately(50, 0.001f);
            radii.BottomRight.Y.Should().BeApproximately(16.667f, 0.001f);
        }

        [Test]
        public void RoundedRectangle_WithZeroRadii_IsThePlainRectangle()
        {
            var rounded = new VectorPath().AddRoundedRectangle(1, 2, 30, 40, default);
            var plain = new VectorPath().AddRectangle(1, 2, 30, 40);

            rounded.Verbs.Should().Equal(plain.Verbs);
            rounded.Points.Should().Equal(plain.Points);
        }

        [Test]
        public void RoundedRectangle_WithOneRoundCorner_HasOneCurve()
        {
            var radii = new CornerRadii(new CornerRadius(10, 5), default, default, default);
            var path = new VectorPath().AddRoundedRectangle(0, 0, 100, 50, radii);

            path.Verbs.Count(x => x == PathVerb.Cubic).Should().Be(1);
            path.Points[0].Should().Be(new SKPoint(10, 0));
            path.Points[^1].Should().Be(new SKPoint(10, 0), "the curve ends where the top edge starts");
            path.ControlBounds.Should().Be(new SKRect(0, 0, 100, 50));
        }

        [Test]
        public void IsEmpty_IgnoresMoves()
        {
            new VectorPath().IsEmpty.Should().BeTrue();
            new VectorPath().MoveTo(1, 1).MoveTo(2, 2).IsEmpty.Should().BeTrue();
            new VectorPath().MoveTo(1, 1).LineTo(2, 2).IsEmpty.Should().BeFalse();
        }

        [Test]
        public void SkiaPath_HasTheSameSegments_AndTheFillType()
        {
            var path = new VectorPath().AddEllipse(50, 50, 40, 20).MoveTo(0, 0).LineTo(10, 10);

            using var skPath = path.ToSkPath(SKPathFillType.EvenOdd);
            skPath.FillType.Should().Be(SKPathFillType.EvenOdd);
            skPath.PointCount.Should().Be(path.Points.Count);
            skPath.TightBounds.Left.Should().BeApproximately(0, 0.001f);
            skPath.TightBounds.Right.Should().BeApproximately(90, 0.001f);
        }

        [Test]
        public void GradientStops_AreSortedClampedAndPaddedToTheEnds()
        {
            var gradient = new LinearGradientPaint(default, new SKPoint(1, 0),
                [new GradientStop(0.3f, SKColors.Red), new GradientStop(0.2f, SKColors.Blue), new GradientStop(1.5f, SKColors.Lime)]);

            gradient.NormalizedStops().Should().Equal(
                new GradientStop(0, SKColors.Red),
                new GradientStop(0.3f, SKColors.Red),
                new GradientStop(0.3f, SKColors.Blue),
                new GradientStop(1, SKColors.Lime));
        }

        [Test]
        public void StrokeDash_WithNegativeOrZeroLengths_IsSolid()
        {
            new StrokeStyle(1) { Dash = [2, -1] }.HasDash.Should().BeFalse();
            new StrokeStyle(1) { Dash = [0, 0] }.HasDash.Should().BeFalse();
            new StrokeStyle(1) { Dash = [3] }.HasDash.Should().BeTrue();
        }
    }
}
