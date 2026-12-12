using LitoPDF.Drawing;
using LitoPDF.Drawing.Vector;
using LitoPDF.Elements;
using LitoPDF.Fluent;
using LitoPDF.Helpers;
using LitoPDF.Infrastructure;
using SkiaSharp;

namespace LitoPDF.GoldenDocuments.Documents;

/// <summary>
/// The vector drawing contract of the canvas (docs/adr/0004-vector-drawing.md), drawn as vector graphics by every writer:
/// filled and stroked paths (lines, cubic and quadratic curves, elliptical arcs, both fill rules), stroke caps, joins and
/// dashes, rounded rectangles, a clip by a path, linear and radial gradients with every spread mode and with translucent
/// stops, a gradient with its own transformation, a gradient stroke, constant opacity over overlapping shapes and an
/// image drawn with opacity. One page; every drawing is a figure with an alternative text, one is decorative.
/// </summary>
public sealed class VectorPrimitives : IDocument
{
    private static readonly SKColor Blue = new(0x1E, 0x88, 0xE5);
    private static readonly SKColor DarkBlue = new(0x0D, 0x47, 0xA1);
    private static readonly SKColor Red = new(0xD8, 0x1B, 0x60);
    private static readonly SKColor Orange = new(0xF5, 0x7C, 0x00);
    private static readonly SKColor Green = new(0x38, 0x8E, 0x3C);
    private static readonly SKColor Yellow = new(0xFF, 0xD5, 0x4F);
    private static readonly SKColor Grey = new(0x42, 0x42, 0x42);

    public DocumentMetadata GetMetadata() => Fixed.Metadata("Vektorová grafika VEC-00001");

    public void Compose(IDocumentContainer container) => container.Page(page =>
    {
        page.Size(PageSizes.A4);
        page.Margin(40);
        page.DefaultTextStyle(x => x.FontSize(10));

        page.Header().Element(c => Parts.Header(c, "Vektorová grafika", "VEC-00001", "Cesty, ořez, přechody a průhlednost"));

        page.Content().PaddingVertical(12).Column(column =>
        {
            column.Spacing(10);

            column.Item().Row(row =>
            {
                row.Spacing(12);
                row.RelativeItem().Element(c => Figure(c, "Cesty: přímky, křivky, oblouky a pravidla výplně", DrawPaths));
                row.RelativeItem().Element(c => Figure(c, "Tahy: zakončení, spoje a přerušované čáry", DrawStrokes));
            });

            column.Item().Row(row =>
            {
                row.Spacing(12);
                row.RelativeItem().Element(c => Figure(c, "Zaoblené obdélníky a ořez cestou", DrawRoundedAndClip));
                row.RelativeItem().Element(c => Figure(c, "Lineární přechody: zarovnání, bez přesahu, tvrdý přechod, tah přechodem", DrawLinearGradients));
            });

            column.Item().Row(row =>
            {
                row.Spacing(12);
                row.RelativeItem().Element(c => Figure(c, "Kruhové přechody a přechod s průhledností", DrawRadialGradients));
                row.RelativeItem().Element(c => Figure(c, "Průhlednost tvarů a obrázku", DrawOpacity));
            });

            // a decorative drawing: in a tagged document every one of its paths is an artifact
            column.Item().Height(18).Decorative().VectorDrawing(DrawRule);

            // on a page of their own: the Skia-writer reference of the rendering comparison writes repeated and reflected
            // gradients as PostScript calculator functions, which the viewers draw unlike Skia, and poppler draws its gradient
            // under opacity opaque (CONTRIBUTING.md, Rendering comparison, known differences); the raster check still
            // compares the page with Skia's raster
            column.Item().PageBreak();
            column.Item().Element(c => Figure(c, "Opakované a zrcadlené přechody (lineární, otočený s tvrdým přechodem, kruhový) a přechod pod průhledností", DrawPeriodicGradients));
        });

        page.Footer().Element(Parts.PageFooter);
    });

    private static void Figure(IContainer container, string caption, DrawVectors drawing) =>
        container.Border(1).BorderColor(Colors.Grey.Lighten1).Padding(8).Column(column =>
        {
            column.Spacing(6);
            column.Item().Text(caption).FontSize(8).FontColor(Colors.Grey.Darken2);
            column.Item().Height(150).AlternativeText(caption).VectorDrawing(drawing);
        });

    private static List<GradientStop> Stops(params (float Offset, SKColor Color)[] stops) =>
        stops.Select(x => new GradientStop(x.Offset, x.Color)).ToList();

