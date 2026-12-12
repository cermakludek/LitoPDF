#nullable enable
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AwesomeAssertions;
using LitoPDF.Drawing.Svg;
using LitoPDF.Drawing.Vector;
using NUnit.Framework;
using SkiaSharp;

namespace LitoPDF.UnitTests.SvgGraphics
{
    /// <summary>The value parsers, the CSS subset and the compiled drawing model of the SVG support (docs/adr/0005-svg.md).</summary>
    public class SvgParsingTests
    {
        private static SvgCompiled Compile(string svg) => SvgCompiler.Compile(SvgDomReader.Read(new StringReader(svg)));

        private static List<SvgDrawable> Flatten(SvgDrawable drawable)
        {
            var result = new List<SvgDrawable> { drawable };
            if (drawable is SvgGroup group)
            {
                foreach (var child in group.Children)
                    result.AddRange(Flatten(child));
            }

            return result;
        }

        private static List<SvgShape> Shapes(string body) =>
            Flatten(Compile($"<svg xmlns='http://www.w3.org/2000/svg' width='100' height='100'>{body}</svg>").Root).OfType<SvgShape>().ToList();

        private static SvgShape Shape(string body) => Shapes(body).Single();

        private static VectorPath PathData(string data)
        {
            var path = new VectorPath();
            SvgValues.AppendPathData(path, data, 1000);
            return path;
        }

        #region Path data

        [Test]
        public void PathData_ImplicitLinetoAfterMoveto_AndCompactNumbers()
        {
            var path = PathData("M10,20 30 40 m5-5 .5.5-1e1,2E0");

            path.Verbs.Should().Equal(PathVerb.Move, PathVerb.Line, PathVerb.Move, PathVerb.Line, PathVerb.Line);
            path.Points.Should().Equal(new SKPoint(10, 20), new SKPoint(30, 40), new SKPoint(35, 35), new SKPoint(35.5f, 35.5f), new SKPoint(25.5f, 37.5f));
        }

        [Test]
        public void PathData_HorizontalVerticalAndClose_ContinueFromTheSubpathStart()
        {
            var path = PathData("M10 10 h20 v20 H5 V5 z l5 0");

            path.Points.Should().Equal(new SKPoint(10, 10), new SKPoint(30, 10), new SKPoint(30, 30), new SKPoint(5, 30), new SKPoint(5, 5), new SKPoint(15, 10));
            path.Verbs[^2].Should().Be(PathVerb.Close);
        }

        [Test]
        public void PathData_SmoothCurves_ReflectThePreviousControlPoint()
        {
            var cubic = PathData("M0 0 C10 0 20 10 20 20 S30 40 40 40");
            cubic.Points[4].Should().Be(new SKPoint(20, 30), "the reflection of (20,10) about (20,20)");

            // a smooth cubic after a line uses the current point as its first control point
            PathData("M0 0 L10 10 S20 20 30 30").Points[2].Should().Be(new SKPoint(10, 10));

            // T after Q reflects the quadratic control point (20,0) about (20,20) to (20,40); as cubic: p0 + 2/3 (c - p0)
            var quad = PathData("M0 0 Q20 0 20 20 T20 60");
            quad.Points[4].X.Should().BeApproximately(20, 1e-4f);
            quad.Points[4].Y.Should().BeApproximately(20 + 2f / 3 * 20, 1e-4f);
        }

        [Test]
        public void PathData_ArcFlags_MayBeWrittenWithoutSeparators()
        {
            var compact = PathData("M10 10 a5 5 0 1010 0");
            var spaced = PathData("M10 10 a5 5 0 1 0 10 0");

            compact.Points.Should().Equal(spaced.Points);
            compact.CurrentPoint.Should().Be(new SKPoint(20, 10));
            compact.Verbs.Count(v => v == PathVerb.Cubic).Should().Be(2, "a half circle is two quarter-circle curves");
        }

