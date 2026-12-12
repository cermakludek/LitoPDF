#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using AwesomeAssertions;
using LitoPDF.Drawing;
using LitoPDF.Drawing.Vector;
using LitoPDF.Elements;
using LitoPDF.Fluent;
using LitoPDF.Helpers;
using LitoPDF.Infrastructure;
using LitoPDF.Pdf.Objects;
using LitoPDF.Pdf.Reading;
using NUnit.Framework;
using SkiaSharp;
using UglyToad.PdfPig;

namespace LitoPDF.UnitTests.Pdf
{
    /// <summary>
    /// The vector drawing contract of the canvas (docs/adr/0004-vector-drawing.md) in LitoPDF's own writer: graphics state,
    /// transformation, paths, fill rules, strokes, clipping, gradients as shading patterns with soft masks, opacity; tagging,
    /// PDF/A, encryption and determinism. The content streams are written uncompressed and read as text.
    /// </summary>
    public class VectorDrawingTests
    {
        private static readonly DateTime Date = new(2026, 12, 12, 10, 0, 0, DateTimeKind.Utc);

        private static DocumentMetadata Metadata(PdfAccessibility accessibility = PdfAccessibility.None,
            PdfConformance conformance = PdfConformance.None, PdfEncryption? encryption = null) => new()
        {
            Title = "Vector drawing",
            Language = "cs-CZ",
            CreationDate = Date,
            ModifiedDate = Date,
            Accessibility = accessibility,
            PdfConformance = conformance,
            Encryption = encryption,
            Compression = PdfCompression.None
        };

        private static IDocument Drawing(DrawVectors drawing, DocumentMetadata? metadata = null, string? alternativeText = null) =>
            Document.Create(document => document.Page(page =>
            {
                page.Size(200, 200);
                page.Margin(0);
                page.Content().Element(content =>
                {
                    if (alternativeText != null)
                        content = content.AlternativeText(alternativeText);
                    content.VectorDrawing(drawing);
                });
            })).WithMetadata(metadata ?? Metadata());

        private static byte[] Pdf(DrawVectors drawing, DocumentMetadata? metadata = null, string? alternativeText = null) =>
            PdfWriterScope.GenerateWithLitoPdf(Drawing(drawing, metadata, alternativeText));

        private static string Raw(DrawVectors drawing, DocumentMetadata? metadata = null, string? alternativeText = null) =>
            Encoding.Latin1.GetString(Pdf(drawing, metadata, alternativeText));

        /// <summary>The page's content stream (the first stream of the page with <c>q</c> … from the canvas), uncompressed.</summary>
        private static string PageContent(byte[] pdf, string? password = null)
        {
            var reader = new PdfFileReader(pdf, password);
            var page = reader.Pages[0];
            var stream = (PdfStreamObject)reader.Resolve(page.Dictionary["Contents"]);
            return Encoding.Latin1.GetString(PdfFilters.Decode(stream.Dictionary, stream.Data, reader.ResolveOrNull));
        }

        private static readonly SKColor Red = new(255, 0, 0);
        private static readonly SKColor Blue = new(0, 0, 255);

        private static VectorPath Square(float x = 10, float y = 10, float size = 50) => new VectorPath().AddRectangle(x, y, size, size);

        #region Graphics state and transformation

        [Test]
        public void SaveAndRestore_AreQAndQ_AroundTheDrawing()
        {
            var content = PageContent(Pdf((canvas, _) =>
            {
                canvas.Save();
                canvas.FillPath(Square(), new SolidPaint(Red), FillRule.NonZero);
                canvas.Restore();
            }));

            // the element's own save around the handler and the handler's save
            Regex.Matches(content, @"^q$", RegexOptions.Multiline).Count.Should().Be(2);
            Regex.Matches(content, @"^Q$", RegexOptions.Multiline).Count.Should().Be(2);
            content.IndexOf("q\nq\n", StringComparison.Ordinal).Should().BeLessThan(content.IndexOf("\nf\n", StringComparison.Ordinal));
        }

