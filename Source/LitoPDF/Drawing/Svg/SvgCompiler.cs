using System;
using System.Collections.Generic;
using System.Text;
using LitoPDF.Drawing.Vector;
using SkiaSharp;

namespace LitoPDF.Drawing.Svg
{
    /// <summary>The viewport lengths are relative to: percentages of width, height and the normalised diagonal.</summary>
    internal readonly record struct SvgViewport(float Width, float Height)
    {
        /// <summary>SVG 1.1 section 7.10: sqrt((w² + h²) / 2), for lengths that are neither horizontal nor vertical.</summary>
        public float Diagonal => (float)Math.Sqrt((Width * Width + Height * Height) / 2.0);
    }

    internal enum SvgPaintKind : byte
    {
        None,
        Color,
        CurrentColor,
        Server,
    }

    /// <summary>A specified paint (SVG 1.1 section 11.2): none, a colour, currentColor or a paint server with an optional fallback.</summary>
    internal sealed record SvgPaintSpec(SvgPaintKind Kind, SKColor Color = default, string? ServerId = null, SvgPaintSpec? Fallback = null)
    {
        public static readonly SvgPaintSpec None = new(SvgPaintKind.None);
        public static readonly SvgPaintSpec Black = new(SvgPaintKind.Color, SKColors.Black);
        public static readonly SvgPaintSpec CurrentColor = new(SvgPaintKind.CurrentColor);

        public static SvgPaintSpec? Parse(string value)
        {
            value = value.Trim();

            if (value.StartsWith("url(", StringComparison.OrdinalIgnoreCase))
            {
                var close = value.IndexOf(')');
                if (close < 0)
                    return null;

                var id = ParseUrlId(value[..(close + 1)]);
                var rest = value[(close + 1)..].Trim();
                var fallback = rest.Length > 0 ? Parse(rest) : null;
                return id == null ? fallback : new SvgPaintSpec(SvgPaintKind.Server, default, id, fallback);
            }

            if (value == "none")
                return None;

            if (value.Equals("currentColor", StringComparison.OrdinalIgnoreCase))
                return CurrentColor;

            return SvgColors.TryParse(value, out var color) ? new SvgPaintSpec(SvgPaintKind.Color, color) : null;
        }

        /// <summary>The fragment of a local IRI reference <c>url(#id)</c> or <c>#id</c>; null for anything external.</summary>
        public static string? ParseUrlId(string value)
        {
            value = value.Trim();

            if (value.StartsWith("url(", StringComparison.OrdinalIgnoreCase) && value.EndsWith(')'))
                value = value[4..^1].Trim().Trim('"', '\'').Trim();

            return value.Length > 1 && value[0] == '#' ? value[1..] : null;
        }
    }

    /// <summary>The computed values of the inherited properties of an element (and font size, which em units need).</summary>
    internal sealed class SvgStyle
    {
        public SvgPaintSpec Fill = SvgPaintSpec.Black;
        public float FillOpacity = 1;
        public FillRule FillRule = FillRule.NonZero;
        public SvgPaintSpec Stroke = SvgPaintSpec.None;
        public float StrokeWidth = 1;
        public float StrokeOpacity = 1;
        public LineCap Cap = LineCap.Butt;
        public LineJoin Join = LineJoin.Miter;
        public float MiterLimit = 4;
        public float[]? Dash;
        public float DashOffset;
        public SKColor Color = SKColors.Black;
        public bool Visible = true;
        public string? FontFamily;
        public float FontSize = 16;
        public int FontWeight = 400;
        public bool Italic;
        public SvgTextAnchor Anchor = SvgTextAnchor.Start;
        public SvgBaseline Baseline = SvgBaseline.Alphabetic;
        public FillRule ClipRule = FillRule.NonZero;
        public bool StrokeFirst;

        public SvgStyle Clone() => (SvgStyle)MemberwiseClone();
    }

    /// <summary>The result of compiling an SVG document.</summary>
    internal sealed record SvgCompiled(SvgGroup Root, SKRect ViewBox, SvgAspectRatio AspectRatio, float IntrinsicWidth, float IntrinsicHeight,
        IReadOnlyList<SvgText> Texts);

    /// <summary>
    /// Turns the DOM of an SVG document into the drawing model (<see cref="SvgDrawable"/>): the CSS cascade and inheritance,
    /// units, geometry of the shapes, paint servers, clip paths, <c>use</c> and <c>symbol</c>, nested viewports, text and
    /// embedded raster images. Limits the work a hostile document can cause: references are followed at most
    /// <see cref="MaxReferenceDepth"/> deep and never in a cycle, and the compiled drawing has at most
    /// <see cref="MaxDrawables"/> nodes and <see cref="MaxPathSegments"/> path segments (exponential <c>use</c> chains
    /// hit those limits instead of exhausting memory).
    /// </summary>
    internal sealed class SvgCompiler
    {
        public const int MaxDrawables = 200_000;
        public const int MaxPathSegments = 4_000_000;
        public const int MaxReferenceDepth = 32;

        // properties that may be given as presentation attributes (SVG 1.1 section 6.4) and in CSS
        private static readonly HashSet<string> Properties =
        [
            "fill", "fill-opacity", "fill-rule", "stroke", "stroke-width", "stroke-opacity", "stroke-linecap", "stroke-linejoin",
            "stroke-miterlimit", "stroke-dasharray", "stroke-dashoffset", "opacity", "color", "display", "visibility",
            "font-family", "font-size", "font-weight", "font-style", "text-anchor", "clip-path", "clip-rule", "stop-color",
            "stop-opacity", "dominant-baseline", "alignment-baseline", "paint-order", "overflow", "mask", "filter",
        ];

        private static readonly HashSet<string> Shapes = ["path", "rect", "circle", "ellipse", "line", "polyline", "polygon"];

        private readonly Dictionary<string, SvgNode> _ids = new(StringComparer.Ordinal);
        private readonly SvgStyleSheet _styleSheet = new();
        private readonly HashSet<SvgNode> _references = [];
        private readonly List<SvgText> _texts = [];
        private int _drawables;
        private int _segments;

        private SvgCompiler()
        {
        }

        public static SvgCompiled Compile(SvgNode root)
        {
            var compiler = new SvgCompiler();
            compiler.Index(root);
            compiler.Cascade(root);
            return compiler.CompileRoot(root);
        }

        #region Preparation: ids, style sheets, cascade