        [Test]
        public void PathData_StopsAtTheFirstError_KeepingWhatCameBefore()
        {
            PathData("M0 0 L10 10 L20 # L30 30").Verbs.Should().Equal(PathVerb.Move, PathVerb.Line);
            PathData("L10 10").IsEmpty.Should().BeTrue("a path must start with a move");
            PathData("M0 0 L1e999 0").Verbs.Should().Equal(PathVerb.Move);
        }

        #endregion

        #region Values

        [TestCase("#abc", 0xAA, 0xBB, 0xCC, 0xFF)]
        [TestCase("#aabbcc80", 0xAA, 0xBB, 0xCC, 0x80)]
        [TestCase("#abcd", 0xAA, 0xBB, 0xCC, 0xDD)]
        [TestCase("rgb(10, 20, 30)", 10, 20, 30, 255)]
        [TestCase("rgb(100%,0%,50%)", 255, 0, 128, 255)]
        [TestCase("rgba(10,20,30,0.5)", 10, 20, 30, 128)]
        [TestCase("rgb(10 20 30 / 50%)", 10, 20, 30, 128)]
        [TestCase("hsl(120, 100%, 25%)", 0, 128, 0, 255)]
        [TestCase("hsla(0, 100%, 50%, 0.25)", 255, 0, 0, 64)]
        [TestCase("RebeccaPurple", 0x66, 0x33, 0x99, 255)]
        [TestCase("lightgoldenrodyellow", 0xFA, 0xFA, 0xD2, 255)]
        [TestCase("transparent", 0, 0, 0, 0)]
        public void Colours_AreParsed(string text, int red, int green, int blue, int alpha)
        {
            SvgColors.TryParse(text, out var color).Should().BeTrue();
            color.Should().Be(new SKColor((byte)red, (byte)green, (byte)blue, (byte)alpha));
        }

        [TestCase("#ggg")]
        [TestCase("#12345")]
        [TestCase("rgb(1,2)")]
        [TestCase("notacolour")]
        [TestCase("url(#a)")]
        public void InvalidColours_AreRefused(string text) => SvgColors.TryParse(text, out _).Should().BeFalse();

        [TestCase("10", 10f)]
        [TestCase("1in", 96f)]
        [TestCase("72pt", 96f)]
        [TestCase("25.4mm", 96f)]
        [TestCase("2.54cm", 96f)]
        [TestCase("1pc", 16f)]
        [TestCase("4px", 4f)]
        public void AbsoluteLengths_AreConvertedToUserUnits(string text, float expected)
        {
            SvgLength.TryParse(text, out var length).Should().BeTrue();
            length.Resolve(0, 16).Should().BeApproximately(expected, 1e-3f);
        }

        [Test]
        public void RelativeLengths_ResolveAgainstTheirReference()
        {
            SvgLength.TryParse("50%", out var percent).Should().BeTrue();
            percent.Resolve(300, 16).Should().Be(150);
            SvgLength.TryParse("2em", out var em).Should().BeTrue();
            em.Resolve(300, 12).Should().Be(24);
            SvgLength.TryParse("10 px", out _).Should().BeFalse();
            SvgLength.TryParse("abc", out _).Should().BeFalse();
        }

        [Test]
        public void Transforms_ComposeFromLeftToRight()
        {
            var matrix = SvgValues.ParseTransform("translate(10,20) scale(2)")!.Value;
            matrix.MapPoint(1, 1).Should().Be(new SKPoint(12, 22));

            var rotation = SvgValues.ParseTransform("rotate(90 10 10)")!.Value;
            var point = rotation.MapPoint(20, 10);
            point.X.Should().BeApproximately(10, 1e-4f);
            point.Y.Should().BeApproximately(20, 1e-4f);

            SvgValues.ParseTransform("matrix(1 2 3 4 5 6)")!.Value.MapPoint(1, 1).Should().Be(new SKPoint(9, 12));
            SvgValues.ParseTransform("skewX(45)")!.Value.MapPoint(0, 10).X.Should().BeApproximately(10, 1e-4f);
            SvgValues.ParseTransform("translate(10) rotate(")!.Should().BeNull("a malformed list is ignored whole");
            SvgValues.ParseTransform("scale(1,2,3)").Should().BeNull();
        }

