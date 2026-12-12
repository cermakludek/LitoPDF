#nullable enable
using System.Collections.Generic;
using AwesomeAssertions;
using NUnit.Framework;

namespace LitoPDF.UnitTests.SvgGraphics
{
    /// <summary>
    /// Each supported SVG feature drawn by LitoPDF against the same SVG drawn by Svg.Skia (an independent renderer): at most
    /// 0.5 % of the pixels may differ beyond the anti-aliasing tolerance. The PDF writer draws the same geometry through the
    /// same contract; its output against Skia's raster is checked by the rendering comparison of the golden document
    /// <c>svg-graphics</c>. Text is left out here (the two renderers use different fonts).
    /// </summary>
    public class SvgReferenceRasterTests
    {
        private const string Header = "<svg xmlns='http://www.w3.org/2000/svg' xmlns:xlink='http://www.w3.org/1999/xlink' width='200' height='160' viewBox='0 0 200 160'>";

        public static IEnumerable<TestCaseData> Cases()
        {
            yield return Case("basic-shapes", """
                <rect x='10' y='10' width='60' height='40' fill='#1e88e5'/>
                <rect x='80' y='10' width='60' height='40' rx='10' ry='6' fill='none' stroke='#d81b60' stroke-width='4'/>
                <circle cx='170' cy='30' r='20' fill='#388e3c'/>
                <ellipse cx='40' cy='90' rx='30' ry='18' fill='#f57c00' stroke='#000' stroke-width='2'/>
                <line x1='80' y1='70' x2='190' y2='110' stroke='#424242' stroke-width='3'/>
                <polyline points='10,150 40,120 70,150 100,120' fill='none' stroke='#1e88e5' stroke-width='3'/>
                <polygon points='130,150 150,115 170,150 190,115 190,150' fill='#ffd54f' stroke='#5d4037' stroke-width='2'/>
                """);

            yield return Case("path-commands", """
                <path d='M10 10 L60 10 H90 V40 h-20 v10 l-60 0 Z' fill='#90caf9' stroke='#0d47a1' stroke-width='2'/>
                <path d='M110 40 C110 10 150 10 150 40 S190 70 190 40' fill='none' stroke='#d81b60' stroke-width='3'/>
                <path d='m10 100 q20 -40 40 0 t40 0 t40 0' fill='none' stroke='#388e3c' stroke-width='3'/>
                <path d='M140,100 c10-20,30-20,40,0 s-10,40-20,40 Q150,140 140,100z' fill='#ffcc80'/>
                <path d='M20 150h.5.5v-5' stroke='black' fill='none'/>
                """);

            yield return Case("arcs", """
                <path d='M20 60 A30 20 0 0 1 80 60' fill='none' stroke='#1e88e5' stroke-width='3'/>
                <path d='M20 60 A30 20 0 1 0 80 60' fill='none' stroke='#d81b60' stroke-width='3'/>
                <path d='M110 40 a25 25 0 1 1 50 0 a25 25 0 1 1 -50 0z' fill='#a5d6a7' stroke='#1b5e20'/>
                <path d='M100 130 a40 20 30 0 1 80 -20' fill='none' stroke='#6a1b9a' stroke-width='4'/>
                <path d='M20 140 a5 5 0 00 30 0' fill='none' stroke='black' stroke-width='2'/>
                """);

            yield return Case("transforms", """
                <g transform='translate(30 30)'>
                  <rect width='30' height='20' fill='#1e88e5'/>
                  <g transform='rotate(30) scale(1.5 1)'>
                    <rect x='20' width='20' height='10' fill='#d81b60' opacity='0.8'/>
                  </g>
                </g>
                <rect x='110' y='20' width='40' height='30' fill='#388e3c' transform='skewX(20)'/>
                <rect x='20' y='90' width='40' height='30' fill='#f57c00' transform='matrix(1 0.3 -0.2 1 10 0)'/>
                <circle cx='0' cy='0' r='10' fill='#6a1b9a' transform='translate(150 110) scale(2 1) rotate(45 5 5)'/>
                """);

            yield return Case("linear-gradients", """
                <defs>
                  <linearGradient id='a'><stop offset='0' stop-color='#1e88e5'/><stop offset='1' stop-color='#d81b60'/></linearGradient>
                  <linearGradient id='b' x1='0' y1='0' x2='0' y2='1'>
                    <stop offset='0%' stop-color='#ffd54f'/><stop offset='50%' stop-color='#f57c00'/><stop offset='100%' stop-color='#5d4037'/>
                  </linearGradient>
                  <linearGradient id='c' gradientUnits='userSpaceOnUse' x1='110' y1='0' x2='130' y2='0' spreadMethod='reflect'>
                    <stop offset='0' stop-color='#388e3c'/><stop offset='1' stop-color='#ffffff'/>
                  </linearGradient>
                  <linearGradient id='d' href='#c' spreadMethod='repeat'/>
                  <linearGradient id='e' gradientTransform='rotate(45 .5 .5)'><stop offset='.3' stop-color='navy'/><stop offset='.7' stop-color='gold'/></linearGradient>
                </defs>
                <rect x='10' y='10' width='80' height='60' fill='url(#a)'/>
                <rect x='10' y='80' width='80' height='70' fill='url(#b)' stroke='url(#a)' stroke-width='6'/>
                <rect x='100' y='10' width='90' height='40' fill='url(#c)'/>
                <rect x='100' y='60' width='90' height='40' fill='url(#d)'/>
                <rect x='100' y='110' width='90' height='40' fill='url(#e)'/>
                """);

            yield return Case("radial-gradients", """
                <defs>
                  <radialGradient id='a'><stop offset='0' stop-color='#fff'/><stop offset='1' stop-color='#1e88e5'/></radialGradient>
                  <radialGradient id='b' cx='0.5' cy='0.5' r='0.5' fx='0.3' fy='0.3'><stop offset='0' stop-color='#ffd54f'/><stop offset='1' stop-color='#d81b60'/></radialGradient>
                  <radialGradient id='c' gradientUnits='userSpaceOnUse' cx='150' cy='110' r='15' spreadMethod='reflect'>
                    <stop offset='0' stop-color='#388e3c'/><stop offset='1' stop-color='#e8f5e9'/>
                  </radialGradient>
                </defs>
                <circle cx='50' cy='50' r='40' fill='url(#a)'/>
                <rect x='110' y='10' width='80' height='80' rx='12' fill='url(#b)'/>
                <rect x='110' y='100' width='80' height='55' fill='url(#c)'/>
                <ellipse cx='50' cy='125' rx='40' ry='25' fill='url(#a)' fill-opacity='0.6'/>
                """);

            yield return Case("strokes", """
                <g fill='none' stroke='#0d47a1' stroke-width='8'>
                  <path d='M20 20 L60 50 L100 20' stroke-linejoin='miter'/>
                  <path d='M20 60 L60 90 L100 60' stroke-linejoin='round' stroke-linecap='round'/>
                  <path d='M20 100 L60 130 L100 100' stroke-linejoin='bevel' stroke-linecap='square'/>
                </g>
                <line x1='120' y1='20' x2='190' y2='20' stroke='#d81b60' stroke-width='4' stroke-dasharray='10 5'/>
                <line x1='120' y1='40' x2='190' y2='40' stroke='#d81b60' stroke-width='4' stroke-dasharray='10,5,2' stroke-dashoffset='4'/>
                <path d='M120 60 L190 60 L120 75' fill='none' stroke='#388e3c' stroke-width='6' stroke-miterlimit='1.5'/>
                <circle cx='155' cy='120' r='25' fill='none' stroke='#f57c00' stroke-width='5' stroke-dasharray='15 8' stroke-opacity='0.7'/>
                """);

            yield return Case("fill-rule-and-opacity", """
                <path d='M50 10 L80 90 L10 40 L90 40 L20 90 Z' fill='#1e88e5' fill-rule='evenodd'/>
                <path d='M150 10 L180 90 L110 40 L190 40 L120 90 Z' fill='#1e88e5' fill-rule='nonzero'/>
                <rect x='10' y='100' width='60' height='50' fill='#d81b60' opacity='0.5'/>
                <rect x='80' y='100' width='60' height='50' fill='#388e3c' fill-opacity='0.4' stroke='#000' stroke-opacity='0.3' stroke-width='6'/>
                <rect x='150' y='100' width='40' height='50' fill='rgba(245,124,0,0.5)'/>
                """);

            yield return Case("group-opacity", """
                <g opacity='0.5'>
                  <rect x='10' y='10' width='70' height='60' fill='#1e88e5'/>
                  <circle cx='75' cy='65' r='35' fill='#d81b60'/>
                </g>
                <rect x='110' y='15' width='70' height='55' fill='#ffd54f' stroke='#5d4037' stroke-width='10' opacity='0.6'/>
                <g opacity='0.7' transform='translate(20 100)'>
                  <g opacity='0.6'><rect width='60' height='40' fill='#388e3c'/><rect x='30' y='15' width='60' height='40' fill='#6a1b9a'/></g>
                  <circle cx='130' cy='25' r='22' fill='#f57c00'/>
                  <circle cx='150' cy='30' r='22' fill='#0d47a1'/>
                </g>
                """);
            yield return Case("clip-paths", """
                <defs>
                  <clipPath id='circle'><circle cx='50' cy='50' r='35'/></clipPath>
                  <clipPath id='two'><rect x='110' y='10' width='30' height='70'/><circle cx='170' cy='45' r='20'/></clipPath>
                  <clipPath id='box' clipPathUnits='objectBoundingBox'><rect x='0.25' y='0.25' width='0.5' height='0.5'/></clipPath>
                  <clipPath id='rule'><path d='M100 100 h80 v50 h-80z M120 110 h40 v30 h-40z' clip-rule='evenodd'/></clipPath>
                </defs>
                <g clip-path='url(#circle)'><rect x='0' y='0' width='100' height='100' fill='#1e88e5'/><rect x='50' y='0' width='50' height='100' fill='#ffd54f'/></g>
                <rect x='100' y='0' width='100' height='90' fill='#d81b60' clip-path='url(#two)'/>
                <rect x='10' y='100' width='80' height='50' fill='#388e3c' clip-path='url(#box)'/>
                <rect x='90' y='90' width='110' height='70' fill='#6a1b9a' clip-path='url(#rule)'/>
                """);

            yield return Case("use-symbol-defs", """
                <defs>
                  <path id='star' d='M0,-15 L4,-5 L15,-5 L6,2 L9,13 L0,6 L-9,13 L-6,2 L-15,-5 L-4,-5 Z'/>
                  <symbol id='badge' viewBox='0 0 20 20'><circle cx='10' cy='10' r='9' fill='#1e88e5'/><rect x='5' y='8' width='10' height='4' fill='#fff'/></symbol>
                </defs>
                <use href='#star' x='30' y='30' fill='#f57c00'/>
                <use xlink:href='#star' transform='translate(80 30) scale(1.5)' fill='#388e3c' stroke='#000'/>
                <use href='#badge' x='120' y='10' width='60' height='60'/>
                <use href='#badge' x='20' y='90' width='80' height='40'/>
                <g fill='#d81b60'><use href='#star' x='150' y='120'/></g>
                """);

            yield return Case("css-and-current-color", """
                <style>
                  rect { fill: #90caf9; }
                  .bar { fill: #1e88e5; stroke: #0d47a1; stroke-width: 2px; }
                  rect.accent { fill: #d81b60 }
                  #special { fill: #388e3c !important; }
                  circle, ellipse { fill: currentColor; }
                  g > rect { fill: red; }
                </style>
                <rect x='10' y='10' width='40' height='40'/>
                <rect class='bar' x='60' y='10' width='40' height='40'/>
                <rect class='bar accent' x='110' y='10' width='40' height='40'/>
                <rect id='special' class='bar' x='160' y='10' width='30' height='40' fill='black'/>
                <g color='#f57c00'><circle cx='40' cy='100' r='30'/><ellipse cx='120' cy='100' rx='30' ry='20' style='fill: #6a1b9a; stroke: currentColor; stroke-width: 4'/></g>
                <rect x='160' y='80' width='30' height='40' fill='#ffd54f' style='fill:#5d4037'/>
                """);

            yield return Case("nested-viewports", """
                <svg x='10' y='10' width='80' height='60' viewBox='0 0 40 20'><rect width='40' height='20' fill='#90caf9'/><circle cx='20' cy='10' r='10' fill='#1e88e5'/></svg>
                <svg x='110' y='10' width='80' height='60' viewBox='0 0 40 20' preserveAspectRatio='xMinYMax meet'><circle cx='20' cy='10' r='10' fill='#d81b60'/></svg>
                <svg x='10' y='90' width='80' height='60' viewBox='0 0 40 20' preserveAspectRatio='xMidYMid slice'><circle cx='20' cy='10' r='12' fill='#388e3c'/></svg>
                <svg x='110' y='90' width='80' height='60' viewBox='0 0 40 20' preserveAspectRatio='none'><circle cx='20' cy='10' r='9' fill='#f57c00'/></svg>
                """);
        }