        private void Index(SvgNode root)
        {
            var stack = new Stack<SvgNode>();
            stack.Push(root);

            // document order, so the first element with an id wins
            var ordered = new List<SvgNode>();
            while (stack.Count > 0)
            {
                var node = stack.Pop();
                ordered.Add(node);
                for (var i = node.Children.Count - 1; i >= 0; i--)
                    stack.Push(node.Children[i]);
            }

            foreach (var node in ordered)
            {
                if (node.IsText)
                    continue;

                if (node.Id is { Length: > 0 } id)
                    _ids.TryAdd(id, node);

                if (node.Name == "style" && node.Attribute("type") is null or "" or "text/css")
                {
                    var css = new StringBuilder();
                    foreach (var child in node.Children)
                    {
                        if (child.IsText)
                            css.Append(child.Text);
                    }

                    _styleSheet.Add(css.ToString());
                }
            }
        }

        /// <summary>The specified values of every element: presentation attributes, then the style sheet, then the style attribute.</summary>
        private void Cascade(SvgNode root)
        {
            var stack = new Stack<SvgNode>();
            stack.Push(root);

            while (stack.Count > 0)
            {
                var node = stack.Pop();
                if (node.IsText)
                    continue;

                var specified = new Dictionary<string, string>(StringComparer.Ordinal);

                foreach (var (name, value) in node.Attributes)
                {
                    if (Properties.Contains(name))
                        specified[name] = value.Trim();
                }

                if (!_styleSheet.IsEmpty)
                    _styleSheet.Apply(node, specified);

                if (node.Attribute("style") is { } style)
                {
                    foreach (var (name, value) in SvgStyleSheet.ParseDeclarations(style))
                        specified[name] = value;
                }

                node.Specified = specified;

                foreach (var child in node.Children)
                    stack.Push(child);
            }
        }

        #endregion

        #region Root and viewports

        private SvgCompiled CompileRoot(SvgNode root)
        {
            var viewBox = SvgValues.ParseViewBox(root.Attribute("viewBox"));
            var width = AbsoluteLength(root.Attribute("width"));
            var height = AbsoluteLength(root.Attribute("height"));

            // the intrinsic size (CSS Images 3 section 4 for SVG): width and height when absolute, the missing one from the
            // viewBox's aspect ratio, else the viewBox's own size; 300 × 150 when nothing is known
            if (viewBox is { } box)
            {
                if (width == null && height == null)
                {
                    width = box.Width;
                    height = box.Height;
                }
                else if (width == null)
                {
                    width = height!.Value * box.Width / box.Height;
                }
                else if (height == null)
                {
                    height = width.Value * box.Height / box.Width;
                }
            }

            var intrinsicWidth = width is > 0 ? width.Value : 300;
            var intrinsicHeight = height is > 0 ? height.Value : 150;

            // without a viewBox the user space is the intrinsic size, scaled to the space the element gets
            var effectiveViewBox = viewBox ?? SKRect.Create(0, 0, intrinsicWidth, intrinsicHeight);
            var viewport = new SvgViewport(effectiveViewBox.Width, effectiveViewBox.Height);
            var style = ComputeStyle(root, new SvgStyle(), viewport);

            var children = CompileChildren(root, style, viewport);
            var group = new SvgGroup(children) { LocalBounds = Union(children) };
            ApplyOpacityAndClip(root, group, viewport);

            return new SvgCompiled(group, effectiveViewBox, SvgAspectRatio.Parse(root.Attribute("preserveAspectRatio")),
                intrinsicWidth, intrinsicHeight, _texts);
        }

        /// <summary>An absolute length in user units (px); null when missing, a percentage, font-relative, zero or negative.</summary>
        private static float? AbsoluteLength(string? text) =>
            SvgLength.TryParse(text, out var length) && length.Unit == SvgLengthUnit.Number && length.Value > 0 ? length.Value : null;

        private List<SvgDrawable> CompileChildren(SvgNode node, SvgStyle style, SvgViewport viewport)
        {
            var result = new List<SvgDrawable>();

            foreach (var child in node.Children)
            {
                if (CompileNode(child, style, viewport) is { } drawable)
                    result.Add(drawable);
            }

            return result;
        }

        private static SKRect Union(IReadOnlyList<SvgDrawable> drawables)
        {
            var result = SKRect.Empty;

            foreach (var drawable in drawables)
            {
                var bounds = drawable.OuterBounds;
                if (bounds.IsEmpty)
                    continue;

                if (result.IsEmpty)
                    result = bounds;
                else
                    result.Union(bounds);
            }

            return result;
        }

        #endregion

        #region Elements

        private SvgDrawable? CompileNode(SvgNode node, SvgStyle parentStyle, SvgViewport viewport)
        {
            if (node.IsText || Value(node, "display") == "none")
                return null;

            if (++_drawables > MaxDrawables)
                throw new SvgLimitException($"The SVG draws more than {MaxDrawables} elements (use references included).");

            var style = ComputeStyle(node, parentStyle, viewport);

            var drawable = node.Name switch
            {
                "g" or "a" => Group(node, style, viewport),
                "switch" => Switch(node, style, viewport),
                "svg" => NestedViewport(node, node, style, viewport, null, null),
                "use" => Use(node, style, viewport),
                "text" => Text(node, style, viewport),
                "image" => Image(node, viewport),
                _ when Shapes.Contains(node.Name) => Shape(node, style, viewport),
                _ => null,
            };

            if (drawable == null)
                return null;

            // the element's transform (SVG 2 allows it on nested svg elements too)
            if (SvgValues.ParseTransform(node.Attribute("transform")) is { } transform)
            {
                if (!transform.IsInvertible)
                    return null;

                drawable = Wrap(drawable);
                drawable.Transform = transform;
            }

            return ApplyOpacityAndClip(node, drawable, viewport);
        }

        /// <summary>A group around <paramref name="drawable"/> when it already has its own transformation, clip or opacity.</summary>
        private static SvgDrawable Wrap(SvgDrawable drawable)
        {
            if (drawable.Transform == null && drawable.Clip == null && drawable.Opacity >= 1)
                return drawable;

            return new SvgGroup([drawable]) { LocalBounds = drawable.OuterBounds };
        }

        private SvgDrawable? ApplyOpacityAndClip(SvgNode node, SvgDrawable drawable, SvgViewport viewport)
        {
            var opacity = Opacity(Value(node, "opacity"));
            var clipValue = Value(node, "clip-path");
            SvgClip? clip = null;

            if (clipValue != null && SvgPaintSpec.ParseUrlId(clipValue) is { } id && _ids.TryGetValue(id, out var clipNode) && clipNode.Name == "clipPath")
                clip = ClipPath(clipNode, drawable.OuterBounds, viewport);

            if (opacity <= 0)
                return null;

            if (opacity >= 1 && clip == null)
                return drawable;

            // the clip and the opacity act in the element's space after its transformation: around it
            var wrapper = new SvgGroup([drawable]) { LocalBounds = drawable.OuterBounds, Opacity = opacity, Clip = clip };
            return wrapper;
        }

