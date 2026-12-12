#nullable enable
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using AwesomeAssertions;
using LitoPDF.Drawing;
using LitoPDF.Fluent;
using LitoPDF.Infrastructure;
using LitoPDF.UnitTests.Pdf;
using NUnit.Framework;

namespace LitoPDF.UnitTests.SvgGraphics
{
    /// <summary>
    /// Robustness and security of the SVG support against broken and hostile input: malformed XML, entity expansion and
    /// external entities, deep nesting, exponential <c>use</c> chains, huge paths, reference cycles, external resources,
    /// scripts and unsupported elements. Every case either draws what it can or fails with an <see cref="ArgumentException"/>,
    /// quickly, without touching the file system or the network.
    /// </summary>
    public class SvgSecurityTests
    {
        private static byte[] Pdf(string svg) => PdfWriterScope.GenerateWithLitoPdf(Document.Create(document => document.Page(page =>
        {
            page.Size(200, 200);
            page.Content().Svg(svg, ImageScaling.FitArea);
        })).WithMetadata(new DocumentMetadata { Compression = PdfCompression.None }));

        [TestCase("")]
        [TestCase("not xml at all")]
        [TestCase("<svg xmlns='http://www.w3.org/2000/svg'><rect></svg>")]
        [TestCase("<html><body/></html>")]
        [TestCase("<svg xmlns='http://example.com/not-svg'/>")]
        public void MalformedOrForeignDocuments_FailWithAnArgumentException(string svg)
        {
            var action = () => SvgImage.FromText(svg);
            action.Should().Throw<ArgumentException>();
        }

        [Test]
        public void BillionLaughs_IsNotExpanded()
        {
            var svg = new StringBuilder("<?xml version='1.0'?><!DOCTYPE svg [<!ENTITY lol0 'lol'>");
            for (var i = 1; i < 10; i++)
                svg.Append($"<!ENTITY lol{i} '{string.Concat(Enumerable.Repeat($"&lol{i - 1};", 10))}'>");
            svg.Append("]><svg xmlns='http://www.w3.org/2000/svg'><text>&lol9;</text></svg>");

            var watch = Stopwatch.StartNew();
            var action = () => SvgImage.FromText(svg.ToString());

            // the DTD is not processed, so the entity is undeclared: a clear error instead of a billion characters
            action.Should().Throw<ArgumentException>().WithMessage("*not well-formed*");
            watch.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(5));
        }

        [Test]
        public void ExternalEntity_IsNeverResolved()
        {
            var secret = Path.Combine(Path.GetTempPath(), $"litopdf-svg-secret-{Guid.NewGuid():N}.txt");
            File.WriteAllText(secret, "TOP-SECRET-CONTENT");

            try
            {
                var svg = $"<?xml version='1.0'?><!DOCTYPE svg [<!ENTITY xxe SYSTEM '{new Uri(secret).AbsoluteUri}'>]>" +
                          "<svg xmlns='http://www.w3.org/2000/svg'><text y='20'>&xxe;</text></svg>";

                var action = () => SvgImage.FromText(svg);
                action.Should().Throw<ArgumentException>().Which.ToString().Should().NotContain("TOP-SECRET-CONTENT");
            }
            finally
            {
                File.Delete(secret);
            }
        }

        [Test]
        public void StandardDoctype_WithoutEntities_IsAccepted()
        {
            const string svg = "<?xml version='1.0' standalone='no'?><!DOCTYPE svg PUBLIC '-//W3C//DTD SVG 1.1//EN' 'http://www.w3.org/Graphics/SVG/1.1/DTD/svg11.dtd'>" +
                               "<svg xmlns='http://www.w3.org/2000/svg' width='10' height='10'><rect width='10' height='10'/></svg>";
            SvgImage.FromText(svg).Width.Should().Be(7.5f);
        }

        [Test]
        public void DeepNesting_IsRefused()
        {
            var svg = "<svg xmlns='http://www.w3.org/2000/svg'>" + string.Concat(Enumerable.Repeat("<g>", 300)) + string.Concat(Enumerable.Repeat("</g>", 300)) + "</svg>";
            var action = () => SvgImage.FromText(svg);
            action.Should().Throw<ArgumentException>().WithMessage("*deeper*");
        }