        [Test]
        public void FillPath_WritesPageCoordinates_ThroughTheCurrentTransformation()
        {
            var content = PageContent(Pdf((canvas, _) =>
            {
                canvas.Transform(SKMatrix.CreateTranslation(20, 30));
                canvas.Transform(SKMatrix.CreateScale(2, 2));
                canvas.FillPath(new VectorPath().MoveTo(0, 0).LineTo(10, 0).LineTo(10, 10).Close(), new SolidPaint(Red), FillRule.NonZero);
            }));

            // (0,0) → (20,30) in layout space → (20, 200 − 30) on the page; (10,10) → (40,50) → (40,150)
            content.Should().Contain("1 0 0 rg\n20 170 m\n40 170 l\n40 150 l\nh\nf\n");
        }

        [Test]
        public void ColourAndAlpha_SetInsideASavedState_AreWrittenAgainAfterRestore()
        {
            var content = PageContent(Pdf((canvas, _) =>
            {
                canvas.FillPath(Square(), new SolidPaint(Red), FillRule.NonZero);
                canvas.Save();
                canvas.FillPath(Square(), new SolidPaint(Blue.WithAlpha(128)), FillRule.NonZero);
                canvas.Restore();
                canvas.FillPath(Square(), new SolidPaint(Red), FillRule.NonZero);
            }));

            // after Q the red fill and the opaque state are in effect again, so nothing is repeated for the third square;
            // the tracked state follows q/Q exactly
            var afterRestore = content[(content.LastIndexOf("Q\n", content.LastIndexOf("\nf\n", StringComparison.Ordinal), StringComparison.Ordinal) + 2)..];
            afterRestore.Should().NotContain(" rg").And.NotContain(" gs");
            content.Should().Contain("0 0 1 rg");
        }

        [Test]
        public void Restore_WithoutSave_Throws()
        {
            var action = () => Pdf((canvas, _) => canvas.Restore());
            action.Should().Throw<Exception>().Where(x => x.ToString().Contains("without a matching Save"));
        }

        [Test]
        public void PerspectiveTransformation_IsRefused()
        {
            var matrix = SKMatrix.Identity;
            matrix.Persp0 = 0.01f;
            var action = () => Pdf((canvas, _) => canvas.Transform(matrix));
            action.Should().Throw<Exception>().Where(x => x.ToString().Contains("perspective"));
        }

        #endregion

        #region Paths

        [Test]
        public void FillRules_AreFAndFStar()
        {
            var content = PageContent(Pdf((canvas, _) =>
            {
                canvas.FillPath(Square(), new SolidPaint(Red), FillRule.NonZero);
                canvas.FillPath(Square(), new SolidPaint(Red), FillRule.EvenOdd);
            }));

            content.Should().Contain("h\nf\n").And.Contain("h\nf*\n");
        }

        [Test]
        public void CubicAndQuadraticCurves_AreCurveOperators()
        {
            var content = PageContent(Pdf((canvas, _) =>
                canvas.StrokePath(new VectorPath().MoveTo(0, 100).CubicTo(10, 90, 20, 90, 30, 100).QuadTo(45, 70, 60, 100),
                    new SolidPaint(Red), new StrokeStyle(1))));

            content.Should().Contain("0 100 m\n10 110 20 110 30 100 c\n");

            // the quadratic curve from (30,100) over (45,70) to (60,100) as a cubic: control points at 2/3 towards (45,70)
            content.Should().Contain("40 120 50 120 60 100 c\n");
        }

        [Test]
        public void EmptyPath_PaintsNothing()
        {
            var content = PageContent(Pdf((canvas, _) =>
            {
                canvas.FillPath(new VectorPath(), new SolidPaint(Red), FillRule.NonZero);
                canvas.StrokePath(new VectorPath().MoveTo(1, 1), new SolidPaint(Red), new StrokeStyle(1));
            }));

            content.Should().NotContain(" m\n");
        }