        private SvgDrawable? Group(SvgNode node, SvgStyle style, SvgViewport viewport)
        {
            var children = CompileChildren(node, style, viewport);
            return children.Count == 0 ? null : new SvgGroup(children) { LocalBounds = Union(children) };
        }

        /// <summary><c>switch</c>: the first child that is rendered (conditional attributes are not evaluated, so that is the first).</summary>
        private SvgDrawable? Switch(SvgNode node, SvgStyle style, SvgViewport viewport)
        {
            foreach (var child in node.Children)
            {
                if (CompileNode(child, style, viewport) is { } drawable)
                    return drawable;
            }

            return null;
        }

        /// <summary>
        /// A new viewport (a nested <c>svg</c>, or a <c>symbol</c> or <c>svg</c> instanced by <c>use</c>): placed at x, y with
        /// width and height (100 % by default, or those of the <c>use</c>), its viewBox mapped by preserveAspectRatio and the
        /// content clipped to the viewport unless <c>overflow</c> is visible.
        /// </summary>
        private SvgDrawable? NestedViewport(SvgNode element, SvgNode sizing, SvgStyle style, SvgViewport viewport, float? useWidth, float? useHeight)
        {
            var x = Length(element.Attribute("x"), viewport.Width, style, 0);
            var y = Length(element.Attribute("y"), viewport.Height, style, 0);
            var width = useWidth ?? Length(sizing.Attribute("width"), viewport.Width, style, viewport.Width);
            var height = useHeight ?? Length(sizing.Attribute("height"), viewport.Height, style, viewport.Height);

            if (width <= 0 || height <= 0)
                return null;

            var viewBox = SvgValues.ParseViewBox(element.Attribute("viewBox"));
            var inner = viewBox is { } box ? new SvgViewport(box.Width, box.Height) : new SvgViewport(width, height);
            var children = CompileChildren(element, style, inner);
            if (children.Count == 0)
                return null;

            var viewportRect = SKRect.Create(x, y, width, height);
            var content = new SvgGroup(children) { LocalBounds = Union(children) };

            content.Transform = viewBox is { } vb
                ? SvgAspectRatio.Parse(element.Attribute("preserveAspectRatio")).ViewBoxTransform(vb, viewportRect)
                : SKMatrix.CreateTranslation(x, y);

            var overflow = Value(element, "overflow");
            if (overflow is "visible" or "auto")
                return content;

            return new SvgGroup([content])
            {
                LocalBounds = viewportRect,
                Clip = new SvgClip(new VectorPath().AddRectangle(x, y, width, height), FillRule.NonZero),
            };
        }

        /// <summary>
        /// <c>use</c>: the referenced element drawn in place of the use element, inheriting the use element's style, moved by
        /// x and y. A <c>symbol</c> or <c>svg</c> gets a viewport of the use element's width and height. References to an
        /// ancestor (or any cycle) and chains deeper than <see cref="MaxReferenceDepth"/> draw nothing.
        /// </summary>
        private SvgDrawable? Use(SvgNode node, SvgStyle style, SvgViewport viewport)
        {
            if (SvgPaintSpec.ParseUrlId(node.Attribute("href") ?? string.Empty) is not { } id || !_ids.TryGetValue(id, out var target))
                return null;

            if (IsAncestorOrSelf(target, node) || _references.Contains(target) || _references.Count >= MaxReferenceDepth)
                return null;

            _references.Add(target);

            try
            {
                var x = Length(node.Attribute("x"), viewport.Width, style, 0);
                var y = Length(node.Attribute("y"), viewport.Height, style, 0);

                SvgDrawable? content;

                if (target.Name is "symbol" or "svg")
                {
                    if (Value(target, "display") == "none")
                        return null;

                    float? width = SvgLength.TryParse(node.Attribute("width"), out var w) ? w.Resolve(viewport.Width, style.FontSize) : null;
                    float? height = SvgLength.TryParse(node.Attribute("height"), out var h) ? h.Resolve(viewport.Height, style.FontSize) : null;
                    var targetStyle = ComputeStyle(target, style, viewport);

                    // the symbol's own x and y (SVG 2) place it inside the use element's translation
                    content = NestedViewport(target, target, targetStyle, viewport, width ?? SizeOf(target, "width", viewport.Width, targetStyle),
                        height ?? SizeOf(target, "height", viewport.Height, targetStyle));

                    if (content != null && target.Name == "svg" && SvgValues.ParseTransform(target.Attribute("transform")) is { IsInvertible: true } transform)
                    {
                        content = Wrap(content);
                        content.Transform = transform;
                    }

                    if (content != null)
                        content = ApplyOpacityAndClip(target, content, viewport);
                }
                else
                {
                    content = CompileNode(target, style, viewport);
                }

                if (content == null)
                    return null;

                if (x == 0 && y == 0)
                    return content;

                var moved = Wrap(content);
                moved.Transform = SKMatrix.CreateTranslation(x, y);
                return moved;
            }
            finally
            {
                _references.Remove(target);
            }
        }

        private float SizeOf(SvgNode node, string attribute, float reference, SvgStyle style) =>
            Length(node.Attribute(attribute), reference, style, reference);

        private static bool IsAncestorOrSelf(SvgNode candidate, SvgNode node)
        {
            for (var current = node; current != null; current = current.Parent)
            {
                if (current == candidate)
                    return true;
            }

            return false;
        }

        #endregion

        #region Shapes

        private SvgDrawable? Shape(SvgNode node, SvgStyle style, SvgViewport viewport)
        {
            if (Geometry(node, style, viewport) is not { } path || path.IsEmpty)
                return null;

            if (!style.Visible)
                return null;

            using var skPath = path.ToSkPath();
            var bounds = skPath.TightBounds;

            // a line has no interior (SVG 1.1 section 9.5), nor has any path without width or height: such a fill paints
            // nothing in SVG, but some PDF viewers draw a zero-area fill as a hairline, so it is not written at all
            var hasInterior = node.Name != "line" && bounds.Width > 0 && bounds.Height > 0;
            var fill = hasInterior ? ResolvePaint(style.Fill, style.FillOpacity, bounds, style, viewport) : null;
            var stroke = style.StrokeWidth > 0 ? ResolvePaint(style.Stroke, style.StrokeOpacity, bounds, style, viewport) : null;

            if (fill == null && stroke == null)
                return null;

            var strokeStyle = stroke == null ? null : new StrokeStyle(style.StrokeWidth)
            {
                Cap = style.Cap,
                Join = style.Join,
                MiterLimit = Math.Max(1, style.MiterLimit),
                Dash = style.Dash,
                DashOffset = style.DashOffset,
            };

            // the bounding box of a stroked shape includes the stroke (for the clip and gradient of a parent group)
            var outer = bounds;
            if (strokeStyle != null)
                outer.Inflate(strokeStyle.Width / 2, strokeStyle.Width / 2);

            return new SvgShape(path)
            {
                Fill = fill,
                FillRule = style.FillRule,
                Stroke = stroke,
                StrokeStyle = strokeStyle,
                StrokeFirst = style.StrokeFirst,
                LocalBounds = outer,
            };
        }