    private static void DrawPaths(ICanvas canvas, Size size)
    {
        // a five-pointed star twice: non-zero fills the centre, even-odd leaves it empty
        for (var i = 0; i < 2; i++)
        {
            var star = new VectorPath();
            for (var point = 0; point < 5; point++)
            {
                var angle = (-90 + point * 144) * Math.PI / 180;
                var x = (float)(40 + i * 80 + 34 * Math.Cos(angle));
                var y = (float)(42 + 34 * Math.Sin(angle));
                if (point == 0)
                    star.MoveTo(x, y);
                else
                    star.LineTo(x, y);
            }

            star.Close();
            canvas.FillPath(star, new SolidPaint(i == 0 ? Blue : Red), i == 0 ? FillRule.NonZero : FillRule.EvenOdd);
        }

        // a wave of cubic and quadratic curves, and an arc segment of an ellipse turned by 30°
        var wave = new VectorPath()
            .MoveTo(10, 120)
            .CubicTo(30, 80, 50, 150, 70, 110)
            .QuadTo(85, 85, 100, 115);
        canvas.StrokePath(wave, new SolidPaint(Green), new StrokeStyle(2.5f) { Cap = LineCap.Round, Join = LineJoin.Round });

        var arc = new VectorPath()
            .MoveTo(120, 125)
            .ArcTo(40, 20, 30, largeArc: true, sweep: true, 200, 100)
            .LineTo(200, 135)
            .Close();
        canvas.FillPath(arc, new SolidPaint(Yellow), FillRule.NonZero);
        canvas.StrokePath(arc, new SolidPaint(Orange), new StrokeStyle(1.5f));
    }

    private static void DrawStrokes(ICanvas canvas, Size size)
    {
        var caps = new[] { LineCap.Butt, LineCap.Round, LineCap.Square };
        for (var i = 0; i < caps.Length; i++)
        {
            var line = new VectorPath().MoveTo(20, 15 + i * 18).LineTo(110, 15 + i * 18);
            canvas.StrokePath(line, new SolidPaint(Grey), new StrokeStyle(9) { Cap = caps[i] });
        }

        var joins = new[] { LineJoin.Miter, LineJoin.Round, LineJoin.Bevel };
        for (var i = 0; i < joins.Length; i++)
        {
            var x = 135 + i * 30f;
            var zigzag = new VectorPath().MoveTo(x, 50).LineTo(x + 10, 12).LineTo(x + 20, 50);
            canvas.StrokePath(zigzag, new SolidPaint(DarkBlue), new StrokeStyle(6) { Join = joins[i] });
        }

        var dashed = new VectorPath().MoveTo(20, 80).CubicTo(80, 40, 150, 130, 220, 80);
        canvas.StrokePath(dashed, new SolidPaint(Red), new StrokeStyle(3) { Dash = [9, 4, 2, 4], DashOffset = 3 });

        // a stroke in a space scaled unequally: the line becomes thicker vertically than horizontally
        canvas.Save();
        canvas.Transform(SKMatrix.CreateScale(3, 1));
        var ellipse = new VectorPath().AddEllipse(40, 122, 25, 18);
        canvas.StrokePath(ellipse, new SolidPaint(Green), new StrokeStyle(2));
        canvas.Restore();
    }

    private static void DrawRoundedAndClip(ICanvas canvas, Size size)
    {
        canvas.FillPath(new VectorPath().AddRoundedRectangle(10, 10, 90, 55, CornerRadii.Uniform(12)), new SolidPaint(Blue), FillRule.NonZero);

        var radii = new CornerRadii(new CornerRadius(0), new CornerRadius(25, 12), new CornerRadius(6), new CornerRadius(30));
        var shape = new VectorPath().AddRoundedRectangle(10, 80, 90, 60, radii);
        canvas.FillPath(shape, new SolidPaint(Yellow), FillRule.NonZero);
        canvas.StrokePath(shape, new SolidPaint(Orange), new StrokeStyle(3));

        // stripes clipped by a circle with a hole (even-odd)
        canvas.Save();
        var clip = new VectorPath().AddEllipse(170, 75, 55, 55).AddEllipse(170, 75, 18, 18);
        canvas.ClipPath(clip, FillRule.EvenOdd);

        for (var i = 0; i < 12; i++)
        {
            var stripe = new VectorPath().AddRectangle(100 + i * 12, 10, 6, 140);
            canvas.FillPath(stripe, new SolidPaint(i % 2 == 0 ? Red : DarkBlue), FillRule.NonZero);
        }

        canvas.Restore();
        canvas.StrokePath(new VectorPath().AddEllipse(170, 75, 55, 55), new SolidPaint(Grey), new StrokeStyle(1));
    }