        #endregion

        #region Strokes

        [Test]
        public void StrokeStyle_WritesWidthCapJoinMiterLimitAndDash()
        {
            var content = PageContent(Pdf((canvas, _) => canvas.StrokePath(Square(), new SolidPaint(Red),
                new StrokeStyle(3) { Cap = LineCap.Round, Join = LineJoin.Bevel, MiterLimit = 5, Dash = [6, 2], DashOffset = 1 })));

            content.Should().Contain("1 0 0 RG\n3 w\n1 J\n2 j\n5 M\n[6 2] 1 d\n");
            content.Should().Contain("h\nS\n");
        }

        [Test]
        public void StrokeLengths_ScaleWithAUniformTransformation()
        {
            var content = PageContent(Pdf((canvas, _) =>
            {
                canvas.Transform(SKMatrix.CreateScale(2, 2));
                canvas.StrokePath(Square(), new SolidPaint(Red), new StrokeStyle(1.5f) { Dash = [3, 1] });
            }));

            content.Should().Contain("3 w\n").And.Contain("[6 2] 0 d\n");
            content.Should().NotContain(" cm\n");
        }

        [Test]
        public void StrokeUnderAnUnequalScale_GoesThroughTheMatrix()
        {
            var content = PageContent(Pdf((canvas, _) =>
            {
                canvas.Transform(SKMatrix.CreateScale(3, 1));
                canvas.StrokePath(Square(), new SolidPaint(Red), new StrokeStyle(2));
            }));

            // q, the page transformation with the scale, the path in its own coordinates, the width unscaled
            content.Should().MatchRegex(@"q\n3 0 0 -1 0 200 cm\n2 w\n(.|\n)*10 10 m\n60 10 l\n60 60 l\n10 60 l\nh\nS\nQ\n");
        }

        [Test]
        public void BorderAfterAStyledStroke_GetsTheDefaultsBack()
        {
            var raw = Encoding.Latin1.GetString(PdfWriterScope.GenerateWithLitoPdf(Document.Create(document => document.Page(page =>
            {
                page.Size(200, 200);
                page.Content().Column(column =>
                {
                    // a styled stroke and, in the same saved state, the stroked rectangle a uniform border draws
                    column.Item().Height(50).VectorDrawing((canvas, _) =>
                    {
                        canvas.StrokePath(Square(0, 0, 20), new SolidPaint(Red),
                            new StrokeStyle(2) { Join = LineJoin.Round, Cap = LineCap.Round, Dash = [2, 2] });
                        canvas.DrawStrokedRectangle(new Position(25, 0), new Size(20, 20), 1, Colors.Black);
                    });
                });
            })).WithMetadata(Metadata())));

            var border = raw.IndexOf(" re S", StringComparison.Ordinal);
            var before = raw[..border];
            before.Should().Contain("0 J\n").And.Contain("0 j\n").And.Contain("[] 0 d\n");
        }

        #endregion

        #region Clipping

        [Test]
        public void ClipPath_IsWN_InsideTheSavedState()
        {
            var content = PageContent(Pdf((canvas, _) =>
            {
                canvas.Save();
                canvas.ClipPath(new VectorPath().AddEllipse(50, 50, 30, 30), FillRule.NonZero);
                canvas.FillPath(Square(0, 0, 100), new SolidPaint(Red), FillRule.NonZero);
                canvas.Restore();
                canvas.Save();
                canvas.ClipPath(Square(), FillRule.EvenOdd);
                canvas.Restore();
            }));

            content.Should().MatchRegex(@"q\n80 150 m\n(.|\n)*h\nW n\n(.|\n)*h\nf\nQ\n");
            content.Should().Contain("h\nW* n\n");
        }