        private static TestCaseData Case(string name, string body) =>
            new TestCaseData(name, Header + body + "</svg>").SetName($"Svg_{name}_MatchesTheReferenceRenderer");

        [TestCaseSource(nameof(Cases))]
        public void Svg_MatchesTheReferenceRenderer(string name, string svg)
        {
            using var actual = SvgRaster.RenderLitoPdf(svg, 200, 160);
            using var expected = SvgRaster.RenderReference(svg, 200, 160);

            var share = SvgRaster.DifferingShare(actual, expected);

            TestContext.Out.WriteLine($"{name}: {share:P3} of the pixels differ");
            if (share > 0.005)
                TestContext.Out.WriteLine($"Rasters saved to {SvgRaster.Save(name, actual, expected)}");

            share.Should().BeLessThanOrEqualTo(0.005, $"LitoPDF and Svg.Skia should draw '{name}' alike");
        }

        [Test]
        public void Comparison_DetectsAShapeMovedByThreePixels_AndAChangedColour()
        {
            const string original = Header + "<circle cx='60' cy='60' r='30' fill='#1e88e5'/><rect x='120' y='40' width='50' height='50' fill='#d81b60'/></svg>";
            using var expected = SvgRaster.RenderReference(original, 200, 160);

            using var moved = SvgRaster.RenderLitoPdf(original.Replace("cx='60'", "cx='63'"), 200, 160);
            SvgRaster.DifferingShare(moved, expected).Should().BeGreaterThan(0.005);

            using var recoloured = SvgRaster.RenderLitoPdf(original.Replace("#d81b60", "#d8601b"), 200, 160);
            SvgRaster.DifferingShare(recoloured, expected).Should().BeGreaterThan(0.005);
        }
    }
}
