using System;
using System.Collections.Generic;
using LitoPDF.Drawing.Vector;
using LitoPDF.Infrastructure;
using SkiaSharp;

namespace LitoPDF.Drawing.Svg
{
    /// <summary>What a compiled SVG is drawn with: the canvas, and for text the document's fonts and default text style.</summary>
    internal sealed class SvgRenderContext(ICanvas canvas, DocumentSpecificFontManager? fonts, TextStyle defaultTextStyle, bool checkGlyphs = true)
    {
        /// <summary>Whether a character the font of SVG text lacks fails the document (<c>CheckIfAllTextGlyphsAreAvailable</c>).</summary>
        public bool CheckGlyphs { get; } = checkGlyphs;

        public ICanvas Canvas { get; } = canvas;

        /// <summary>The fonts of the document; null draws no text (a canvas without fonts).</summary>
        public DocumentSpecificFontManager? Fonts { get; } = fonts;

        /// <summary>The text style in effect where the SVG is placed: its font family is the fallback of SVG text.</summary>
        public TextStyle DefaultTextStyle { get; } = defaultTextStyle;
    }

    /// <summary>
    /// A node of a compiled SVG: everything resolved that does not depend on the document it is drawn into (styles, units,
    /// paint servers, clip paths, use references), so one compiled SVG is drawn by any number of documents and threads.
    /// Built once by <see cref="SvgCompiler"/>, never changed afterwards.
    /// </summary>
    internal abstract class SvgDrawable
    {
        /// <summary>The element's transformation (its <c>transform</c>, and what places a viewport), null for none.</summary>
        public SKMatrix? Transform { get; set; }

        /// <summary>
        /// The element's <c>opacity</c> (group opacity): content that paints more than once is composited as one layer
        /// (<see cref="ICanvas.SaveLayer"/>) and blended with what lies under it, so overlapping children (and the fill under
        /// a stroke) do not show through each other; content of one paint operation gets the opacity multiplied in, which
        /// looks the same and needs no layer.
        /// </summary>
        public float Opacity { get; set; } = 1;

        /// <summary>
        /// Whether the element paints with at most one operation (one fill, one stroke or one image), so multiplying its alpha
        /// equals compositing it as a group.
        /// </summary>
        internal virtual bool PaintsOnce => false;

        /// <summary>The clip of the element (<c>clip-path</c>, a viewport) in its space after <see cref="Transform"/>.</summary>
        public SvgClip? Clip { get; set; }

        /// <summary>The bounding box of the content in the element's space after <see cref="Transform"/>; empty when unknown.</summary>
        public SKRect LocalBounds { get; set; }

        /// <summary>The bounding box in the parent's space.</summary>
        public SKRect OuterBounds => LocalBounds.IsEmpty || Transform is not { } matrix ? LocalBounds : matrix.MapRect(LocalBounds);

        public void Draw(SvgRenderContext context)
        {
            var canvas = context.Canvas;
            var saved = Transform != null || Clip != null || Opacity < 1;
            var layer = Opacity < 1 && !PaintsOnce;

            if (saved)
            {
                if (layer)
                    canvas.SaveLayer(Opacity);
                else
                    canvas.Save();

                if (Transform is { } matrix)
                    canvas.Transform(matrix);

                if (Clip is { } clip)
                    canvas.ClipPath(clip.Path, clip.Rule);

                if (Opacity < 1 && !layer)
                    canvas.MultiplyOpacity(Opacity);
            }

            DrawContent(context);

            if (saved)
                canvas.Restore();
        }

        protected abstract void DrawContent(SvgRenderContext context);
    }

    /// <summary>A clip: the inside of a path by a rule. An empty path clips everything away.</summary>
    internal sealed record SvgClip(VectorPath Path, FillRule Rule);

    internal sealed class SvgGroup(IReadOnlyList<SvgDrawable> children) : SvgDrawable
    {
        public IReadOnlyList<SvgDrawable> Children { get; } = children;

        internal override bool PaintsOnce => Children.Count == 0 || Children.Count == 1 && Children[0].PaintsOnce;

        protected override void DrawContent(SvgRenderContext context)
        {
            foreach (var child in Children)
                child.Draw(context);
        }
    }

    /// <summary>A filled and/or stroked path: every basic shape and <c>path</c>.</summary>
    internal sealed class SvgShape(VectorPath path) : SvgDrawable
    {
        public VectorPath Path { get; } = path;