        [Test]
        public void EmptyClipPath_ClipsEverything()
        {
            var content = PageContent(Pdf((canvas, _) =>
            {
                canvas.Save();
                canvas.ClipPath(new VectorPath(), FillRule.NonZero);
                canvas.Restore();
            }));

            content.Should().Contain("0 200 m\n0 200 l\n0 200 l\n0 200 l\nh\nW n\n");
        }

        #endregion

        #region Gradients

        private static readonly GradientStop[] TwoStops = [new(0, Red), new(1, Blue)];

        [Test]
        public void LinearGradient_IsAnAxialShadingPattern_WithAnExponentialFunction()
        {
            var pdf = Pdf((canvas, _) => canvas.FillPath(Square(), new LinearGradientPaint(new SKPoint(10, 0), new SKPoint(60, 0), TwoStops),
                FillRule.NonZero));
            var raw = Encoding.Latin1.GetString(pdf);
            var content = PageContent(pdf);

            content.Should().MatchRegex(@"q\n/Pattern cs /P1 scn\n10 190 m\n(.|\n)*h\nf\nQ\n");
            raw.Should().MatchRegex(@"/Pattern <</P1 \d+ 0 R>>");
            raw.Should().Contain("/Type /Pattern /PatternType 2 /Shading <</ShadingType 2 /ColorSpace /DeviceRGB /Coords [10 0 60 0] " +
                                 "/Function <</FunctionType 2 /Domain [0 1] /C0 [1 0 0] /C1 [0 0 1] /N 1>> /Extend [true true]>> " +
                                 "/Matrix [1 0 0 -1 0 200]");
            raw.Should().NotContain("/SMask", "an opaque gradient needs no soft mask");
            raw.Should().NotContain("/Group", "nothing on the page is transparent");
        }

        [Test]
        public void SeveralStops_AreStitched_AndAHardStopLeavesNoEmptyInterval()
        {
            var stops = new[] { new GradientStop(0.2f, Red), new GradientStop(0.5f, Red), new GradientStop(0.5f, Blue), new GradientStop(0.8f, SKColors.Lime) };
            var raw = Raw((canvas, _) => canvas.FillPath(Square(), new LinearGradientPaint(new SKPoint(10, 0), new SKPoint(60, 0), stops),
                FillRule.NonZero));

            // stops padded to 0 and 1: [0 0.2] red, [0.2 0.5] red, (0.5 0.5) skipped, [0.5 0.8] blue → green, [0.8 1] green
            raw.Should().Contain("/FunctionType 3 /Domain [0 1] /Functions [");
            raw.Should().Contain("/Bounds [0.2 0.5 0.8] /Encode [0 1 0 1 0 1 0 1]");
        }

        [TestCase((int)GradientSpread.Pad, "/Extend [true true]")]
        [TestCase((int)GradientSpread.None, "/Extend [false false]")]
        public void SpreadPadAndNone_AreExtend(int spread, string extend)
        {
            var raw = Raw((canvas, _) => canvas.FillPath(Square(), new LinearGradientPaint(new SKPoint(20, 0), new SKPoint(30, 0), TwoStops, (GradientSpread)spread),
                FillRule.NonZero));

            raw.Should().Contain(extend);
            raw.Should().NotContain("/ShadingType 2 /ColorSpace /DeviceRGB /Coords [20 0 30 0] /Domain");
        }

        [TestCase((int)GradientSpread.Repeat, "/Encode [0 1 0 1 0 1 0 1 0 1]")]
        [TestCase((int)GradientSpread.Reflect, "/Encode [1 0 0 1 1 0 0 1 1 0]")]
        public void SpreadRepeatAndReflect_StitchOnePeriodPerUnitOfTheDomain(int spread, string encode)
        {
            // the square spans x 10…60, the gradient 20…30: t from −1 to 4, five periods
            var raw = Raw((canvas, _) => canvas.FillPath(Square(), new LinearGradientPaint(new SKPoint(20, 0), new SKPoint(30, 0), TwoStops, (GradientSpread)spread),
                FillRule.NonZero));

            raw.Should().Contain("/Coords [10 0 60 0] /Domain [-1 4] /Function <</FunctionType 3 /Domain [-1 4] /Functions [");
            raw.Should().Contain("/Bounds [0 1 2 3] " + encode);
        }