        /// <summary>The geometry of a shape element (SVG 1.1 sections 8 and 9) in its user space; null when it renders nothing.</summary>
        private VectorPath? Geometry(SvgNode node, SvgStyle style, SvgViewport viewport)
        {
            var path = new VectorPath();

            switch (node.Name)
            {
                case "path":
                    _segments += SvgValues.AppendPathData(path, node.Attribute("d"), MaxPathSegments - _segments);
                    break;

                case "rect":
                {
                    var x = Length(node.Attribute("x"), viewport.Width, style, 0);
                    var y = Length(node.Attribute("y"), viewport.Height, style, 0);
                    var width = Length(node.Attribute("width"), viewport.Width, style, 0);
                    var height = Length(node.Attribute("height"), viewport.Height, style, 0);
                    if (width <= 0 || height <= 0)
                        return null;

                    float? rx = SvgLength.TryParse(node.Attribute("rx"), out var rxLength) && rxLength.Value >= 0 ? rxLength.Resolve(viewport.Width, style.FontSize) : null;
                    float? ry = SvgLength.TryParse(node.Attribute("ry"), out var ryLength) && ryLength.Value >= 0 ? ryLength.Resolve(viewport.Height, style.FontSize) : null;

                    // SVG 1.1 section 9.2: a missing radius equals the other, each at most half the side
                    var radiusX = Math.Min(rx ?? ry ?? 0, width / 2);
                    var radiusY = Math.Min(ry ?? rx ?? 0, height / 2);

                    if (radiusX > 0 && radiusY > 0)
                    {
                        var corner = new CornerRadius(radiusX, radiusY);
                        path.AddRoundedRectangle(x, y, width, height, new CornerRadii(corner, corner, corner, corner));
                    }
                    else
                    {
                        path.AddRectangle(x, y, width, height);
                    }

                    break;
                }

                case "circle":
                {
                    var r = Length(node.Attribute("r"), viewport.Diagonal, style, 0);
                    if (r <= 0)
                        return null;

                    path.AddEllipse(Length(node.Attribute("cx"), viewport.Width, style, 0), Length(node.Attribute("cy"), viewport.Height, style, 0), r, r);
                    break;
                }

                case "ellipse":
                {
                    float? rx = SvgLength.TryParse(node.Attribute("rx"), out var rxLength) ? rxLength.Resolve(viewport.Width, style.FontSize) : null;
                    float? ry = SvgLength.TryParse(node.Attribute("ry"), out var ryLength) ? ryLength.Resolve(viewport.Height, style.FontSize) : null;

                    // SVG 2: an auto radius equals the other
                    var radiusX = rx ?? ry ?? 0;
                    var radiusY = ry ?? rx ?? 0;
                    if (radiusX <= 0 || radiusY <= 0)
                        return null;

                    path.AddEllipse(Length(node.Attribute("cx"), viewport.Width, style, 0), Length(node.Attribute("cy"), viewport.Height, style, 0), radiusX, radiusY);
                    break;
                }

                case "line":
                    path.MoveTo(Length(node.Attribute("x1"), viewport.Width, style, 0), Length(node.Attribute("y1"), viewport.Height, style, 0))
                        .LineTo(Length(node.Attribute("x2"), viewport.Width, style, 0), Length(node.Attribute("y2"), viewport.Height, style, 0));
                    break;

                case "polyline":
                case "polygon":
                {
                    var points = SvgValues.ParsePoints(node.Attribute("points"));
                    if (points.Count < 2)
                        return null;

                    if (_segments + points.Count > MaxPathSegments)
                        throw new SvgLimitException($"The SVG has more than {MaxPathSegments} path segments.");

                    _segments += points.Count;
                    path.MoveTo(points[0].X, points[0].Y);
                    for (var i = 1; i < points.Count; i++)
                        path.LineTo(points[i].X, points[i].Y);

                    if (node.Name == "polygon")
                        path.Close();
                    break;
                }

                default:
                    return null;
            }

            return path;
        }

        #endregion

        #region Paint servers

        private VectorPaint? ResolvePaint(SvgPaintSpec spec, float opacity, SKRect bounds, SvgStyle style, SvgViewport viewport)
        {
            switch (spec.Kind)
            {
                case SvgPaintKind.None:
                    return null;
                case SvgPaintKind.Color:
                    return Solid(spec.Color, opacity);
                case SvgPaintKind.CurrentColor:
                    return Solid(style.Color, opacity);
            }

            if (spec.ServerId != null && _ids.TryGetValue(spec.ServerId, out var server) && server.Name is "linearGradient" or "radialGradient")
                return Gradient(server, opacity, bounds, style, viewport);

            // a pattern or a missing server: the fallback, else nothing (SVG 2 section 13.3)
            return spec.Fallback is { } fallback ? ResolvePaint(fallback, opacity, bounds, style, viewport) : null;
        }

        private static SolidPaint? Solid(SKColor color, float opacity)
        {
            var alpha = (byte)Math.Round(color.Alpha * Math.Clamp(opacity, 0, 1));
            return alpha == 0 ? null : new SolidPaint(color.WithAlpha(alpha));
        }

