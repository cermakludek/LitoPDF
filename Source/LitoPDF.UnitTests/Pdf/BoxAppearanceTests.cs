#nullable enable
using System;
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
    /// The box appearance (docs/adr/0006-box-appearance.md) in LitoPDF's own writer: rounded corners, border alignment, side
    /// colours, dashes, gradients, shadows (luminosity soft mask of a blurred raster), group opacity (transparency group form
    /// XObjects) with tagging inside, PDF/A, encryption and determinism. Content streams are written uncompressed.
    /// </summary>
    public class BoxAppearanceTests
    {
        private static readonly DateTime Date = new(2026, 12, 12, 10, 0, 0, DateTimeKind.Utc);

        private static DocumentMetadata Metadata(PdfAccessibility accessibility = PdfAccessibility.None,
            PdfConformance conformance = PdfConformance.None, PdfEncryption? encryption = null) => new()
        {
            Title = "Box appearance",
            Language = "cs-CZ",
            CreationDate = Date,
            ModifiedDate = Date,
            Accessibility = accessibility,
            PdfConformance = conformance,
            Encryption = encryption,
            Compression = PdfCompression.None
        };

        /// <summary>A 200 × 200 page whose content is a 100 × 50 box at (50, 50).</summary>
        private static byte[] Pdf(Action<IContainer> box, DocumentMetadata? metadata = null) =>
            PdfWriterScope.GenerateWithLitoPdf(Document.Create(document => document.Page(page =>
            {
                page.Size(200, 200);
                page.Margin(0);
                page.Content().Padding(50).Width(100).Height(50).Element(box);
            })).WithMetadata(metadata ?? Metadata()));

        private static string PageContent(byte[] pdf, string? password = null)
        {
            var reader = new PdfFileReader(pdf, password);
            var stream = (PdfStreamObject)reader.Resolve(reader.Pages[0].Dictionary["Contents"]);
            return Encoding.Latin1.GetString(PdfFilters.Decode(stream.Dictionary, stream.Data, reader.ResolveOrNull));
        }

        private static string Raw(byte[] pdf) => Encoding.Latin1.GetString(pdf);

        #region Plain boxes keep their output

        [Test]
        public void BackgroundAndBorder_InEitherOrder_AreOneBox_WithTheFormerOutput()
        {
            var first = PageContent(Pdf(x => x.Background(Colors.Red.Medium).Border(2).BorderColor(Colors.Blue.Medium)));
            var second = PageContent(Pdf(x => x.Border(2).BorderColor(Colors.Blue.Medium).Background(Colors.Red.Medium)));

            second.Should().Be(first);

            // background rectangle, then the border as one stroked rectangle along the edge
            first.Should().Contain("50 100 100 50 re f\n").And.Contain("2 w\n50 100 100 50 re S\n");
        }

        [Test]
        public void BoxCalls_InAChain_StyleOneElement()
        {
            var container = new Container();
            var box = container.Shadow("#40000000", 0, 2, 4).Background(Colors.White).CornerRadius(6).Border(1).BorderAlignmentInside().ClipContent();

            box.Should().BeOfType<StyledBox>();
            container.Child.Should().BeSameAs(box);

            var styled = (StyledBox)box;
            styled.BackgroundColor.Should().Be(Colors.White);
            styled.RadiusTopLeft.Should().Be(6);
            styled.Top.Should().Be(1);
            styled.BorderAlignment.Should().Be(BorderAlignment.Inside);
            styled.Shadows.Should().ContainSingle();
            styled.ClipContent.Should().BeTrue();
        }

        [Test]
        public void SecondBackground_DrawsInsideTheFirst()
        {
            var container = new Container();
            var outer = container.Background(Colors.Red.Medium);
            var inner = outer.Background(Colors.Blue.Medium);

            inner.Should().NotBeSameAs(outer);
            ((StyledBox)outer).Child.Should().BeSameAs(inner);
        }

        #endregion

        #region Rounded corners and border alignment

        [Test]
        public void CornerRadius_FillsTheBackgroundWithCurves()
        {
            var content = PageContent(Pdf(x => x.CornerRadius(10).Background(Colors.Red.Medium)));

            // from the end of the top-left corner (60, 50) → page (60, 150), clockwise with a cubic curve per corner
            content.Should().Contain("60 150 m\n140 150 l\n");
            Regex.Matches(content, @" c\n").Count.Should().Be(4);
            content.Should().NotContain(" re f");
        }

        [TestCase("Inside", "50 150 m", "60 140 m")]
        [TestCase("Center", "45 155 m", "55 145 m")]
        [TestCase("Outside", "40 160 m", "50 150 m")]
        public void BorderAlignment_PlacesTheRingOfTheBorder(string alignment, string outer, string inner)
        {
            var content = PageContent(Pdf(x =>
            {
                var box = x.Border(10).BorderColor(Colors.Blue.Medium).ClipContent();
                _ = alignment switch
                {
                    "Inside" => box.BorderAlignmentInside(),
                    "Outside" => box.BorderAlignmentOutside(),
                    _ => box.BorderAlignmentCenter()
                };
            }));

            // clipping makes it a vector box without changing the border
            content.Should().Contain(outer).And.Contain(inner).And.Contain("f*\n");
        }

        [Test]
        public void BorderAlignmentCenter_WithoutOtherFeatures_IsTheFormerStrokedRectangle()
        {
            var plain = PageContent(Pdf(x => x.Border(4).BorderColor(Colors.Blue.Medium)));
            var centered = PageContent(Pdf(x => x.Border(4).BorderColor(Colors.Blue.Medium).BorderAlignmentCenter()));

            centered.Should().Be(plain).And.Contain("re S");
        }

        [Test]
        public void RoundedBorder_InnerRadiiAreReducedByTheWidth()
        {
            var content = PageContent(Pdf(x => x.Border(4).BorderAlignmentInside().CornerRadius(10)));

            // outer edge from (60, 50); inner edge from (54 + 6, 54): radius 10 − 4 = 6
            content.Should().Contain("60 150 m").And.Contain("60 146 m");
        }

        #endregion

        #region Side colours and line styles

        [Test]
        public void SideColours_ClipTheRingPerSide()
        {
            var content = PageContent(Pdf(x => x.Border(4).BorderTopColor("#FF0000").BorderRightColor("#00FF00")
                .BorderBottomColor("#0000FF").BorderLeftColor("#FFFF00")));

            Regex.Matches(content, @"W n\n").Count.Should().Be(4);
            Regex.Matches(content, @"f\*\n").Count.Should().Be(4);
            content.Should().Contain("1 0 0 rg").And.Contain("0 1 0 rg").And.Contain("0 0 1 rg").And.Contain("1 1 0 rg");
        }

        [Test]
        public void DashedBorder_StrokesTheMiddleLine_WithDashesOfThreeAndTwoWidths()
        {
            var content = PageContent(Pdf(x => x.Border(2).BorderDashed()));

            content.Should().Contain("[6 4] 0 d").And.Contain("\nS\n");
            // the middle line of a centred border is the box edge
            content.Should().Contain("50 150 m");
        }

        [Test]
        public void DottedBorder_IsRoundDots()
        {
            var content = PageContent(Pdf(x => x.Border(2).BorderDotted().BorderAlignmentInside()));

            content.Should().Contain("1 J\n").And.Contain("[0 4] 0 d");
            // inside: the middle line is 1 pt inside the edge
            content.Should().Contain("51 149 m");
        }

        [Test]
        public void DashedBorderOfUnequalWidths_StaysSolid()
        {
            var content = PageContent(Pdf(x => x.BorderTop(1).BorderBottom(3).BorderDashed()));
            content.Should().NotContain(" d\n").And.Contain("f*\n");
        }

        #endregion

        #region Gradients

        [Test]
        public void LinearGradient_IsAShadingPattern_AlongTheAngle()
        {
            var raw = Raw(Pdf(x => x.BackgroundLinearGradient(0, "#FF0000", "#0000FF")));

            raw.Should().Contain("/ShadingType 2").And.Contain("/Pattern cs /P1 scn");
            PageContent(Pdf(x => x.BackgroundLinearGradient(0, "#FF0000", "#0000FF"))).Should().Contain("h\nf\n");
        }

        [TestCase(0f, 0f, 25f, 100f, 25f)]
        [TestCase(90f, 50f, 0f, 50f, 50f)]
        [TestCase(180f, 100f, 25f, 0f, 25f)]
        public void LinearGradientLine_RunsThroughTheCentre_AsLongAsTheBox(float angle, float x1, float y1, float x2, float y2)
        {
            var paint = (LinearGradientPaint)new BoxGradient(false, angle, 0.5f, 0.5f, BoxGradient.Even(["#FF0000", "#0000FF"]))
                .ToPaint(new SKRect(0, 0, 100, 50));

            paint.Start.X.Should().BeApproximately(x1, 0.01f);
            paint.Start.Y.Should().BeApproximately(y1, 0.01f);
            paint.End.X.Should().BeApproximately(x2, 0.01f);
            paint.End.Y.Should().BeApproximately(y2, 0.01f);
        }

        [Test]
        public void DiagonalGradientLine_ReachesTheOppositeCorners()
        {
            var paint = (LinearGradientPaint)new BoxGradient(false, 45, 0.5f, 0.5f, BoxGradient.Even(["#FF0000", "#0000FF"]))
                .ToPaint(new SKRect(0, 0, 100, 50));

            // the corner (0, 0) projects onto the start of the line, (100, 50) onto its end
            var axis = paint.End - paint.Start;
            var length = axis.Length;
            Project(new SKPoint(0, 0)).Should().BeApproximately(0, 0.01f);
            Project(new SKPoint(100, 50)).Should().BeApproximately(1, 0.01f);

            float Project(SKPoint p) => ((p.X - paint.Start.X) * axis.X + (p.Y - paint.Start.Y) * axis.Y) / (length * length);
        }

        [Test]
        public void RadialGradient_ReachesTheFarthestCorner()
        {
            var paint = (RadialGradientPaint)new BoxGradient(true, 0, 0.2f, 0.2f, BoxGradient.Even(["#FF0000", "#0000FF"]))
                .ToPaint(new SKRect(0, 0, 100, 50));

            paint.EndCenter.Should().Be(new SKPoint(20, 10));
            paint.EndRadius.Should().BeApproximately((float)Math.Sqrt(80 * 80 + 40 * 40), 0.01f);
            Raw(Pdf(x => x.BackgroundRadialGradient(0.2f, 0.2f, new ColorStop(0, "#FF0000"), new ColorStop(1, "#800000FF"))))
                .Should().Contain("/ShadingType 3").And.Contain("/S /Luminosity");
        }

        [Test]
        public void GradientBorder_FillsTheRingWithAPattern()
        {
            var content = PageContent(Pdf(x => x.Border(3).BorderLinearGradient(90, "#FF0000", "#0000FF")));
            content.Should().Contain("/Pattern cs").And.Contain("f*\n");
        }

        [Test]
        public void InvalidGradientArguments_AreRefused()
        {
            var container = new Container();
            ((Action)(() => container.BackgroundLinearGradient(0, Array.Empty<string>()))).Should().Throw<ArgumentException>();
            ((Action)(() => new Container().BackgroundLinearGradient(float.NaN, "#FF0000"))).Should().Throw<ArgumentException>();
            ((Action)(() => new Container().BackgroundRadialGradient(new ColorStop(0, "no colour")))).Should().Throw<ArgumentException>();
            ((Action)(() => new Container().CornerRadius(-1))).Should().Throw<ArgumentException>();
            ((Action)(() => new Container().Shadow("#000000", blur: -2))).Should().Throw<ArgumentException>();
        }

        #endregion

        #region Shadows

        [Test]
        public void Shadow_IsAGreyImageInASoftMask_ClippedOutsideTheBox()
        {
            var pdf = Pdf(x => x.Shadow("#80000000", 0, 4, 8).Background(Colors.White));
            var content = PageContent(pdf);
            var raw = Raw(pdf);

            // the box cut out of a larger area (even-odd), then the colour through the soft mask over the raster's area
            content.Should().Contain("W* n\n");
            content.Should().MatchRegex(@"q\n/M1 gs\n0 0 0 rg\n[\d. ]+ re f\nQ\n");
            raw.Should().Contain("/S /Luminosity").And.Contain("/ca 0.502 /CA 0.502");
            raw.Should().MatchRegex(@"/Subtype /Image /Width \d+ /Height \d+ /ColorSpace /DeviceGray /BitsPerComponent 8");
            raw.Should().NotContain("/Interpolate");
        }

        [Test]
        public void SharpShadow_IsAPlainFill()
        {
            var content = PageContent(Pdf(x => x.Shadow("#000000", 3, 3).Background(Colors.White)));
            Raw(Pdf(x => x.Shadow("#000000", 3, 3).Background(Colors.White))).Should().NotContain("/Subtype /Image");

            // the moved box (53, 53)–(153, 103) → page (53, 147)
            content.Should().Contain("53 147 m");
        }

        [Test]
        public void BlurredShadow_RasterCoversThreeSigmaAroundTheShape()
        {
            var mask = LitoPDF.Pdf.Content.BlurMask.Rasterize(new VectorPath().AddRectangle(0, 0, 100, 50),
                new LitoPDF.Pdf.Content.PdfMatrix(1, 0, 0, -1, 0, 200), sigma: 4);

            mask.Should().NotBeNull();
            mask!.Left.Should().BeApproximately(-12, 0.01);
            mask.Top.Should().BeApproximately(212, 0.01);
            (mask.Right - mask.Left).Should().BeGreaterThanOrEqualTo(124);

            // 150 DPI at least; the middle fully covered, the corner of the raster empty
            (mask.Width / (mask.Right - mask.Left)).Should().BeGreaterThanOrEqualTo(150 / 72.0 - 1e-9);
            mask.Alpha[mask.Height / 2 * mask.Width + mask.Width / 2].Should().Be(255);
            mask.Alpha[0].Should().BeLessThan(3);
        }

        [Test]
        public void PngPredictor_DecodesBackToTheRaster()
        {
            var mask = LitoPDF.Pdf.Content.BlurMask.Rasterize(new VectorPath().AddRoundedRectangle(0, 0, 80, 40, CornerRadii.Uniform(8)),
                new LitoPDF.Pdf.Content.PdfMatrix(1, 0, 0, -1, 0, 200), sigma: 3)!;

            var encoded = mask.WithPngPredictor();
            encoded.Length.Should().Be((mask.Width + 1) * mask.Height);

            // the PNG Paeth filter reversed (ISO 32000-1 7.4.4.4 refers to the PNG specification)
            var decoded = new byte[mask.Width * mask.Height];
            for (var row = 0; row < mask.Height; row++)
            {
                encoded[row * (mask.Width + 1)].Should().Be(4);
                for (var x = 0; x < mask.Width; x++)
                {
                    int a = x > 0 ? decoded[row * mask.Width + x - 1] : 0;
                    int b = row > 0 ? decoded[(row - 1) * mask.Width + x] : 0;
                    int c = x > 0 && row > 0 ? decoded[(row - 1) * mask.Width + x - 1] : 0;
                    var p = a + b - c;
                    var predictor = Math.Abs(p - a) <= Math.Abs(p - b) && Math.Abs(p - a) <= Math.Abs(p - c) ? a : Math.Abs(p - b) <= Math.Abs(p - c) ? b : c;
                    decoded[row * mask.Width + x] = (byte)(encoded[row * (mask.Width + 1) + 1 + x] + predictor);
                }
            }

            decoded.Should().Equal(mask.Alpha);
        }

        [Test]
        public void CompressedShadow_UsesThePngPredictor()
        {
            var metadata = Metadata();
            metadata.Compression = PdfCompression.Optimal;
            var raw = Raw(Pdf(x => x.Shadow("#40000000", 0, 2, 6).Background(Colors.White), metadata));

            raw.Should().MatchRegex(@"/DecodeParms <</Predictor 15 /Colors 1 /BitsPerComponent 8 /Columns \d+>>");
        }

        [Test]
        public void TaggedShadow_IsAnArtifact()
        {
            var pdf = Pdf(x => x.Shadow("#40000000", 0, 2, 6).CornerRadius(6).Background(Colors.White).Padding(5).Text("Karta"),
                Metadata(PdfAccessibility.PdfUA1));
            var content = PageContent(pdf);

            content.Should().StartWith("q\n/Artifact BMC\n");
            content.Should().Contain("/P <</MCID 0>> BDC");
        }

        #endregion

        #region Group opacity

        [Test]
        public void Opacity_PaintsATransparencyGroupForm_WithTheConstantAlpha()
        {
            var pdf = Pdf(x => x.Opacity(0.5f).Layers(layers =>
            {
                layers.PrimaryLayer().Background("#FF0000");
                layers.Layer().PaddingLeft(30).Background("#0000FF");
            }));

            var content = PageContent(pdf);
            content.Should().Be("q\n/G1 gs\n/Fm1 Do\nQ\n");

            var raw = Raw(pdf);
            raw.Should().Contain("/Subtype /Form /BBox [0 0 200 200] /Group <</Type /Group /S /Transparency /I true /CS /DeviceRGB>>");
            raw.Should().Contain("/ca 0.502 /CA 0.502");
            raw.Should().Contain("/XObject <</Fm1 ");

            // inside the group the shapes are opaque: no alpha state, the group is blended as one
            var form = new TaggedPdfReader(pdf).Objects.Values.Single(x => x.Contains("/Subtype /Form"));
            var formContent = TaggedPdfReader.StreamData(form);
            formContent.Should().Contain("1 0 0 rg\n").And.Contain("0 0 1 rg\n").And.NotContain(" gs");
        }

        [Test]
        public void FullOpacity_DrawsWithoutALayer()
        {
            var plain = PageContent(Pdf(x => x.Background("#FF0000")));
            PageContent(Pdf(x => x.Opacity(1).Background("#FF0000"))).Should().Be(plain);
        }

        [Test]
        public void NestedOpacity_NestsTheForms_AndKeepsResourcesPerForm()
        {
            var pdf = Pdf(x => x.Opacity(0.5f).Column(column =>
            {
                column.Item().Text("Venku");
                column.Item().Opacity(0.5f).Text("Uvnitř");
            }));

            var reader = new TaggedPdfReader(pdf);
            var forms = reader.Objects.Values.Where(x => x.Contains("/Subtype /Form") && x.Contains("/Transparency /I true")).ToList();
            forms.Should().HaveCount(2);

            // the inner form is painted by the outer one, which names it and the font in its resources
            var outer = forms.Single(x => x.Contains("/XObject <<"));
            outer.Should().Contain("/Font <<");
            TaggedPdfReader.StreamData(outer).Should().Contain(" Do\n");

            PageContent(pdf).Should().NotContain("BT");

            using var document = PdfDocument.Open(pdf);
            document.GetPage(1).Text.Should().Contain("Venku").And.Contain("Uvnitř");
        }

        [Test]
        public void FirstStrokeInAForm_WritesEveryStrokeParameter()
        {
            // the form inherits whatever state its Do has, so it cannot rely on the initial values
            var pdf = Pdf(x => x.Opacity(0.5f).Border(1));
            var form = new TaggedPdfReader(pdf).Objects.Values.Single(x => x.Contains("/Subtype /Form"));

            TaggedPdfReader.StreamData(form).Should().Contain("1 w\n0 J\n0 j\n10 M\n[] 0 d\n");
        }

        [Test]
        public void TaggedContentInAGroup_IsReferencedThroughTheFormStream()
        {
            var pdf = Pdf(x => x.Column(column =>
            {
                column.Item().Text("Před");
                column.Item().Opacity(0.6f).Text("Ve skupině");
            }), Metadata(PdfAccessibility.PdfUA1));

            var reader = new TaggedPdfReader(pdf);
            var form = reader.Objects.Single(x => x.Value.Contains("/Subtype /Form") && x.Value.Contains("/Transparency /I true"));

            // the form has its own parent tree entry and numbers its MCIDs from 0
            form.Value.Should().MatchRegex(@"/StructParents \d+");
            TaggedPdfReader.StreamData(form.Value).Should().StartWith("/P <</MCID 0>> BDC");

            // the paragraph refers to it with a marked-content reference naming the stream
            reader.Text.Should().Contain($"/Type /MCR /Pg {reader.Pages[0]} 0 R /Stm {form.Key} 0 R /MCID 0");

            // the form is painted outside marked content, between the page's own sequences
            var content = reader.Content(reader.Pages[0]);
            content.Should().Contain("EMC\nq\n");
            content.Should().MatchRegex(@"/Fm1 Do\nQ\n");

            using var document = PdfDocument.Open(pdf);
            document.GetPage(1).Text.Should().Contain("Ve skupině");
        }

        [Test]
        public void PdfA2u_WithShadowsAndOpacity_HasTheBlendingSpaceAndNothingForbidden()
        {
            var raw = Raw(Pdf(x => x.Shadow("#40000000", 0, 3, 6).Opacity(0.7f).CornerRadius(5).Background("#1E88E5").Text("A"),
                Metadata(conformance: PdfConformance.PdfA2u)));

            raw.Should().Contain("/OutputIntents");
            raw.Should().Contain("/Group <</Type /Group /S /Transparency /CS /DeviceRGB>>");
            raw.Should().NotContain("/TR").And.NotContain("/BM").And.NotContain("/Interpolate").And.NotContain("/HTP");
        }

        [Test]
        public void EncryptedDocument_WithShadowAndOpacity_ReadsBack()
        {
            var encryption = new PdfEncryption { UserPassword = "user", OwnerPassword = "owner", RandomNumberGenerator = new Merging.CountingRandom(3) };
            var pdf = Pdf(x => x.Shadow("#60000000", 0, 2, 5).Opacity(0.8f).Background("#FFFFFF").Text("Tajné"),
                Metadata(encryption: encryption));
            PdfWriterScope.Keep("box-appearance-encrypted.password-user", pdf);

            Raw(pdf).Should().NotContain("/Fm1 Do");
            PageContent(pdf, "user").Should().Contain("/Fm1 Do");

            using var document = PdfDocument.Open(pdf, new ParsingOptions { Password = "user" });
            document.GetPage(1).Text.Should().Contain("Tajné");
        }

        [Test]
        public void Generation_IsDeterministic()
        {
            Action<IContainer> box = x => x.Shadow("#40000000", 0, 4, 10).Shadow("#20000000", 0, 1, 2).CornerRadius(8)
                .BackgroundLinearGradient(30, "#FFFFFF", "#E3F2FD").Border(1).BorderAlignmentInside().ClipContent()
                .Opacity(0.9f).Padding(5).Text("Karta");

            var first = Pdf(box, Metadata(PdfAccessibility.PdfUA1, PdfConformance.PdfA2a));
            var second = Pdf(box, Metadata(PdfAccessibility.PdfUA1, PdfConformance.PdfA2a));

            second.Should().Equal(first);
            PdfWriterScope.Keep("box-appearance-pdfa2a-pdfua1", first);
        }

        #endregion
    }
}