        [Test]
        public void PreserveAspectRatio_MeetSliceAndAlignment()
        {
            var viewBox = SKRect.Create(0, 0, 10, 10);
            var viewport = SKRect.Create(0, 0, 40, 20);

            SvgAspectRatio.Parse(null).ViewBoxTransform(viewBox, viewport).MapPoint(0, 0).Should().Be(new SKPoint(10, 0));
            SvgAspectRatio.Parse("xMaxYMax meet").ViewBoxTransform(viewBox, viewport).MapPoint(0, 0).Should().Be(new SKPoint(20, 0));
            SvgAspectRatio.Parse("xMinYMin slice").ViewBoxTransform(viewBox, viewport).MapPoint(10, 10).Should().Be(new SKPoint(40, 40));
            SvgAspectRatio.Parse("xMidYMid slice").ViewBoxTransform(viewBox, viewport).MapPoint(0, 0).Should().Be(new SKPoint(0, -10));
            SvgAspectRatio.Parse("none").ViewBoxTransform(viewBox, viewport).MapPoint(10, 10).Should().Be(new SKPoint(40, 20));
            SvgAspectRatio.Parse("bogus").Should().Be(SvgAspectRatio.Default);
        }

        #endregion

        #region Cascade and inheritance

        [Test]
        public void Cascade_PresentationAttribute_ThenStyleSheet_ThenStyleAttribute()
        {
            var shapes = Shapes("""
                <style>rect { fill: blue } .a { fill: green } #b { fill: yellow } * { stroke: none }</style>
                <rect width='1' height='1' fill='red'/>
                <rect class='a' width='1' height='1' fill='red'/>
                <rect id='b' class='a' width='1' height='1'/>
                <rect class='a' width='1' height='1' style='fill: black; /* comment */'/>
                """);

            shapes.Select(s => ((SolidPaint)s.Fill!).Color).Should().Equal(SKColors.Blue, new SKColor(0, 128, 0), SKColors.Yellow, SKColors.Black);
        }

        [Test]
        public void StyleSheet_SkipsAtRulesAndUnsupportedSelectors()
        {
            var shapes = Shapes("""
                <style>
                  @import url(https://example.invalid/evil.css);
                  @media print { rect { fill: yellow } }
                  @font-face { font-family: X; src: url(https://example.invalid/x.woff) }
                  g rect, rect:hover, rect[width] { fill: red }
                  rect { fill: #00f }
                </style>
                <g><rect width='1' height='1'/></g>
                """);

            ((SolidPaint)shapes.Single().Fill!).Color.Should().Be(SKColors.Blue);
        }

        [Test]
        public void InheritedProperties_FlowToChildren_NonInheritedDoNot()
        {
            var shape = Shape("""
                <g fill='#00ff00' stroke='red' stroke-width='3' stroke-dasharray='4 2' stroke-linecap='round' opacity='0.5'>
                  <rect width='10' height='10' fill-opacity='0.5'/>
                </g>
                """);

            ((SolidPaint)shape.Fill!).Color.Should().Be(new SKColor(0, 255, 0, 128));
            shape.StrokeStyle!.Width.Should().Be(3);
            shape.StrokeStyle.Cap.Should().Be(LineCap.Round);
            shape.StrokeStyle.Dash.Should().Equal(4, 2);
            shape.Opacity.Should().Be(1, "opacity is not inherited; the group carries it");
        }

        [Test]
        public void CurrentColor_UsesTheInheritedColourProperty()
        {
            var shape = Shape("<g color='#123456'><rect width='1' height='1' fill='currentColor' stroke='currentColor'/></g>");
            ((SolidPaint)shape.Fill!).Color.Should().Be(new SKColor(0x12, 0x34, 0x56));
            ((SolidPaint)shape.Stroke!).Color.Should().Be(new SKColor(0x12, 0x34, 0x56));
        }