        [Test]
        public void ExponentialUseChain_IsRefusedQuickly()
        {
            // ten levels, each using the previous ten times: 10^10 rectangles if expanded
            var svg = new StringBuilder("<svg xmlns='http://www.w3.org/2000/svg'><defs><rect id='l0' width='1' height='1'/>");
            for (var level = 1; level <= 10; level++)
            {
                svg.Append($"<g id='l{level}'>");
                for (var i = 0; i < 10; i++)
                    svg.Append($"<use href='#l{level - 1}' x='{i}'/>");
                svg.Append("</g>");
            }

            svg.Append("</defs><use href='#l10'/></svg>");

            var watch = Stopwatch.StartNew();
            var action = () => SvgImage.FromText(svg.ToString());
            action.Should().Throw<ArgumentException>().WithMessage("*too complex*");
            watch.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(10));
        }

        [Test]
        public void HugePathData_RepeatedByUse_IsRefused()
        {
            var path = "M0 0" + string.Concat(Enumerable.Repeat(" l1 1", 10_000));
            var svg = $"<svg xmlns='http://www.w3.org/2000/svg'><defs><path id='p' d='{path}'/></defs>" +
                      string.Concat(Enumerable.Repeat("<use href='#p'/>", 500)) + "</svg>";

            var action = () => SvgImage.FromText(svg);
            action.Should().Throw<ArgumentException>().WithMessage("*path segments*");
        }

        [Test]
        public void LargeButReasonableDrawing_IsDrawn()
        {
            var svg = new StringBuilder("<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 100 100'>");
            for (var i = 0; i < 5_000; i++)
                svg.Append($"<circle cx='{i % 100}' cy='{i / 50}' r='0.4' fill='#1e88e5'/>");
            svg.Append("<path d='M0 0").Append(string.Concat(Enumerable.Repeat(" l0.01 0.01", 20_000))).Append("' stroke='red' fill='none'/></svg>");

            var watch = Stopwatch.StartNew();
            Pdf(svg.ToString()).Length.Should().BeGreaterThan(0);
            watch.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(20));
        }

        [Test]
        public void ReferenceCycles_AndSelfReferences_DrawNothingAndTerminate()
        {
            const string svg = "<svg xmlns='http://www.w3.org/2000/svg' width='10' height='10'>" +
                               "<g id='a'><use href='#b'/></g><g id='b'><use href='#a'/></g><use id='self' href='#self'/>" +
                               "<clipPath id='c' clip-path='url(#c)'><use href='#c'/></clipPath><rect width='5' height='5' clip-path='url(#c)'/></svg>";
            Pdf(svg).Length.Should().BeGreaterThan(0);
        }

        [Test]
        public void ExternalResources_AreNeverLoaded()
        {
            var file = Path.Combine(Path.GetTempPath(), $"litopdf-svg-{Guid.NewGuid():N}.png");
            const string pixel = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==";
            File.WriteAllBytes(file, Convert.FromBase64String(pixel));

            try
            {
                var svg = "<svg xmlns='http://www.w3.org/2000/svg' xmlns:xlink='http://www.w3.org/1999/xlink' width='100' height='100'>" +
                          $"<image href='{new Uri(file).AbsoluteUri}' width='10' height='10'/>" +
                          "<image xlink:href='https://example.invalid/a.png' width='10' height='10'/>" +
                          "<image href='data:image/svg+xml;base64,PHN2Zy8+' width='10' height='10'/>" +
                          "<use href='https://example.invalid/sprite.svg#icon'/>" +
                          "<rect width='10' height='10' fill='url(https://example.invalid/p.svg#g) green'/>" +
                          "<style>@import url('https://example.invalid/style.css');</style></svg>";

                var raw = Encoding.Latin1.GetString(Pdf(svg));
                raw.Should().NotContain("/Subtype /Image", "no external image is loaded");
                raw.Should().Contain("0 0.502 0 rg", "the fallback colour of an external paint server is used");
            }
            finally
            {
                File.Delete(file);
            }
        }

        [Test]
        public void ScriptsAnimationsAndUnsupportedElements_AreIgnored()
        {
            const string svg = """
                <svg xmlns="http://www.w3.org/2000/svg" xmlns:inkscape="http://www.inkscape.org/namespaces/inkscape" width="100" height="100" onload="alert(1)">
                  <script>alert('x')</script>
                  <script href="https://example.invalid/x.js"/>
                  <foreignObject width="50" height="50"><div xmlns="http://www.w3.org/1999/xhtml">HTML</div></foreignObject>
                  <inkscape:namedview pagecolor="#fff"><inkscape:grid/></inkscape:namedview>
                  <defs><mask id="m"><rect width="10" height="10" fill="white"/></mask><filter id="f"><feGaussianBlur stdDeviation="2"/></filter>
                    <marker id="k"><path d="M0 0 L5 5"/></marker></defs>
                  <rect width="20" height="20" fill="#ff0000" mask="url(#m)" filter="url(#f)" marker-end="url(#k)">
                    <animate attributeName="x" from="0" to="50" dur="1s"/>
                    <set attributeName="fill" to="blue"/>
                  </rect>
                  <a href="javascript:alert(1)"><circle cx="50" cy="50" r="10" fill="#0000ff"/></a>
                  <metadata>whatever</metadata><title>Titulek</title><desc>Popis</desc>
                </svg>
                """;

            var raw = Encoding.Latin1.GetString(Pdf(svg));
            raw.Should().NotContain("HTML").And.NotContain("alert").And.NotContain("/JavaScript").And.NotContain("/URI");
            raw.Should().Contain("1 0 0 rg").And.Contain("0 0 1 rg");
        }

        [Test]
        public void NonFiniteAndAbsurdValues_DoNotBreakTheDocument()
        {
            const string svg = """
                <svg xmlns="http://www.w3.org/2000/svg" width="1e40" height="NaN" viewBox="0 0 0 0">
                  <rect x="1e39" y="-1e39" width="1e39" height="1e39" transform="scale(1e30)"/>
                  <rect width="10" height="10" transform="scale(0)"/>
                  <circle r="1e-30"/>
                  <path d="M 0 0 A 1e-20 1e20 0 1 1 10 10"/>
                  <text font-size="-5" x="NaN">x</text>
                  <linearGradient id="g" gradientTransform="scale(0)"><stop/><stop offset="1"/></linearGradient>
                  <rect width="10" height="10" fill="url(#g)" stroke-width="1e40" stroke="red"/>
                </svg>
                """;

            Pdf(svg).Length.Should().BeGreaterThan(0);
        }

        [Test]
        public void EmptySvg_DrawsNothing()
        {
            var raw = Encoding.Latin1.GetString(Pdf("<svg xmlns='http://www.w3.org/2000/svg' width='10' height='10'/>"));
            raw.Should().Contain("/Type /Page");
        }
    }
}