        /// <summary>
        /// A linear or radial gradient (SVG 1.1 section 13.2): attributes and stops inherited through <c>href</c> (no cycles,
        /// at most <see cref="MaxReferenceDepth"/> links), <c>gradientUnits</c> (objectBoundingBox maps the unit square onto
        /// the shape's bounding box; a box without width or height paints nothing), <c>gradientTransform</c>,
        /// <c>spreadMethod</c>; the fill or stroke opacity multiplies the stops' alpha.
        /// </summary>
        private VectorPaint? Gradient(SvgNode gradient, float opacity, SKRect bounds, SvgStyle style, SvgViewport viewport)
        {
            var chain = new List<SvgNode> { gradient };
            var current = gradient;

            while (chain.Count < MaxReferenceDepth
                   && SvgPaintSpec.ParseUrlId(current.Attribute("href") ?? string.Empty) is { } id
                   && _ids.TryGetValue(id, out var referenced)
                   && referenced.Name is "linearGradient" or "radialGradient"
                   && !chain.Contains(referenced))
            {
                chain.Add(referenced);
                current = referenced;
            }

            string? Attribute(string name, bool ownKindOnly = false)
            {
                foreach (var node in chain)
                {
                    if (ownKindOnly && node.Name != gradient.Name)
                        continue;

                    if (node.Attribute(name) is { } value)
                        return value;
                }

                return null;
            }

            var stops = Stops(chain, opacity, style);
            if (stops.Count == 0)
                return null;

            if (stops.Count == 1)
                return stops[0].Color.Alpha == 0 ? null : new SolidPaint(stops[0].Color);

            var objectBoundingBox = Attribute("gradientUnits") != "userSpaceOnUse";
            if (objectBoundingBox && (bounds.Width <= 0 || bounds.Height <= 0))
                return null;

            var spread = Attribute("spreadMethod") switch
            {
                "reflect" => GradientSpread.Reflect,
                "repeat" => GradientSpread.Repeat,
                _ => GradientSpread.Pad,
            };

            var gradientTransform = SvgValues.ParseTransform(Attribute("gradientTransform")) ?? SKMatrix.Identity;
            var transform = objectBoundingBox
                ? SKMatrix.CreateTranslation(bounds.Left, bounds.Top).PreConcat(SKMatrix.CreateScale(bounds.Width, bounds.Height)).PreConcat(gradientTransform)
                : gradientTransform;

            if (!transform.IsInvertible)
                return new SolidPaint(stops[^1].Color);

            SKMatrix? paintTransform = transform.IsIdentity ? null : transform;

            float Coordinate(string name, string fallback, float reference)
            {
                var text = Attribute(name, ownKindOnly: true) ?? fallback;
                if (!SvgLength.TryParse(text, out var length))
                    SvgLength.TryParse(fallback, out length);

                return objectBoundingBox ? length.Resolve(1, style.FontSize) : length.Resolve(reference, style.FontSize);
            }

            if (gradient.Name == "linearGradient")
            {
                var start = new SKPoint(Coordinate("x1", "0%", viewport.Width), Coordinate("y1", "0%", viewport.Height));
                var end = new SKPoint(Coordinate("x2", "100%", viewport.Width), Coordinate("y2", "0%", viewport.Height));
                return new LinearGradientPaint(start, end, stops, spread, paintTransform);
            }

            var center = new SKPoint(Coordinate("cx", "50%", viewport.Width), Coordinate("cy", "50%", viewport.Height));
            var radius = Coordinate("r", "50%", viewport.Diagonal);

            // SVG 1.1 section 13.2.3: a radius of zero paints the last stop's colour
            if (radius <= 0)
                return stops[^1].Color.Alpha == 0 ? null : new SolidPaint(stops[^1].Color);

            var focus = new SKPoint(
                Attribute("fx", ownKindOnly: true) != null ? Coordinate("fx", "50%", viewport.Width) : center.X,
                Attribute("fy", ownKindOnly: true) != null ? Coordinate("fy", "50%", viewport.Height) : center.Y);
            var focalRadius = Math.Max(0, Coordinate("fr", "0%", viewport.Diagonal));

            return new RadialGradientPaint(focus, focalRadius, center, radius, stops, spread, paintTransform);
        }

        private List<GradientStop> Stops(List<SvgNode> chain, float opacity, SvgStyle style)
        {
            var result = new List<GradientStop>();

            foreach (var node in chain)
            {
                foreach (var child in node.Children)
                {
                    if (child.Name != "stop")
                        continue;

                    var offsetText = child.Attribute("offset")?.Trim() ?? "0";
                    var offset = SvgLength.TryParse(offsetText, out var length)
                        ? length.IsPercent ? length.Value / 100 : length.Value
                        : 0;

                    var colorText = Value(child, "stop-color") ?? "black";
                    SKColor color;
                    if (colorText.Equals("currentColor", StringComparison.OrdinalIgnoreCase))
                        color = Value(child, "color") is { } own && SvgColors.TryParse(own, out var parsed) ? parsed : style.Color;
                    else if (!SvgColors.TryParse(colorText, out color))
                        color = SKColors.Black;

                    var stopOpacity = Opacity(Value(child, "stop-opacity"));
                    var alpha = (byte)Math.Round(color.Alpha * stopOpacity * Math.Clamp(opacity, 0, 1));
                    result.Add(new GradientStop(Math.Clamp(offset, 0, 1), color.WithAlpha(alpha)));
                }

                // the stops of the first gradient in the chain that has any
                if (result.Count > 0)
                    break;
            }

            return result;
        }

        #endregion

        #region Clip paths

        /// <summary>
        /// A <c>clipPath</c> (SVG 1.1 section 14.3) as one path in the user space of the element it clips: its shapes (and
        /// <c>use</c> of shapes) with their transforms and <c>clip-rule</c>, the clip path's transform and, for
        /// <c>clipPathUnits="objectBoundingBox"</c>, the mapping of the unit square onto the element's bounding box. Several
        /// shapes are united (Skia path operations); no shape clips everything away. Text inside a clip path and a clip path
        /// on the clip path are not supported (left out).
        /// </summary>
        private SvgClip ClipPath(SvgNode clipPath, SKRect bounds, SvgViewport viewport)
        {
            var transform = SvgValues.ParseTransform(clipPath.Attribute("transform")) ?? SKMatrix.Identity;

            if (clipPath.Attribute("clipPathUnits") == "objectBoundingBox")
            {
                if (bounds.Width <= 0 || bounds.Height <= 0)
                    return new SvgClip(new VectorPath(), FillRule.NonZero);

                transform = SKMatrix.CreateTranslation(bounds.Left, bounds.Top).PreConcat(SKMatrix.CreateScale(bounds.Width, bounds.Height)).PreConcat(transform);
            }

            var clipStyle = ComputeStyle(clipPath, new SvgStyle(), viewport);
            var parts = new List<(VectorPath Path, FillRule Rule)>();

            foreach (var child in clipPath.Children)
                AddClipPart(child, clipStyle, transform, viewport, parts, depth: 0);

            if (parts.Count == 0)
                return new SvgClip(new VectorPath(), FillRule.NonZero);

            if (parts.Count == 1)
                return new SvgClip(parts[0].Path, parts[0].Rule);

            SKPath? union = null;
            try
            {
                foreach (var (path, rule) in parts)
                {
                    using var skPath = path.ToSkPath(rule == FillRule.EvenOdd ? SKPathFillType.EvenOdd : SKPathFillType.Winding);

                    if (union == null)
                    {
                        union = skPath.Op(skPath, SKPathOp.Union);
                        continue;
                    }

                    var next = union.Op(skPath, SKPathOp.Union);
                    if (next == null)
                        continue;

                    union.Dispose();
                    union = next;
                }

                return union == null
                    ? new SvgClip(parts[0].Path, parts[0].Rule)
                    : new SvgClip(FromSkPath(union), union.FillType is SKPathFillType.EvenOdd or SKPathFillType.InverseEvenOdd ? FillRule.EvenOdd : FillRule.NonZero);
            }
            finally
            {
                union?.Dispose();
            }
        }