        public VectorPaint? Fill { get; init; }

        public FillRule FillRule { get; init; }

        public VectorPaint? Stroke { get; init; }

        public StrokeStyle? StrokeStyle { get; init; }

        /// <summary><c>paint-order: stroke</c>: the stroke is painted below the fill.</summary>
        public bool StrokeFirst { get; init; }

        internal override bool PaintsOnce => Fill == null || Stroke == null || StrokeStyle == null;

        protected override void DrawContent(SvgRenderContext context)
        {
            if (StrokeFirst)
                DrawStroke(context.Canvas);

            if (Fill != null)
                context.Canvas.FillPath(Path, Fill, FillRule);

            if (!StrokeFirst)
                DrawStroke(context.Canvas);
        }

        private void DrawStroke(ICanvas canvas)
        {
            if (Stroke != null && StrokeStyle != null)
                canvas.StrokePath(Path, Stroke, StrokeStyle);
        }
    }

    /// <summary>A raster image embedded as a <c>data:</c> URI, drawn into its rectangle.</summary>
    internal sealed class SvgRasterImage(SKImage image, SKRect destination) : SvgDrawable
    {
        public SKImage Image { get; } = image;

        public SKRect Destination { get; } = destination;

        internal override bool PaintsOnce => true;

        protected override void DrawContent(SvgRenderContext context) =>
            context.Canvas.DrawImage(Image, new Position(Destination.Left, Destination.Top), new Size(Destination.Width, Destination.Height));
    }

    internal enum SvgTextAnchor : byte
    {
        Start,
        Middle,
        End,
    }

    internal enum SvgBaseline : byte
    {
        Alphabetic,
        Middle,
        Central,
        Hanging,
        TextTop,
        TextBottom,
    }

    /// <summary>
    /// A run of SVG text in one style: the character data of a <c>text</c> or <c>tspan</c> after white-space handling, with
    /// the position attributes that start it. A run with <see cref="X"/> or <see cref="Y"/> starts a new text chunk, which is
    /// aligned by the <see cref="Anchor"/> of its first run.
    /// </summary>
    internal sealed record SvgTextRun(string Text, string? FontFamilies, float FontSize, int FontWeight, bool Italic, SKColor? Fill,
        float? X, float? Y, float Dx, float Dy, SvgTextAnchor Anchor, SvgBaseline Baseline);

    /// <summary>
    /// A <c>text</c> element, drawn with LitoPDF's text engine and the document's fonts, so it stays text in a PDF (searchable,
    /// copyable, embedded font subsets). See <see cref="SvgImage"/> for what is supported.
    /// </summary>
    internal sealed class SvgText(IReadOnlyList<SvgTextRun> runs) : SvgDrawable
    {
        private static readonly string[] GenericFamilies = ["serif", "sans-serif", "monospace", "cursive", "fantasy", "system-ui", "ui-sans-serif", "ui-serif", "ui-monospace", "math", "emoji"];

        public IReadOnlyList<SvgTextRun> Runs { get; } = runs;

        /// <summary>
        /// The text style of a run: the first family of <c>font-family</c> that is registered with LitoPDF (by name, case
        /// ignored), else the family of the surrounding default text style; never a system font, so the output is the same
        /// on every machine.
        /// </summary>
        public static TextStyle StyleOf(SvgTextRun run, DocumentSpecificFontManager fonts, TextStyle defaultTextStyle)
        {
            var family = ResolveFamily(run.FontFamilies, fonts) ?? defaultTextStyle.FontFamily ?? TextStyle.LibraryDefault.FontFamily;
            var color = run.Fill ?? SKColors.Black;

            return TextStyle.LibraryDefault with
            {
                FontFamily = family,
                Size = run.FontSize,
                FontWeight = (FontWeight)Math.Clamp(run.FontWeight, 1, 1000),
                IsItalic = run.Italic,
                Color = $"#{color.Alpha:X2}{color.Red:X2}{color.Green:X2}{color.Blue:X2}",
            };
        }

        private static string? ResolveFamily(string? families, DocumentSpecificFontManager fonts)
        {
            if (string.IsNullOrWhiteSpace(families))
                return null;

            foreach (var entry in families.Split(','))
            {
                var name = entry.Trim().Trim('"', '\'').Trim();
                if (name.Length == 0 || Array.IndexOf(GenericFamilies, name.ToLowerInvariant()) >= 0)
                    continue;

                if (fonts.StyleSets.ContainsKey(name))
                    return name;

                foreach (var registered in fonts.StyleSets.Keys)
                {
                    if (string.Equals(registered, name, StringComparison.OrdinalIgnoreCase))
                        return registered;
                }
            }

            return null;
        }

