using System;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using AwesomeAssertions;
using LitoPDF.Drawing;
using LitoPDF.Fluent;
using LitoPDF.Helpers;
using LitoPDF.Infrastructure;
using NUnit.Framework;

namespace LitoPDF.UnitTests.Pdf
{
    /// <summary>
    /// WI-07360: a border of the same width and colour on all four sides is one stroked rectangle (<c>re S</c>, line
    /// width = border width, path along the edge of the box, so the outer edge stays half the width outside it), as the
    /// previous output Intercom compared to; other borders stay four filled bars.
    /// </summary>
    public class BorderStrokeTests
    {
        private static DocumentMetadata Metadata(PdfAccessibility accessibility = PdfAccessibility.None) => new()
        {
            Title = "Border",
            Language = "cs-CZ",
            CreationDate = new DateTime(2026, 12, 11, 10, 0, 0, DateTimeKind.Utc),
            ModifiedDate = new DateTime(2026, 12, 11, 10, 0, 0, DateTimeKind.Utc),
            Accessibility = accessibility,
            Compression = PdfCompression.None
        };

        private static string Content(Action<IContainer> content, PdfAccessibility accessibility = PdfAccessibility.None)
        {
            var pdf = PdfWriterScope.GenerateWithLitoPdf(Document.Create(document => document.Page(page =>
            {
                page.Size(200, 200);
                page.Margin(20);
                page.Content().Element(content);
            })).WithMetadata(Metadata(accessibility)));

            return Encoding.Latin1.GetString(pdf);
        }

        private static double[] Numbers(Match match) =>
            match.Groups.Cast<Group>().Skip(1).Select(x => double.Parse(x.Value, CultureInfo.InvariantCulture)).ToArray();

        [TestCase(1f)]
        [TestCase(0.5f)]
        public void UniformBorder_IsOneStrokedRectangle_WithTheOuterEdgeWhereTheBarsHadIt(float width)
        {
            var raw = Content(x => x.Width(100).Height(50).Border(width).BorderColor(Colors.Black));

            Regex.Matches(raw, " re f").Count.Should().Be(0, "no filled bars");
            var stroke = Regex.Match(raw, @"([\d.]+) ([\d.]+) ([\d.]+) ([\d.]+) re S");
            stroke.Success.Should().BeTrue();

            // 1 is the initial line width of a content stream (ISO 32000-1 table 52), so no w operator is written for it
            var setWidth = Regex.Matches(raw[..stroke.Index], @"([\d.]+) w\n").LastOrDefault();
            var lineWidth = setWidth == null ? 1 : Numbers(setWidth)[0];
            var (x, y, w, h) = (Numbers(stroke)[0], Numbers(stroke)[1], Numbers(stroke)[2], Numbers(stroke)[3]);
            lineWidth.Should().BeApproximately(width, 0.001);

            // the bars covered 20 - width/2 … 120 + width/2 horizontally and 130 - width/2 … 180 + width/2 vertically
            (x - lineWidth / 2).Should().BeApproximately(20 - width / 2, 0.01);
            (x + w + lineWidth / 2).Should().BeApproximately(120 + width / 2, 0.01);
            (y - lineWidth / 2).Should().BeApproximately(130 - width / 2, 0.01);
            (y + h + lineWidth / 2).Should().BeApproximately(180 + width / 2, 0.01);
        }

        [Test]
        public void BorderWithDifferentWidths_StaysFourFilledBars()
        {
            var raw = Content(x => x.Width(100).Height(50).BorderTop(2).BorderBottom(1).BorderLeft(1).BorderRight(1));

            Regex.Matches(raw, " re f").Count.Should().Be(4);
            raw.Should().NotContain(" re S");
        }

        [Test]
        public void RotatedUniformBorder_IsAStrokedClosedPath()
        {
            var raw = Content(x => x.Width(100).Height(100).Rotate(30).Width(50).Height(50).Border(1));

            raw.Should().MatchRegex(@" l s\n");
            raw.Should().NotContain(" re f").And.NotContain(" h f");
        }

        [Test]
        public void UniformBorderScaledUnequally_FallsBackToFourBars()
        {
            var raw = Content(x => x.ScaleHorizontal(2).Width(50).Height(50).Border(1));

            Regex.Matches(raw, " re f").Count.Should().Be(4);
            raw.Should().NotContain(" re S");
        }

        [Test]
        public void UniformBorder_IsAnArtifactInATaggedDocument()
        {
            var raw = Content(x => x.Width(100).Height(50).Border(1).Padding(5).Text("Obsah"), PdfAccessibility.PdfUA1);

            var stroke = raw.IndexOf(" re S", StringComparison.Ordinal);
            stroke.Should().BePositive();

            var before = raw[..stroke];
            var opened = Math.Max(before.LastIndexOf(" BDC", StringComparison.Ordinal), before.LastIndexOf(" BMC", StringComparison.Ordinal));
            var closed = before.LastIndexOf("EMC", StringComparison.Ordinal);

            opened.Should().BeGreaterThan(closed, "the stroke is inside marked content");
            var line = before[(before.LastIndexOf('\n', opened) + 1)..];
            line.Should().StartWith("/Artifact");
        }
    }
}