        private void AddClipPart(SvgNode node, SvgStyle parentStyle, SKMatrix transform, SvgViewport viewport, List<(VectorPath, FillRule)> parts, int depth)
        {
            if (node.IsText || Value(node, "display") == "none" || depth > MaxReferenceDepth)
                return;

            var style = ComputeStyle(node, parentStyle, viewport);
            if (!style.Visible)
                return;

            if (SvgValues.ParseTransform(node.Attribute("transform")) is { } own)
                transform = transform.PreConcat(own);

            if (node.Name == "use")
            {
                if (SvgPaintSpec.ParseUrlId(node.Attribute("href") ?? string.Empty) is { } id && _ids.TryGetValue(id, out var target)
                    && Shapes.Contains(target.Name))
                {
                    var moved = transform.PreConcat(SKMatrix.CreateTranslation(
                        Length(node.Attribute("x"), viewport.Width, style, 0), Length(node.Attribute("y"), viewport.Height, style, 0)));
                    AddClipPart(target, style, moved, viewport, parts, depth + 1);
                }

                return;
            }

            if (!Shapes.Contains(node.Name) || Geometry(node, style, viewport) is not { } path || path.IsEmpty)
                return;

            parts.Add((Transformed(path, transform), style.ClipRule));
        }

        /// <summary>A copy of a path with every point mapped by an affine transformation (exact for lines and Bézier curves).</summary>
        internal static VectorPath Transformed(VectorPath path, SKMatrix matrix)
        {
            if (matrix.IsIdentity)
                return path;

            var result = new VectorPath();
            var points = path.Points;
            var index = 0;

            foreach (var verb in path.Verbs)
            {
                switch (verb)
                {
                    case PathVerb.Move:
                    {
                        var p = matrix.MapPoint(points[index++]);
                        result.MoveTo(p.X, p.Y);
                        break;
                    }
                    case PathVerb.Line:
                    {
                        var p = matrix.MapPoint(points[index++]);
                        result.LineTo(p.X, p.Y);
                        break;
                    }
                    case PathVerb.Cubic:
                    {
                        var c1 = matrix.MapPoint(points[index]);
                        var c2 = matrix.MapPoint(points[index + 1]);
                        var p = matrix.MapPoint(points[index + 2]);
                        index += 3;
                        result.CubicTo(c1.X, c1.Y, c2.X, c2.Y, p.X, p.Y);
                        break;
                    }
                    case PathVerb.Close:
                        result.Close();
                        break;
                }
            }

            return result;
        }

        /// <summary>A Skia path (the result of a path operation) as a vector path; conic sections become quadratic curves.</summary>
        private static VectorPath FromSkPath(SKPath path)
        {
            var result = new VectorPath();
            using var iterator = path.CreateRawIterator();
            Span<SKPoint> points = stackalloc SKPoint[4];

            while (true)
            {
                var verb = iterator.Next(points);
                switch (verb)
                {
                    case SKPathVerb.Move:
                        result.MoveTo(points[0].X, points[0].Y);
                        break;
                    case SKPathVerb.Line:
                        result.LineTo(points[1].X, points[1].Y);
                        break;
                    case SKPathVerb.Quad:
                        result.QuadTo(points[1].X, points[1].Y, points[2].X, points[2].Y);
                        break;
                    case SKPathVerb.Conic:
                    {
                        var quads = SKPath.ConvertConicToQuads(points[0], points[1], points[2], iterator.ConicWeight(), 2);
                        for (var i = 1; i + 1 < quads.Length; i += 2)
                            result.QuadTo(quads[i].X, quads[i].Y, quads[i + 1].X, quads[i + 1].Y);
                        break;
                    }
                    case SKPathVerb.Cubic:
                        result.CubicTo(points[1].X, points[1].Y, points[2].X, points[2].Y, points[3].X, points[3].Y);
                        break;
                    case SKPathVerb.Close:
                        result.Close();
                        break;
                    case SKPathVerb.Done:
                        return result;
                }
            }
        }

        #endregion

        #region Text

        /// <summary>
        /// A <c>text</c> element with its <c>tspan</c>s (SVG 1.1 section 10): runs of character data after the white-space
        /// rules of <c>xml:space</c> (default: newlines removed, tabs to spaces, spaces collapsed, leading and trailing
        /// spaces of the element removed; <c>preserve</c>: newlines and tabs to spaces), each with the first value of its
        /// x, y, dx and dy lists. Per-glyph positions (more than one value), rotate, textLength and textPath are not
        /// supported.
        /// </summary>
        private SvgDrawable? Text(SvgNode node, SvgStyle style, SvgViewport viewport)
        {
            var runs = new List<SvgTextRun>();
            var pendingPosition = (X: First(node.Attribute("x"), viewport.Width, style), Y: First(node.Attribute("y"), viewport.Height, style),
                Dx: First(node.Attribute("dx"), viewport.Width, style) ?? 0, Dy: First(node.Attribute("dy"), viewport.Height, style) ?? 0);

            // text with nothing positioned starts at 0, 0 of the user space
            pendingPosition.X ??= 0;
            pendingPosition.Y ??= 0;

            var endsWithSpace = true;
            CollectRuns(node, style, viewport, runs, ref pendingPosition, ref endsWithSpace, node.Attribute("xml:space") == "preserve");

            // trailing spaces of the element are removed
            if (runs.Count > 0 && node.Attribute("xml:space") != "preserve")
            {
                for (var i = runs.Count - 1; i >= 0; i--)
                {
                    var trimmed = runs[i].Text.TrimEnd(' ');
                    if (trimmed.Length == runs[i].Text.Length)
                        break;

                    runs[i] = runs[i] with { Text = trimmed };
                    if (trimmed.Length > 0)
                        break;
                }
            }

            runs.RemoveAll(run => run.Text.Length == 0 && run.X == null && run.Y == null);
            if (runs.Count == 0)
                return null;

            var text = new SvgText(runs);
            _texts.Add(text);
            return text;
        }