        protected override void DrawContent(SvgRenderContext context)
        {
            if (context.Fonts is not { } fonts)
                return;

            var penX = 0f;
            var penY = 0f;
            var index = 0;

            while (index < Runs.Count)
            {
                // a text chunk: runs up to the next absolute position
                var end = index + 1;
                while (end < Runs.Count && Runs[end].X == null && Runs[end].Y == null)
                    end++;

                var count = end - index;
                var shaped = new TextShapingResult[count];
                var styles = new TextStyle[count];
                var positions = new SKPoint[count];
                var chunkStart = 0f;

                for (var i = 0; i < count; i++)
                {
                    var run = Runs[index + i];
                    penX = run.X ?? penX;
                    penY = run.Y ?? penY;
                    penX += run.Dx;
                    penY += run.Dy;

                    if (i == 0)
                        chunkStart = penX;

                    styles[i] = StyleOf(run, fonts, context.DefaultTextStyle);

                    if (context.CheckGlyphs)
                        CheckGlyphs(run.Text, styles[i], fonts);

                    shaped[i] = fonts.ToTextShaper(styles[i]).Shape(run.Text);
                    positions[i] = new SKPoint(penX, penY);

                    for (var g = 0; g < shaped[i].Length; g++)
                        penX += shaped[i][g].Width;
                }

                var width = penX - chunkStart;
                var shift = Runs[index].Anchor switch
                {
                    SvgTextAnchor.Middle => -width / 2,
                    SvgTextAnchor.End => -width,
                    _ => 0,
                };

                for (var i = 0; i < count; i++)
                {
                    var run = Runs[index + i];
                    var result = shaped[i];

                    if (run.Fill is { Alpha: > 0 } && result.Length > 0)
                    {
                        var glyphRun = result.PositionText(0, result.Length - 1, styles[i]);

                        if (glyphRun != null)
                        {
                            var baseline = BaselineShift(run.Baseline, fonts, styles[i]);
                            context.Canvas.DrawText(glyphRun, new Position(positions[i].X + shift, positions[i].Y + baseline), styles[i], fonts);
                            glyphRun.Return();
                        }
                    }

                    result.Release();
                }

                penX += shift;
                index = end;
            }
        }

        /// <summary>
        /// SVG text uses one font per run (no fallback fonts): a character that font lacks fails the document, as for other
        /// text, instead of drawing the .notdef glyph (which PDF/A forbids).
        /// </summary>
        private static void CheckGlyphs(string text, TextStyle style, DocumentSpecificFontManager fonts)
        {
            var font = fonts.ToFont(style);
            if (fonts.ContainsAllGlyphs(font, text))
                return;

            for (var i = 0; i < text.Length; i += char.IsSurrogatePair(text, i) ? 2 : 1)
            {
                var codepoint = char.ConvertToUtf32(text, i);
                if (Elements.Text.FontFallback.IsInvisible(codepoint) || fonts.ContainsGlyph(font, codepoint))
                    continue;

                throw new Exceptions.DocumentDrawingException(
                    $"The SVG text '{text}' contains the character U+{codepoint:X4} '{char.ConvertFromUtf32(codepoint)}', which the font '{style.FontFamily}' does not have. " +
                    "SVG text is drawn with one font per text run: register a font that has the character and name it in the SVG's font-family, " +
                    "or disable the check with 'DocumentSettings.CheckIfAllTextGlyphsAreAvailable' (the character is then drawn as an empty box).");
            }
        }

        private static float BaselineShift(SvgBaseline baseline, DocumentSpecificFontManager fonts, TextStyle style)
        {
            if (baseline == SvgBaseline.Alphabetic)
                return 0;

            var metrics = fonts.ToFont(style).Metrics;

            return baseline switch
            {
                SvgBaseline.Middle => metrics.XHeight / 2,
                SvgBaseline.Central => -(metrics.Ascent + metrics.Descent) / 2,
                SvgBaseline.Hanging => metrics.CapHeight,
                SvgBaseline.TextTop => -metrics.Ascent,
                SvgBaseline.TextBottom => -metrics.Descent,
                _ => 0,
            };
        }
    }
}
