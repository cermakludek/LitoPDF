using System;
using System.IO;
using LitoPDF.Drawing;
using LitoPDF.Drawing.Svg;
using SkiaSharp;

namespace LitoPDF.Infrastructure;

/// <summary>
/// An SVG image, parsed once and drawn as vector graphics (paths, gradients, clips and text, never a raster) wherever it is
/// placed with <c>container.Svg(svgImage)</c>. An instance is immutable: share it between documents and threads to parse a
/// logo or an icon only once.
/// </summary>
/// <remarks>
/// <para>
/// Supported (docs/adr/0005-svg.md): path data with every command, the basic shapes, groups, transforms, nested
/// <c>svg</c>, <c>viewBox</c> and <c>preserveAspectRatio</c>, <c>use</c>/<c>symbol</c>/<c>defs</c>, fill and stroke with
/// all stroke properties, fill rules, opacity, fill and stroke opacity, linear and radial gradients (units, transform,
/// spread, <c>href</c> inheritance), <c>clipPath</c>, presentation attributes, the <c>style</c> attribute, <c>&lt;style&gt;</c>
/// rules with type, class and id selectors, <c>currentColor</c>, <c>text</c>/<c>tspan</c> drawn with the document's fonts
/// (the text stays searchable text), and raster images embedded as <c>data:</c> URIs.
/// </para>
/// <para>
/// Ignored without an error: masks, filters, patterns, markers, <c>foreignObject</c>, animation, scripts, and every
/// external reference (nothing is ever loaded from a file or the network). The XML is read without DTD processing, so
/// entity expansion cannot be abused; documents that exceed the size, nesting or complexity limits are refused with an
/// <see cref="ArgumentException"/>.
/// </para>
/// </remarks>
public sealed class SvgImage
{
    /// <summary>CSS pixels (SVG user units) per point: 96 px = 72 pt.</summary>
    private const float PointsPerPixel = 0.75f;

    internal SvgCompiled Compiled { get; }

    private SvgImage(SvgCompiled compiled)
    {
        Compiled = compiled;
    }

    /// <summary>
    /// The intrinsic width in points: the <c>width</c> attribute of the root element, else derived from <c>height</c> and the
    /// viewBox's aspect ratio, else the viewBox width; 1 user unit (CSS pixel) = 0.75 pt. 225 pt (300 px) when nothing is known.
    /// </summary>
    public float Width => Compiled.IntrinsicWidth * PointsPerPixel;

    /// <summary>The intrinsic height in points, as <see cref="Width"/>; 112.5 pt (150 px) when nothing is known.</summary>
    public float Height => Compiled.IntrinsicHeight * PointsPerPixel;

    /// <summary>Parses SVG markup.</summary>
    /// <exception cref="ArgumentException">The markup is not well-formed XML, has no <c>svg</c> root or exceeds a limit.</exception>
    public static SvgImage FromText(string svg)
    {
        ArgumentNullException.ThrowIfNull(svg);
        using var reader = new StringReader(svg);
        return Compile(() => SvgDomReader.Read(reader));
    }

    /// <summary>Reads an SVG file (the encoding is taken from the XML declaration or byte order mark, UTF-8 by default).</summary>
    public static SvgImage FromFile(string filePath)
    {
        ArgumentNullException.ThrowIfNull(filePath);
        using var stream = File.OpenRead(filePath);
        return FromStream(stream);
    }

    /// <summary>Reads an SVG document from a stream, which is left open.</summary>
    public static SvgImage FromStream(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        return Compile(() => SvgDomReader.Read(stream));
    }

    private static SvgImage Compile(Func<SvgNode> read)
    {
        try
        {
            return new SvgImage(SvgCompiler.Compile(read()));
        }
        catch (SvgLimitException exception)
        {
            throw new ArgumentException($"The SVG is too complex: {exception.Message}", exception);
        }
    }

    /// <summary>
    /// Draws the image into the rectangle of <paramref name="size"/> at the canvas's origin: the viewBox (or the intrinsic
    /// size) mapped by the root's <c>preserveAspectRatio</c> and clipped to the rectangle.
    /// </summary>
    internal void Draw(SvgRenderContext context, Size size)
    {
        if (size.Width <= Size.Epsilon || size.Height <= Size.Epsilon)
            return;

        var canvas = context.Canvas;
        var viewport = SKRect.Create(0, 0, size.Width, size.Height);

        canvas.Save();
        canvas.ClipPath(new Drawing.Vector.VectorPath().AddRectangle(0, 0, size.Width, size.Height), Drawing.Vector.FillRule.NonZero);
        canvas.Transform(Compiled.AspectRatio.ViewBoxTransform(Compiled.ViewBox, viewport));
        Compiled.Root.Draw(context);
        canvas.Restore();
    }
}