        private void CollectRuns(SvgNode node, SvgStyle style, SvgViewport viewport, List<SvgTextRun> runs,
            ref (float? X, float? Y, float Dx, float Dy) position, ref bool endsWithSpace, bool preserve)
        {
            foreach (var child in node.Children)
            {
                if (child.IsText)
                {
                    var text = NormalizeWhitespace(child.Text, preserve, ref endsWithSpace);
                    if (text.Length == 0 && position.X == null && position.Y == null)
                        continue;

                    var fill = TextFill(style, viewport);
                    runs.Add(new SvgTextRun(text, style.FontFamily, style.FontSize, style.FontWeight, style.Italic, style.Visible ? fill : null,
                        position.X, position.Y, position.Dx, position.Dy, style.Anchor, style.Baseline));
                    position = (null, null, 0, 0);
                    continue;
                }

                if (child.Name != "tspan" || Value(child, "display") == "none")
                    continue;

                var childStyle = ComputeStyle(child, style, viewport);

                if (First(child.Attribute("x"), viewport.Width, childStyle) is { } x)
                    position.X = x;
                if (First(child.Attribute("y"), viewport.Height, childStyle) is { } y)
                    position.Y = y;
                position.Dx += First(child.Attribute("dx"), viewport.Width, childStyle) ?? 0;
                position.Dy += First(child.Attribute("dy"), viewport.Height, childStyle) ?? 0;

                CollectRuns(child, childStyle, viewport, runs, ref position, ref endsWithSpace,
                    child.Attribute("xml:space") is { } space ? space == "preserve" : preserve);
            }
        }

        /// <summary>The colour text is filled with: a solid fill; a gradient fill draws the text in its first stop's colour.</summary>
        private SKColor? TextFill(SvgStyle style, SvgViewport viewport)
        {
            var paint = ResolvePaint(style.Fill, style.FillOpacity, SKRect.Create(0, 0, 1, 1), style, viewport);
            return paint switch
            {
                SolidPaint solid => solid.Color,
                GradientPaint gradient when gradient.Stops.Count > 0 => gradient.Stops[0].Color,
                _ => null,
            };
        }

        private static string NormalizeWhitespace(string text, bool preserve, ref bool endsWithSpace)
        {
            var builder = new StringBuilder(text.Length);

            foreach (var c in text)
            {
                if (preserve)
                {
                    builder.Append(c is '\n' or '\r' or '\t' ? ' ' : c);
                    continue;
                }

                if (c is '\n' or '\r')
                    continue;

                var character = c == '\t' ? ' ' : c;
                if (character == ' ')
                {
                    if (endsWithSpace)
                        continue;
                    endsWithSpace = true;
                }
                else
                {
                    endsWithSpace = false;
                }

                builder.Append(character);
            }

            if (preserve && builder.Length > 0)
                endsWithSpace = builder[^1] == ' ';

            return builder.ToString();
        }

        /// <summary>The first length of a list attribute (x, y, dx, dy of text).</summary>
        private static float? First(string? text, float reference, SvgStyle style)
        {
            if (string.IsNullOrWhiteSpace(text))
                return null;

            var lengths = SvgValues.ParseLengths(text);
            return lengths is { Count: > 0 } ? lengths[0].Resolve(reference, style.FontSize) : null;
        }

        #endregion

        #region Images

        /// <summary>
        /// <c>image</c> with a <c>data:</c> URI of a PNG, JPEG, GIF, BMP or WebP image (base64), placed by x, y, width,
        /// height (the image's pixel size when missing) and preserveAspectRatio, clipped to its viewport. Any other
        /// reference (a file, a URL, an SVG) is ignored: nothing is ever loaded from outside the document.
        /// </summary>
        private SvgDrawable? Image(SvgNode node, SvgViewport viewport)
        {
            var href = node.Attribute("href")?.Trim();
            if (href == null || !href.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase))
                return null;

            var comma = href.IndexOf(',');
            if (comma < 0 || !href[..comma].EndsWith(";base64", StringComparison.OrdinalIgnoreCase))
                return null;

            var mediaType = href[5..comma].ToLowerInvariant();
            if (mediaType.StartsWith("image/svg", StringComparison.Ordinal))
                return null;

            byte[] data;
            try
            {
                var base64 = new StringBuilder(href.Length - comma);
                for (var i = comma + 1; i < href.Length; i++)
                {
                    if (!SvgScanner.IsWhitespace(href[i]))
                        base64.Append(href[i]);
                }

                data = Convert.FromBase64String(base64.ToString());
            }
            catch (FormatException)
            {
                return null;
            }

            var image = SKImage.FromEncodedData(data);
            if (image == null)
                return null;

            var style = new SvgStyle();
            var x = Length(node.Attribute("x"), viewport.Width, style, 0);
            var y = Length(node.Attribute("y"), viewport.Height, style, 0);
            var width = Length(node.Attribute("width"), viewport.Width, style, image.Width);
            var height = Length(node.Attribute("height"), viewport.Height, style, image.Height);

            if (width <= 0 || height <= 0)
            {
                image.Dispose();
                return null;
            }

            var viewportRect = SKRect.Create(x, y, width, height);
            var placement = SvgAspectRatio.Parse(node.Attribute("preserveAspectRatio"))
                .ViewBoxTransform(SKRect.Create(0, 0, image.Width, image.Height), viewportRect);
            var destination = placement.MapRect(SKRect.Create(0, 0, image.Width, image.Height));

            return new SvgGroup([new SvgRasterImage(image, destination)])
            {
                LocalBounds = viewportRect,
                Clip = new SvgClip(new VectorPath().AddRectangle(x, y, width, height), FillRule.NonZero),
            };
        }

        #endregion

        #region Styles

        private static string? Value(SvgNode node, string property)
        {
            if (node.Specified == null || !node.Specified.TryGetValue(property, out var value))
                return null;

            return value == "inherit" ? null : value;
        }

        private static float Opacity(string? text)
        {
            if (text == null)
                return 1;

            if (!SvgLength.TryParse(text, out var length))
                return 1;

            var value = length.IsPercent ? length.Value / 100 : length.Value;
            return Math.Clamp(value, 0, 1);
        }

        private static float Length(string? text, float reference, SvgStyle style, float fallback) =>
            SvgLength.TryParse(text, out var length) ? length.Resolve(reference, style.FontSize) : fallback;