        [Test]
        public void InvalidValues_AreIgnored_AndTheInheritedValueStays()
        {
            var shape = Shape("<g fill='#ff0000' stroke-width='2'><rect width='1' height='1' fill='bogus' stroke='black' stroke-width='-5' stroke-dasharray='5 -1'/></g>");
            ((SolidPaint)shape.Fill!).Color.Should().Be(SKColors.Red);
            shape.StrokeStyle!.Width.Should().Be(2);
            shape.StrokeStyle.Dash.Should().BeNull("a negative dash length makes a solid line");
        }

        [Test]
        public void DisplayNone_AndVisibilityHidden_DrawNothing_ButAVisibleChildOfAHiddenGroupIsDrawn()
        {
            Shapes("<rect width='1' height='1' display='none'/><g style='display:none'><rect width='1' height='1'/></g>").Should().BeEmpty();
            Shapes("<g visibility='hidden'><rect width='1' height='1'/><rect width='2' height='2' visibility='visible'/></g>").Should().ContainSingle();
        }

        #endregion

        #region Shapes, paint servers, references

        [Test]
        public void Rect_RadiiFollowSvgRules()
        {
            // a missing ry equals rx, and radii larger than half a side are clamped
            var rounded = Shape("<rect width='40' height='20' rx='30'/>");
            rounded.Path.Verbs.Count(v => v == PathVerb.Cubic).Should().Be(4);
            rounded.Path.ControlBounds.Should().Be(new SKRect(0, 0, 40, 20));

            Shapes("<rect width='0' height='10'/><circle r='0'/><ellipse rx='0' ry='5'/><polyline points='1 1'/>").Should().BeEmpty();
        }

        [Test]
        public void LinesAndPathsWithoutArea_AreNeverFilled_OnlyStroked()
        {
            // the default fill is black: a zero-area fill must not reach the PDF (PDFium draws it as a hairline)
            var line = Shape("<line x1='0' y1='5' x2='50' y2='5' stroke='red'/>");
            line.Fill.Should().BeNull();
            line.Stroke.Should().NotBeNull();

            Shape("<path d='M0 5 H50' stroke='red'/>").Fill.Should().BeNull();
            Shapes("<line x1='0' y1='5' x2='50' y2='5'/>").Should().BeEmpty("a line without a stroke paints nothing");
            Shape("<polyline points='0,0 10,10 20,0'/>").Fill.Should().NotBeNull("an open polyline with area is filled");
        }

        [Test]
        public void Gradient_InheritsStopsAndAttributesThroughHref_AndUsesTheBoundingBox()
        {
            var shape = Shape("""
                <defs>
                  <linearGradient id='base' x2='0' y2='1' spreadMethod='reflect'><stop offset='0' stop-color='red'/><stop offset='100%' stop-color='blue' stop-opacity='0.5'/></linearGradient>
                  <linearGradient id='derived' href='#base' gradientTransform='scale(0.5)'/>
                </defs>
                <rect x='10' y='20' width='100' height='50' fill='url(#derived)' fill-opacity='0.5'/>
                """);

            var gradient = (LinearGradientPaint)shape.Fill!;
            gradient.Start.Should().Be(new SKPoint(0, 0));
            gradient.End.Should().Be(new SKPoint(0, 1));
            gradient.Spread.Should().Be(GradientSpread.Reflect);
            gradient.Stops.Select(s => s.Color.Alpha).Should().Equal((byte)128, (byte)64);

            // unit square → bounding box, then the gradient transform
            gradient.Transform!.Value.MapPoint(1, 1).Should().Be(new SKPoint(60, 45));
        }