        [Test]
        public void RadialGradient_IsARadialShading_WithBothCircles()
        {
            var raw = Raw((canvas, _) => canvas.FillPath(Square(),
                new RadialGradientPaint(new SKPoint(30, 30), 5, new SKPoint(35, 35), 25, TwoStops), FillRule.NonZero));

            raw.Should().Contain("/ShadingType 3 /ColorSpace /DeviceRGB /Coords [30 30 5 35 35 25]");
        }

        [Test]
        public void GradientTransform_ComesBeforeThePageTransformation_InThePatternMatrix()
        {
            var raw = Raw((canvas, _) =>
            {
                canvas.Transform(SKMatrix.CreateTranslation(5, 5));
                canvas.FillPath(Square(), new LinearGradientPaint(new SKPoint(0, 0), new SKPoint(1, 0), TwoStops,
                    Transform: SKMatrix.CreateScale(50, 50)), FillRule.NonZero);
            });

            raw.Should().Contain("/Matrix [50 0 0 -50 5 195]");
        }

        [Test]
        public void TranslucentStops_AddALuminositySoftMask_WithAGreyShading()
        {
            var stops = new[] { new GradientStop(0, Red), new GradientStop(1, Red.WithAlpha(0)) };
            var pdf = Pdf((canvas, _) => canvas.FillPath(Square(), new LinearGradientPaint(new SKPoint(10, 0), new SKPoint(60, 0), stops),
                FillRule.NonZero));
            var raw = Encoding.Latin1.GetString(pdf);

            PageContent(pdf).Should().MatchRegex(@"q\n/M1 gs\n/Pattern cs /P1 scn\n");
            raw.Should().MatchRegex(@"/ExtGState <</M1 \d+ 0 R>>");
            raw.Should().MatchRegex(@"/Type /ExtGState /SMask <</Type /Mask /S /Luminosity /G \d+ 0 R>> /ca 1 /CA 1");
            raw.Should().Contain("/Type /XObject /Subtype /Form /BBox [10 140 60 190] " +
                                 "/Group <</Type /Group /S /Transparency /CS /DeviceGray>>");
            raw.Should().Contain("/ShadingType 2 /ColorSpace /DeviceGray /Coords [10 0 60 0] " +
                                 "/Function <</FunctionType 2 /Domain [0 1] /C0 [1] /C1 [0] /N 1>>");
            raw.Should().Contain("q 1 0 0 -1 0 200 cm /Sh1 sh Q");

            // the page blends in DeviceRGB (ISO 19005-2 6.2.10)
            raw.Should().Contain("/Group <</Type /Group /S /Transparency /CS /DeviceRGB>>");
        }

        [Test]
        public void GradientStroke_UsesTheStrokingPattern()
        {
            var content = PageContent(Pdf((canvas, _) => canvas.StrokePath(Square(),
                new LinearGradientPaint(new SKPoint(10, 0), new SKPoint(60, 0), TwoStops), new StrokeStyle(4))));

            content.Should().MatchRegex(@"q\n/Pattern CS /P1 SCN\n4 w\n(.|\n)*h\nS\nQ\n");
        }

        [Test]
        public void DegenerateGradient_PaintsItsLastColour()
        {
            var content = PageContent(Pdf((canvas, _) => canvas.FillPath(Square(),
                new LinearGradientPaint(new SKPoint(10, 10), new SKPoint(10, 10), TwoStops), FillRule.NonZero)));

            content.Should().Contain("0 0 1 rg\n").And.NotContain("/Pattern");
        }