        /// <summary>
        /// The computed inherited properties of an element: those of the parent, replaced by the element's valid specified
        /// values (an invalid value is ignored, as CSS ignores an invalid declaration).
        /// </summary>
        private static SvgStyle ComputeStyle(SvgNode node, SvgStyle parent, SvgViewport viewport)
        {
            var specified = node.Specified;
            if (specified == null || specified.Count == 0)
                return parent;

            var style = parent.Clone();
            string? Get(string name) => specified.TryGetValue(name, out var value) && value != "inherit" ? value : null;

            // first the font size: em units of the other properties use it
            if (Get("font-size") is { } fontSize)
                style.FontSize = FontSize(fontSize, parent.FontSize, viewport);

            if (Get("color") is { } color && SvgColors.TryParse(color, out var parsedColor))
                style.Color = parsedColor;

            if (Get("fill") is { } fill && SvgPaintSpec.Parse(fill) is { } fillPaint)
                style.Fill = fillPaint;

            if (Get("stroke") is { } stroke && SvgPaintSpec.Parse(stroke) is { } strokePaint)
                style.Stroke = strokePaint;

            if (Get("fill-opacity") is { } fillOpacity)
                style.FillOpacity = Opacity(fillOpacity);

            if (Get("stroke-opacity") is { } strokeOpacity)
                style.StrokeOpacity = Opacity(strokeOpacity);

            if (Get("fill-rule") is { } fillRule)
                style.FillRule = fillRule == "evenodd" ? FillRule.EvenOdd : fillRule == "nonzero" ? FillRule.NonZero : style.FillRule;

            if (Get("clip-rule") is { } clipRule)
                style.ClipRule = clipRule == "evenodd" ? FillRule.EvenOdd : clipRule == "nonzero" ? FillRule.NonZero : style.ClipRule;

            if (Get("stroke-width") is { } strokeWidth && SvgLength.TryParse(strokeWidth, out var width) && width.Value >= 0)
                style.StrokeWidth = width.Resolve(viewport.Diagonal, style.FontSize);

            if (Get("stroke-linecap") is { } cap)
            {
                style.Cap = cap switch
                {
                    "round" => LineCap.Round,
                    "square" => LineCap.Square,
                    "butt" => LineCap.Butt,
                    _ => style.Cap,
                };
            }

            if (Get("stroke-linejoin") is { } join)
            {
                style.Join = join switch
                {
                    "round" => LineJoin.Round,
                    "bevel" => LineJoin.Bevel,
                    "miter" or "miter-clip" or "arcs" => LineJoin.Miter,
                    _ => style.Join,
                };
            }

            if (Get("stroke-miterlimit") is { } miter && SvgLength.TryParse(miter, out var miterLimit) && miterLimit.Unit == SvgLengthUnit.Number && miterLimit.Value >= 1)
                style.MiterLimit = miterLimit.Value;

            if (Get("stroke-dasharray") is { } dash)
            {
                if (dash == "none")
                {
                    style.Dash = null;
                }
                else if (SvgValues.ParseLengths(dash) is { Count: > 0 } lengths)
                {
                    var values = new float[lengths.Count];
                    var valid = true;
                    var sum = 0f;

                    for (var i = 0; i < values.Length; i++)
                    {
                        values[i] = lengths[i].Resolve(viewport.Diagonal, style.FontSize);
                        valid &= values[i] >= 0;
                        sum += values[i];
                    }

                    // negative values make the dash array invalid; all zero is a solid line (SVG 1.1 section 11.4)
                    style.Dash = valid && sum > 0 ? values : null;
                }
            }

            if (Get("stroke-dashoffset") is { } dashOffset && SvgLength.TryParse(dashOffset, out var offset))
                style.DashOffset = offset.Resolve(viewport.Diagonal, style.FontSize);

            if (Get("visibility") is { } visibility)
                style.Visible = visibility is not ("hidden" or "collapse");

            if (Get("font-family") is { } family)
                style.FontFamily = family;

            if (Get("font-weight") is { } weight)
                style.FontWeight = FontWeight(weight, parent.FontWeight);

            if (Get("font-style") is { } fontStyle)
                style.Italic = fontStyle is "italic" or "oblique" || fontStyle.StartsWith("oblique ", StringComparison.Ordinal);

            if (Get("text-anchor") is { } anchor)
            {
                style.Anchor = anchor switch
                {
                    "middle" => SvgTextAnchor.Middle,
                    "end" => SvgTextAnchor.End,
                    "start" => SvgTextAnchor.Start,
                    _ => style.Anchor,
                };
            }

            if ((Get("dominant-baseline") ?? Get("alignment-baseline")) is { } baseline)
            {
                style.Baseline = baseline switch
                {
                    "middle" => SvgBaseline.Middle,
                    "central" => SvgBaseline.Central,
                    "hanging" => SvgBaseline.Hanging,
                    "text-before-edge" or "text-top" or "before-edge" => SvgBaseline.TextTop,
                    "text-after-edge" or "text-bottom" or "after-edge" or "ideographic" => SvgBaseline.TextBottom,
                    _ => SvgBaseline.Alphabetic,
                };
            }

            if (Get("paint-order") is { } paintOrder)
            {
                var first = paintOrder.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                style.StrokeFirst = first.Length > 0 && first[0] == "stroke";
            }

            return style;
        }

        /// <summary>CSS Fonts 3 section 3.5: keywords (medium = 16 px), lengths, percentages and em of the parent's size.</summary>
        private static float FontSize(string text, float parent, SvgViewport viewport)
        {
            switch (text)
            {
                case "xx-small": return 9;
                case "x-small": return 10;
                case "small": return 13;
                case "medium": return 16;
                case "large": return 18;
                case "x-large": return 24;
                case "xx-large": return 32;
                case "xxx-large": return 48;
                case "larger": return parent * 1.2f;
                case "smaller": return parent / 1.2f;
            }

            if (!SvgLength.TryParse(text, out var length) || length.Value < 0)
                return parent;

            return length.Unit switch
            {
                SvgLengthUnit.Percent => length.Value / 100 * parent,
                _ => length.Resolve(viewport.Diagonal, parent),
            };
        }

        /// <summary>CSS Fonts 3 section 3.2: numbers 1–1000, normal (400), bold (700), bolder and lighter relative to the parent.</summary>
        private static int FontWeight(string text, int parent)
        {
            switch (text)
            {
                case "normal": return 400;
                case "bold": return 700;
                case "bolder": return parent < 350 ? 400 : parent < 550 ? 700 : 900;
                case "lighter": return parent < 550 ? 100 : parent < 750 ? 400 : 700;
            }

            return int.TryParse(text, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var value) && value is >= 1 and <= 1000
                ? value
                : parent;
        }

        #endregion
    }
}