    private static void DrawLinearGradients(ICanvas canvas, Size size)
    {
        var stops = Stops((0, Blue), (0.5f, Yellow), (1, Red));
        var spreads = new[] { GradientSpread.Pad, GradientSpread.None };

        for (var i = 0; i < spreads.Length; i++)
        {
            var y = 6 + i * 30f;
            var bar = new VectorPath().AddRectangle(10, y, 220, 20);

            // the gradient covers only the middle part of the bar, so the spread mode decides the rest
            var gradient = new LinearGradientPaint(new SKPoint(90, 0), new SKPoint(150, 0), stops, spreads[i]);
            canvas.FillPath(bar, gradient, FillRule.NonZero);
            canvas.StrokePath(bar, new SolidPaint(Grey), new StrokeStyle(0.5f));
        }

        // a gradient with a hard stop, turned by its own transformation, and a gradient stroke
        var hard = Stops((0, Green), (0.5f, Green), (0.5f, DarkBlue), (1, Blue));
        var turned = new LinearGradientPaint(new SKPoint(30, 132), new SKPoint(90, 132), hard, GradientSpread.Pad,
            SKMatrix.CreateRotationDegrees(35, 60, 132));
        canvas.FillPath(new VectorPath().AddRoundedRectangle(10, 76, 100, 70, CornerRadii.Uniform(6)), turned, FillRule.NonZero);

        var ring = new VectorPath().AddEllipse(180, 130, 45, 15);
        canvas.StrokePath(ring, new LinearGradientPaint(new SKPoint(135, 0), new SKPoint(225, 0), stops), new StrokeStyle(5));
    }

    private static void DrawPeriodicGradients(ICanvas canvas, Size size)
    {
        var stops = Stops((0, Blue), (0.5f, Yellow), (1, Red));
        var spreads = new[] { GradientSpread.Repeat, GradientSpread.Reflect };

        for (var i = 0; i < spreads.Length; i++)
        {
            var bar = new VectorPath().AddRectangle(10, 6 + i * 30f, 230, 22);

            // the gradient covers only 60 pt of the bar, so it repeats on both sides
            canvas.FillPath(bar, new LinearGradientPaint(new SKPoint(90, 0), new SKPoint(150, 0), stops, spreads[i]), FillRule.NonZero);
            canvas.StrokePath(bar, new SolidPaint(Grey), new StrokeStyle(0.5f));
        }

        var hard = Stops((0, Green), (0.5f, Green), (0.5f, DarkBlue), (1, Blue));
        var turned = new LinearGradientPaint(new SKPoint(0, 0), new SKPoint(40, 0), hard, GradientSpread.Reflect,
            SKMatrix.CreateRotationDegrees(35, 60, 112));
        canvas.FillPath(new VectorPath().AddRoundedRectangle(10, 68, 110, 76, CornerRadii.Uniform(6)), turned, FillRule.NonZero);

        var rings = RadialGradientPaint.Circle(new SKPoint(185, 106), 14, Stops((0, Orange), (1, Yellow)), GradientSpread.Reflect);
        canvas.FillPath(new VectorPath().AddRoundedRectangle(135, 68, 100, 76, CornerRadii.Uniform(10)), rings, FillRule.NonZero);

        var repeated = new RadialGradientPaint(new SKPoint(260, 106), 4, new SKPoint(265, 110), 12, Stops((0, Red), (1, Red.WithAlpha(40))), GradientSpread.Repeat);
        canvas.FillPath(new VectorPath().AddEllipse(285, 106, 34, 34), repeated, FillRule.NonZero);
        // a gradient under an opacity of 0.6 × 0.5 over a grey bar
        canvas.FillPath(new VectorPath().AddRectangle(340, 96, 150, 20), new SolidPaint(Grey), FillRule.NonZero);
        canvas.Save();
        canvas.MultiplyOpacity(0.6f);
        canvas.MultiplyOpacity(0.5f);
        canvas.FillPath(new VectorPath().AddEllipse(415, 106, 36, 36),
            new LinearGradientPaint(new SKPoint(380, 0), new SKPoint(450, 0), Stops((0, Green), (1, Yellow))), FillRule.NonZero);
        canvas.Restore();
    }