        [Test]
        public void SameGradientOnTwoPages_GetsAPatternResourceOnEachPage()
        {
            var raw = Encoding.Latin1.GetString(PdfWriterScope.GenerateWithLitoPdf(Document.Create(document =>
            {
                for (var i = 0; i < 2; i++)
                {
                    document.Page(page =>
                    {
                        page.Size(100, 100);
                        page.Content().VectorDrawing((canvas, _) => canvas.FillPath(Square(),
                            new LinearGradientPaint(new SKPoint(10, 0), new SKPoint(60, 0), TwoStops), FillRule.NonZero));
                    });
                }
            }).WithMetadata(Metadata())));

            raw.Should().MatchRegex(@"/Pattern <</P1 \d+ 0 R>>").And.MatchRegex(@"/Pattern <</P2 \d+ 0 R>>");
        }

        #endregion

        #region Opacity

        [Test]
        public void Opacity_MultipliesTheAlphaOfFills_AndNests()
        {
            var raw = Raw((canvas, _) =>
            {
                canvas.Save();
                canvas.MultiplyOpacity(0.5f);
                canvas.FillPath(Square(), new SolidPaint(Red), FillRule.NonZero);
                canvas.Save();
                canvas.MultiplyOpacity(0.5f);
                canvas.FillPath(Square(), new SolidPaint(Red.WithAlpha(128)), FillRule.NonZero);
                canvas.Restore();
                canvas.Restore();
                canvas.FillPath(Square(), new SolidPaint(Red), FillRule.NonZero);
            });

            // 255 × 0.5 = 128 → 0.502; 128 × 0.25 = 32 → 0.1255; afterwards opaque again: Q restores the initial state
            raw.Should().Contain("/ca 0.502 /CA 0.502").And.Contain("/ca 0.1255 /CA 0.1255").And.NotContain("/ca 1 ");
            var content = PageContent(Encoding.Latin1.GetBytes(raw));
            content[content.LastIndexOf("Q\n", content.LastIndexOf("\nf\n", StringComparison.Ordinal), StringComparison.Ordinal)..]
                .Should().NotContain(" gs");
            raw.Should().Contain("/Group <</Type /Group /S /Transparency /CS /DeviceRGB>>");
        }

        [Test]
        public void Opacity_AppliesToImages()
        {
            using var bitmap = new SKBitmap(4, 4);
            bitmap.Erase(SKColors.Green);
            using var image = SKImage.FromBitmap(bitmap);

            var content = PageContent(Pdf((canvas, _) =>
            {
                canvas.MultiplyOpacity(0.25f);
                canvas.DrawImage(image, new Position(10, 20), new Size(30, 40));
            }));

            // the image in its rectangle at (10, 20) of the layout: bottom-left (10, 200 − 60)
            content.Should().Contain("/G1 gs\nq 30 0 0 40 10 140 cm /Im1 Do Q\n");
        }

        [Test]
        public void ZeroOpacity_DrawsNothing()
        {
            var content = PageContent(Pdf((canvas, _) =>
            {
                canvas.MultiplyOpacity(0);
                canvas.FillPath(Square(), new SolidPaint(Red), FillRule.NonZero);
                canvas.FillPath(Square(), new LinearGradientPaint(new SKPoint(0, 0), new SKPoint(1, 0), TwoStops), FillRule.NonZero);
            }));

            content.Should().NotContain(" f\n");
        }

        #endregion

        #region Tagging, PDF/A, encryption, determinism

        /// <summary>Marked-content sequences and saved graphics states nest properly: no q/Q pair crosses a BDC/BMC … EMC.</summary>
        private static void ShouldNestProperly(string content)
        {
            var stack = new Stack<string>();
            foreach (var line in content.Split('\n'))
            {
                if (line == "q" || line.StartsWith("q ", StringComparison.Ordinal) && !line.EndsWith(" Q", StringComparison.Ordinal))
                    stack.Push("q");
                else if (line == "Q")
                    stack.Pop().Should().Be("q", "Q closes the innermost q");
                else if (line.EndsWith(" BDC", StringComparison.Ordinal) || line.EndsWith(" BMC", StringComparison.Ordinal))
                    stack.Push("mc");
                else if (line == "EMC")
                    stack.Pop().Should().Be("mc", "EMC closes the innermost marked content");
            }

            stack.Should().BeEmpty();
        }