        [Test]
        public void Gradient_EdgeCases_SingleStopZeroRadiusAndMissingServer()
        {
            var single = Shape("<linearGradient id='g'><stop stop-color='lime'/></linearGradient><rect width='5' height='5' fill='url(#g)'/>");
            ((SolidPaint)single.Fill!).Color.Should().Be(SKColors.Lime);

            var zero = Shape("<radialGradient id='g' r='0'><stop stop-color='red'/><stop offset='1' stop-color='blue'/></radialGradient><rect width='5' height='5' fill='url(#g)'/>");
            ((SolidPaint)zero.Fill!).Color.Should().Be(SKColors.Blue);

            var fallback = Shape("<pattern id='p'/><rect width='5' height='5' fill='url(#p) #00f'/>");
            ((SolidPaint)fallback.Fill!).Color.Should().Be(SKColors.Blue);

            Shapes("<rect width='5' height='5' fill='url(#missing)'/>").Should().BeEmpty("a missing server without a fallback paints nothing");

            var focal = Shape("<radialGradient id='g' fx='0.2' fr='0.1'><stop stop-color='red'/><stop offset='1' stop-color='blue'/></radialGradient><rect width='5' height='5' fill='url(#g)'/>");
            var radial = (RadialGradientPaint)focal.Fill!;
            radial.StartCenter.Should().Be(new SKPoint(0.2f, 0.5f));
            radial.StartRadius.Should().Be(0.1f);
            radial.EndRadius.Should().Be(0.5f);
        }

        [Test]
        public void GradientHrefCycle_Terminates()
        {
            var shape = Shape("<linearGradient id='a' href='#b'/><linearGradient id='b' href='#a'><stop stop-color='red'/><stop offset='1' stop-color='blue'/></linearGradient><rect width='5' height='5' fill='url(#a)'/>");
            shape.Fill.Should().BeOfType<LinearGradientPaint>();
        }

        [Test]
        public void ClipPath_ObjectBoundingBoxUnits_MapToTheElement()
        {
            var root = Compile("<svg xmlns='http://www.w3.org/2000/svg' width='100' height='100'><clipPath id='c' clipPathUnits='objectBoundingBox'><rect width='0.5' height='1'/></clipPath><rect x='10' y='10' width='40' height='20' clip-path='url(#c)'/></svg>").Root;
            var clipped = Flatten(root).Single(d => d.Clip != null);
            clipped.Clip!.Path.ControlBounds.Should().Be(new SKRect(10, 10, 30, 30));
        }

        [Test]
        public void Use_DrawsTheReferencedElement_WithTheUsesStyle_AndRefusesCycles()
        {
            var shapes = Shapes("<defs><rect id='r' width='5' height='5'/></defs><use href='#r' x='10' fill='red'/><g id='g'><use href='#g'/></g>");
            ((SolidPaint)shapes.Single().Fill!).Color.Should().Be(SKColors.Red);

            var moved = Flatten(Compile("<svg xmlns='http://www.w3.org/2000/svg'><defs><rect id='r' width='5' height='5'/></defs><use href='#r' x='10' y='3'/></svg>").Root)
                .Single(d => d.Transform != null);
            moved.Transform!.Value.MapPoint(0, 0).Should().Be(new SKPoint(10, 3));
        }

        [Test]
        public void Text_IsCollectedInRuns_WithChunksAtAbsolutePositions()
        {
            var compiled = Compile("""
                <svg xmlns='http://www.w3.org/2000/svg'>
                  <text x='5 6 7' y='10' font-size='20' text-anchor='middle' font-weight='bold' fill='#f00'>
                    A  <tspan x='50' dy='2em' font-style='italic' text-anchor='end'>B</tspan> C
                  </text>
                </svg>
                """);

            var runs = compiled.Texts.Single().Runs;
            runs.Select(r => r.Text).Should().Equal("A ", "B", " C");
            runs[0].X.Should().Be(5);
            runs[0].Y.Should().Be(10);
            runs[0].Anchor.Should().Be(SvgTextAnchor.Middle);
            runs[0].FontWeight.Should().Be(700);
            runs[0].Fill.Should().Be(SKColors.Red);
            runs[1].X.Should().Be(50);
            runs[1].Dy.Should().Be(40);
            runs[1].Italic.Should().BeTrue();
            runs[1].Anchor.Should().Be(SvgTextAnchor.End);
            runs[2].X.Should().BeNull();
        }

        #endregion
    }
}