    private static void DrawRadialGradients(ICanvas canvas, Size size)
    {
        // a checkerboard shows what is transparent
        for (var row = 0; row < 7; row++)
        {
            for (var column = 0; column < 11; column++)
            {
                if ((row + column) % 2 == 0)
                    canvas.FillPath(new VectorPath().AddRectangle(column * 20, row * 20 + 6, 20, 20), new SolidPaint(new SKColor(0xE0, 0xE0, 0xE0)), FillRule.NonZero);
            }
        }

        var sphere = new RadialGradientPaint(new SKPoint(40, 50), 3, new SKPoint(50, 60), 45,
            Stops((0, SKColors.White), (0.3f, Blue), (1, DarkBlue)));
        canvas.FillPath(new VectorPath().AddEllipse(50, 60, 45, 45), sphere, FillRule.NonZero);

        // a focal gradient that stops at its end circle (spread none)
        var focal = new RadialGradientPaint(new SKPoint(122, 45), 0, new SKPoint(135, 60), 32, Stops((0, Yellow), (1, Orange)), GradientSpread.None);
        canvas.FillPath(new VectorPath().AddRoundedRectangle(100, 20, 70, 80, CornerRadii.Uniform(10)), focal, FillRule.NonZero);

        // translucent stops: fades from opaque red to transparent, over the checkerboard
        var fade = RadialGradientPaint.Circle(new SKPoint(195, 60), 35,
            Stops((0, Red), (0.6f, Red.WithAlpha(140)), (1, Red.WithAlpha(0))));
        canvas.FillPath(new VectorPath().AddRectangle(160, 25, 70, 70), fade, FillRule.NonZero);

        var band = new LinearGradientPaint(new SKPoint(10, 0), new SKPoint(230, 0),
            Stops((0, Green.WithAlpha(0)), (0.5f, Green), (1, Green.WithAlpha(0))), GradientSpread.Pad);
        canvas.FillPath(new VectorPath().AddRectangle(10, 112, 220, 26), band, FillRule.NonZero);
    }

    private static void DrawOpacity(ICanvas canvas, Size size)
    {
        canvas.FillPath(new VectorPath().AddRectangle(10, 66, 220, 18), new SolidPaint(Grey), FillRule.NonZero);

        canvas.Save();
        canvas.MultiplyOpacity(0.6f);
        canvas.FillPath(new VectorPath().AddEllipse(45, 50, 32, 32), new SolidPaint(Red), FillRule.NonZero);
        canvas.FillPath(new VectorPath().AddEllipse(80, 50, 32, 32), new SolidPaint(Blue), FillRule.NonZero);

        // nested: 0.6 × 0.5
        canvas.Save();
        canvas.MultiplyOpacity(0.5f);
        canvas.FillPath(new VectorPath().AddEllipse(62, 85, 32, 32), new SolidPaint(Green), FillRule.NonZero);
        canvas.Restore();
        canvas.Restore();

        // an image with opacity 0.5, clipped by a rounded rectangle
        canvas.Save();
        canvas.ClipPath(new VectorPath().AddRoundedRectangle(135, 15, 95, 120, CornerRadii.Uniform(16)), FillRule.NonZero);
        canvas.MultiplyOpacity(0.5f);
        canvas.DrawImage(Picture, new Position(135, 15), new Size(95, 120));
        canvas.Restore();
    }

    private static void DrawRule(ICanvas canvas, Size size)
    {
        var line = new VectorPath().MoveTo(0, size.Height / 2).LineTo(size.Width, size.Height / 2);
        canvas.StrokePath(line, new LinearGradientPaint(new SKPoint(0, 0), new SKPoint(size.Width, 0),
            Stops((0, Blue.WithAlpha(0)), (0.5f, Blue), (1, Blue.WithAlpha(0)))), new StrokeStyle(2));
    }

    /// <summary>A generated, asymmetric picture: a sky gradient, a sun top right, a red arrow left.</summary>
    private static readonly SKImage Picture = CreatePicture();

    private static SKImage CreatePicture()
    {
        using var bitmap = new SKBitmap(new SKImageInfo(190, 240, SKColorType.Rgba8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(new SKColor(0x42, 0x8B, 0xCA));
            using var sun = new SKPaint { IsAntialias = true, Color = Yellow };
            canvas.DrawCircle(150, 45, 28, sun);
            using var arrow = new SKPaint { IsAntialias = true, Color = new SKColor(0xC6, 0x28, 0x28) };
            canvas.DrawRect(30, 60, 30, 150, arrow);
        }

        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return SKImage.FromEncodedData(data);
    }
}