        [Test]
        public void TaggedFigure_TagsItsPaths_AndNestsWithSavedStates()
        {
            var pdf = Pdf((canvas, _) =>
            {
                canvas.FillPath(Square(), new SolidPaint(Red), FillRule.NonZero);
                canvas.Save();
                canvas.ClipPath(new VectorPath().AddEllipse(50, 50, 20, 20), FillRule.NonZero);
                canvas.FillPath(Square(), new LinearGradientPaint(new SKPoint(0, 0), new SKPoint(60, 0),
                    [new GradientStop(0, Red), new GradientStop(1, Red.WithAlpha(0))]), FillRule.NonZero);
                canvas.Restore();
            }, Metadata(PdfAccessibility.PdfUA1), alternativeText: "Červený čtverec s přechodem");

            var content = PageContent(pdf);
            content.Should().Contain("/Figure <</MCID 0>> BDC");
            content.Should().NotContain("/Artifact");
            ShouldNestProperly(content);

            using var document = PdfDocument.Open(pdf);
            document.GetPage(1).Should().NotBeNull();
        }

        [Test]
        public void DecorativeDrawing_IsAnArtifact()
        {
            var raw = Encoding.Latin1.GetString(PdfWriterScope.GenerateWithLitoPdf(Document.Create(document => document.Page(page =>
            {
                page.Size(200, 200);
                page.Content().Column(column =>
                {
                    column.Item().Text("Text");
                    column.Item().Height(50).Decorative().VectorDrawing((canvas, _) =>
                    {
                        canvas.Save();
                        canvas.ClipPath(Square(), FillRule.NonZero);
                        canvas.StrokePath(Square(), new SolidPaint(Red), new StrokeStyle(2));
                        canvas.Restore();
                    });
                });
            })).WithMetadata(Metadata(PdfAccessibility.PdfUA1))));

            raw.Should().Contain("/Artifact BMC\n").And.NotContain("/Figure");
        }

        [Test]
        public void PdfA2u_WithGradientsAndOpacity_KeepsTheOutputIntentAndTheBlendingSpace()
        {
            var raw = Raw((canvas, _) =>
            {
                canvas.MultiplyOpacity(0.5f);
                canvas.FillPath(Square(), new RadialGradientPaint(new SKPoint(30, 30), 0, new SKPoint(30, 30), 30,
                    [new GradientStop(0, Blue), new GradientStop(1, Blue.WithAlpha(0))], GradientSpread.Repeat), FillRule.NonZero);
            }, Metadata(conformance: PdfConformance.PdfA2u));

            raw.Should().Contain("/OutputIntents");
            raw.Should().Contain("/Group <</Type /Group /S /Transparency /CS /DeviceRGB>>");
            raw.Should().Contain("/S /Luminosity").And.Contain("/ca 0.502 /CA 0.502");

            // nothing PDF/A-2 forbids in a graphics state or a shading (ISO 19005-2 6.2.5, 6.2.10)
            raw.Should().NotContain("/TR").And.NotContain("/BM").And.NotContain("/HTP").And.NotContain("/FunctionType 4");
        }

        [Test]
        public void EncryptedDocument_EncryptsTheSoftMaskStream_AndReadsBack()
        {
            var encryption = new PdfEncryption { UserPassword = "user", OwnerPassword = "owner", RandomNumberGenerator = new Merging.CountingRandom(5) };
            DrawVectors drawing = (canvas, _) => canvas.FillPath(Square(), new LinearGradientPaint(new SKPoint(10, 0), new SKPoint(60, 0),
                [new GradientStop(0, Red), new GradientStop(1, Red.WithAlpha(0))]), FillRule.NonZero);

            var pdf = Pdf(drawing, Metadata(encryption: encryption));
            PdfWriterScope.Keep("vector-drawing-encrypted.password-user", pdf);

            Encoding.Latin1.GetString(pdf).Should().NotContain("/Sh1 sh", "the soft mask's content stream is encrypted");

            var reader = new PdfFileReader(pdf, "user");
            reader.IsEncrypted.Should().BeTrue();
            var resources = (PdfDictionary)reader.Resolve(reader.Pages[0].Resources);
            var states = (PdfDictionary)reader.Resolve(resources["ExtGState"]);
            var state = (PdfDictionary)reader.Resolve(states["M1"]);
            var mask = (PdfDictionary)reader.Resolve(state["SMask"]);
            var group = (PdfStreamObject)reader.Resolve(mask["G"]);
            Encoding.Latin1.GetString(PdfFilters.Decode(group.Dictionary, group.Data, reader.ResolveOrNull)).Should().Contain("/Sh1 sh");

            using var document = PdfDocument.Open(pdf, new ParsingOptions { Password = "user" });
            document.NumberOfPages.Should().Be(1);
        }

        [Test]
        public void TaggedEncryptedDocument_WithObjectStreams_ReadsBack()
        {
            var encryption = new PdfEncryption { UserPassword = "user", OwnerPassword = "owner", RandomNumberGenerator = new Merging.CountingRandom(7) };
            var pdf = Pdf((canvas, _) => canvas.StrokePath(Square(), new RadialGradientPaint(new SKPoint(30, 30), 0, new SKPoint(30, 30), 30, TwoStops),
                new StrokeStyle(3)), Metadata(PdfAccessibility.PdfUA1, encryption: encryption), alternativeText: "Kruh");
            PdfWriterScope.Keep("vector-drawing-tagged-encrypted.password-user", pdf);

            Encoding.Latin1.GetString(pdf).Should().Contain("/Type /ObjStm");
            PageContent(pdf, "user").Should().Contain("/Pattern CS /P1 SCN");
        }

        [Test]
        public void Generation_IsDeterministic()
        {
            DrawVectors drawing = (canvas, _) =>
            {
                canvas.Save();
                canvas.MultiplyOpacity(0.7f);
                canvas.ClipPath(new VectorPath().AddRoundedRectangle(5, 5, 150, 150, CornerRadii.Uniform(20)), FillRule.NonZero);
                canvas.FillPath(Square(0, 0, 200), new RadialGradientPaint(new SKPoint(80, 80), 0, new SKPoint(80, 80), 40,
                    [new GradientStop(0, Red), new GradientStop(1, Blue.WithAlpha(60))], GradientSpread.Reflect), FillRule.NonZero);
                canvas.Restore();
            };

            var first = Pdf(drawing, Metadata(PdfAccessibility.PdfUA1, PdfConformance.PdfA2a), "Přechod");
            var second = Pdf(drawing, Metadata(PdfAccessibility.PdfUA1, PdfConformance.PdfA2a), "Přechod");
            second.Should().Equal(first);
            PdfWriterScope.Keep("vector-drawing-pdfa2a-pdfua1", first);
        }

        [Test]
        public void UnbalancedSave_FailsThePage()
        {
            var document = Document.Create(document => document.Page(page =>
            {
                page.Size(100, 100);
                page.Content().Element(new UnbalancedSave());
            })).WithMetadata(Metadata());

            var action = () => PdfWriterScope.GenerateWithLitoPdf(document);
            action.Should().Throw<Exception>().Where(x => x.ToString().Contains("not restored"));
        }

        private sealed class UnbalancedSave : Element
        {
            internal override SpacePlan Measure(Size availableSpace) => SpacePlan.FullRender(Size.Zero);

            internal override void Draw(Size availableSpace) => Canvas.Save();
        }

        #endregion
    }
}
