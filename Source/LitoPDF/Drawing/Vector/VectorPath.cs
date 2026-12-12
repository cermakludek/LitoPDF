using System;
using System.Collections.Generic;
using SkiaSharp;

namespace LitoPDF.Drawing.Vector
{
    /// <summary>The segments of a <see cref="VectorPath"/>.</summary>
    internal enum PathVerb : byte
    {
        /// <summary>Starts a new subpath at one point.</summary>
        Move,

        /// <summary>A straight line to one point.</summary>
        Line,

        /// <summary>A cubic Bézier curve through two control points to an end point (three points).</summary>
        Cubic,

        /// <summary>Closes the current subpath with a straight line to its start.</summary>
        Close,
    }

    /// <summary>
    /// A path of the vector drawing contract (docs/adr/0004-vector-drawing.md) in the canvas's current coordinate space
    /// (Y down, points): subpaths of straight lines and cubic Bézier curves. Quadratic curves and elliptical arcs are converted
    /// to cubic curves when they are added (a quadratic curve exactly, an arc in segments of at most 90°), so every canvas
    /// draws the same geometry: the own PDF writer writes the segments as they are (<c>m</c>, <c>l</c>, <c>c</c>, <c>h</c>),
    /// the Skia canvases build an <see cref="SKPath"/> of them.
    /// </summary>
    /// <remarks>
    /// A path is a plain managed value (no native resources): build it once and draw it as often as needed, also from several
    /// threads once it is no longer changed.
    /// </remarks>
    internal sealed class VectorPath
    {
        // Bézier factor of a quarter circle: 4/3 · tan(π/8)
        internal const double QuarterCircleKappa = 0.5522847498307936;

        private readonly List<PathVerb> _verbs = [];
        private readonly List<SKPoint> _points = [];

        private bool _hasCurrentPoint;
        private SKPoint _current;
        private SKPoint _subpathStart;

        /// <summary>The segments in order.</summary>
        public IReadOnlyList<PathVerb> Verbs => _verbs;

        /// <summary>The points of the segments in order: one per move and line, three per cubic curve, none per close.</summary>
        public IReadOnlyList<SKPoint> Points => _points;

        /// <summary>Whether the path has no segment that paints (it is empty or holds only moves).</summary>
        public bool IsEmpty
        {
            get
            {
                foreach (var verb in _verbs)
                {
                    if (verb is PathVerb.Line or PathVerb.Cubic or PathVerb.Close)
                        return false;
                }

                return true;
            }
        }

        /// <summary>The current point (end of the last segment), as an SVG path continues from it.</summary>
        public SKPoint CurrentPoint => _current;

        #region Segments

        public VectorPath MoveTo(float x, float y)
        {
            _verbs.Add(PathVerb.Move);
            _points.Add(new SKPoint(x, y));
            _current = _subpathStart = new SKPoint(x, y);
            _hasCurrentPoint = true;
            return this;
        }

        public VectorPath LineTo(float x, float y)
        {
            EnsureStarted();
            _verbs.Add(PathVerb.Line);
            _points.Add(new SKPoint(x, y));
            _current = new SKPoint(x, y);
            return this;
        }

        public VectorPath CubicTo(float x1, float y1, float x2, float y2, float x, float y)
        {
            EnsureStarted();
            _verbs.Add(PathVerb.Cubic);
            _points.Add(new SKPoint(x1, y1));
            _points.Add(new SKPoint(x2, y2));
            _points.Add(new SKPoint(x, y));
            _current = new SKPoint(x, y);
            return this;
        }

        /// <summary>A quadratic Bézier curve, added as the cubic curve of the same shape (degree elevation, exact).</summary>
        public VectorPath QuadTo(float x1, float y1, float x, float y)
        {
            EnsureStarted();
            var p0 = _current;

            return CubicTo(
                p0.X + 2f / 3f * (x1 - p0.X), p0.Y + 2f / 3f * (y1 - p0.Y),
                x + 2f / 3f * (x1 - x), y + 2f / 3f * (y1 - y),
                x, y);
        }

        /// <summary>
        /// An elliptical arc from the current point to (<paramref name="x"/>, <paramref name="y"/>) in the endpoint form of SVG
        /// (SVG 1.1 section 8.3.8 and the implementation notes F.6): radii, rotation of the ellipse's X axis in degrees, the
        /// large-arc and sweep flags. Out-of-range radii are corrected as SVG specifies (zero radius: a straight line; too small:
        /// scaled up). In the Y-down space a positive sweep turns clockwise on the page.
        /// </summary>
        public VectorPath ArcTo(float radiusX, float radiusY, float xAxisRotation, bool largeArc, bool sweep, float x, float y)
        {
            EnsureStarted();
            var p0 = _current;

            if (p0.X == x && p0.Y == y)
                return this;

            double rx = Math.Abs(radiusX), ry = Math.Abs(radiusY);

            if (rx == 0 || ry == 0)
                return LineTo(x, y);

            var (sinPhi, cosPhi) = Math.SinCos(xAxisRotation * Math.PI / 180);

            // F.6.5 step 1: the midpoint distance in the ellipse's own axes
            var dx2 = (p0.X - x) / 2.0;
            var dy2 = (p0.Y - y) / 2.0;
            var x1p = cosPhi * dx2 + sinPhi * dy2;
            var y1p = -sinPhi * dx2 + cosPhi * dy2;

            // F.6.6: radii too small for the endpoints are scaled up
            var lambda = x1p * x1p / (rx * rx) + y1p * y1p / (ry * ry);
            if (lambda > 1)
            {
                var scale = Math.Sqrt(lambda);
                rx *= scale;
                ry *= scale;
            }

            // step 2: the centre in the ellipse's axes
            var numerator = rx * rx * ry * ry - rx * rx * y1p * y1p - ry * ry * x1p * x1p;
            var denominator = rx * rx * y1p * y1p + ry * ry * x1p * x1p;
            var coefficient = denominator == 0 ? 0 : Math.Sqrt(Math.Max(0, numerator / denominator));
            if (largeArc == sweep)
                coefficient = -coefficient;

            var cxp = coefficient * rx * y1p / ry;
            var cyp = -coefficient * ry * x1p / rx;

            // step 3: the centre on the page
            var cx = cosPhi * cxp - sinPhi * cyp + (p0.X + x) / 2.0;
            var cy = sinPhi * cxp + cosPhi * cyp + (p0.Y + y) / 2.0;

            // step 4: start angle and sweep
            var theta1 = Angle(1, 0, (x1p - cxp) / rx, (y1p - cyp) / ry);
            var delta = Angle((x1p - cxp) / rx, (y1p - cyp) / ry, (-x1p - cxp) / rx, (-y1p - cyp) / ry);

            if (!sweep && delta > 0)
                delta -= 2 * Math.PI;
            else if (sweep && delta < 0)
                delta += 2 * Math.PI;

            AddArcSegments(cx, cy, rx, ry, sinPhi, cosPhi, theta1, delta, x, y);
            return this;
        }

        /// <summary>
        /// Adds the cubic curves of an elliptical arc of the centre form, in segments of at most 90° (the cubic approximation of
        /// a segment of angle θ uses control points at 4/3 · tan(θ/4) of the tangent; the error of a quarter circle is
        /// 0.027 % of its radius). The last point is the given end point exactly.
        /// </summary>
        private void AddArcSegments(double cx, double cy, double rx, double ry, double sinPhi, double cosPhi,
            double start, double delta, float endX, float endY)
        {
            var segments = Math.Max(1, (int)Math.Ceiling(Math.Abs(delta) / (Math.PI / 2) - 1e-9));
            var step = delta / segments;
            var k = 4.0 / 3.0 * Math.Tan(step / 4);

            var angle = start;
            for (var i = 0; i < segments; i++)
            {
                var (sin1, cos1) = Math.SinCos(angle);
                var (sin2, cos2) = Math.SinCos(angle + step);

                // points and derivatives on the unit circle, then mapped through the ellipse (radii, rotation, centre)
                var (c1x, c1y) = Map(cos1 - k * sin1, sin1 + k * cos1);
                var (c2x, c2y) = Map(cos2 + k * sin2, sin2 - k * cos2);
                var (ex, ey) = i == segments - 1 ? (endX, endY) : Map(cos2, sin2);

                CubicTo((float)c1x, (float)c1y, (float)c2x, (float)c2y, (float)ex, (float)ey);
                angle += step;
            }

            (double X, double Y) Map(double ux, double uy)
            {
                var px = ux * rx;
                var py = uy * ry;
                return (cosPhi * px - sinPhi * py + cx, sinPhi * px + cosPhi * py + cy);
            }
        }

        private static double Angle(double ux, double uy, double vx, double vy) =>
            Math.Atan2(ux * vy - uy * vx, ux * vx + uy * vy);

        public VectorPath Close()
        {
            if (!_hasCurrentPoint)
                return this;

            _verbs.Add(PathVerb.Close);
            _current = _subpathStart;
            return this;
        }

        private void EnsureStarted()
        {
            if (!_hasCurrentPoint)
                MoveTo(0, 0);
        }

        #endregion

        #region Shapes

        /// <summary>A closed rectangle, clockwise on the page from its top-left corner.</summary>
        public VectorPath AddRectangle(float x, float y, float width, float height) =>
            MoveTo(x, y).LineTo(x + width, y).LineTo(x + width, y + height).LineTo(x, y + height).Close();

        /// <summary>
        /// A closed rectangle with elliptical corners, clockwise from the end of the top-left corner. Radii that do not fit
        /// are reduced as CSS Backgrounds and Borders level 3 section 5.5 does: all radii by the same factor, so that the
        /// radii on every side sum to at most its length. Corners of zero radius are square; with all radii zero the path is
        /// the plain rectangle.
        /// </summary>
        public VectorPath AddRoundedRectangle(float x, float y, float width, float height, CornerRadii radii)
        {
            width = Math.Max(0, width);
            height = Math.Max(0, height);
            var r = radii.FitTo(width, height);

            if (r.IsZero)
                return AddRectangle(x, y, width, height);

            const float k = (float)QuarterCircleKappa;
            var right = x + width;
            var bottom = y + height;

            MoveTo(x + r.TopLeft.X, y);
            LineTo(right - r.TopRight.X, y);
            if (!r.TopRight.IsZero)
                CubicTo(right - r.TopRight.X * (1 - k), y, right, y + r.TopRight.Y * (1 - k), right, y + r.TopRight.Y);

            LineTo(right, bottom - r.BottomRight.Y);
            if (!r.BottomRight.IsZero)
                CubicTo(right, bottom - r.BottomRight.Y * (1 - k), right - r.BottomRight.X * (1 - k), bottom, right - r.BottomRight.X, bottom);

            LineTo(x + r.BottomLeft.X, bottom);
            if (!r.BottomLeft.IsZero)
                CubicTo(x + r.BottomLeft.X * (1 - k), bottom, x, bottom - r.BottomLeft.Y * (1 - k), x, bottom - r.BottomLeft.Y);

            LineTo(x, y + r.TopLeft.Y);
            if (!r.TopLeft.IsZero)
                CubicTo(x, y + r.TopLeft.Y * (1 - k), x + r.TopLeft.X * (1 - k), y, x + r.TopLeft.X, y);

            return Close();
        }

        /// <summary>A closed ellipse of four cubic curves, clockwise on the page from its rightmost point.</summary>
        public VectorPath AddEllipse(float centerX, float centerY, float radiusX, float radiusY)
        {
            const float k = (float)QuarterCircleKappa;
            var kx = radiusX * k;
            var ky = radiusY * k;

            return MoveTo(centerX + radiusX, centerY)
                .CubicTo(centerX + radiusX, centerY + ky, centerX + kx, centerY + radiusY, centerX, centerY + radiusY)
                .CubicTo(centerX - kx, centerY + radiusY, centerX - radiusX, centerY + ky, centerX - radiusX, centerY)
                .CubicTo(centerX - radiusX, centerY - ky, centerX - kx, centerY - radiusY, centerX, centerY - radiusY)
                .CubicTo(centerX + kx, centerY - radiusY, centerX + radiusX, centerY - ky, centerX + radiusX, centerY)
                .Close();
        }

        #endregion

        /// <summary>
        /// The bounding box of all points including control points (left, top, right, bottom): it contains the whole path,
        /// since a Bézier curve lies inside the hull of its control points. Empty path: all zero.
        /// </summary>
        public SKRect ControlBounds
        {
            get
            {
                if (_points.Count == 0)
                    return SKRect.Empty;

                float left = float.MaxValue, top = float.MaxValue, right = float.MinValue, bottom = float.MinValue;
                foreach (var point in _points)
                {
                    left = Math.Min(left, point.X);
                    top = Math.Min(top, point.Y);
                    right = Math.Max(right, point.X);
                    bottom = Math.Max(bottom, point.Y);
                }

                return new SKRect(left, top, right, bottom);
            }
        }

        /// <summary>The path as a Skia path with the given fill type (the caller disposes it).</summary>
        public SKPath ToSkPath(SKPathFillType fillType = SKPathFillType.Winding)
        {
            using var path = new SKPathBuilder { FillType = fillType };
            var index = 0;

            foreach (var verb in _verbs)
            {
                switch (verb)
                {
                    case PathVerb.Move:
                        path.MoveTo(_points[index++]);
                        break;
                    case PathVerb.Line:
                        path.LineTo(_points[index++]);
                        break;
                    case PathVerb.Cubic:
                        path.CubicTo(_points[index], _points[index + 1], _points[index + 2]);
                        index += 3;
                        break;
                    case PathVerb.Close:
                        path.Close();
                        break;
                }
            }

            return path.Detach();
        }
    }

    /// <summary>The radii of one elliptical corner (horizontal and vertical); zero is a square corner.</summary>
    internal readonly record struct CornerRadius(float X, float Y)
    {
        public CornerRadius(float radius) : this(radius, radius)
        {
        }

        public bool IsZero => X <= 0 || Y <= 0;
    }

    /// <summary>The corner radii of a rounded rectangle, clockwise from the top-left corner.</summary>
    internal readonly record struct CornerRadii(CornerRadius TopLeft, CornerRadius TopRight, CornerRadius BottomRight, CornerRadius BottomLeft)
    {
        public static CornerRadii Uniform(float radius) =>
            new(new CornerRadius(radius), new CornerRadius(radius), new CornerRadius(radius), new CornerRadius(radius));

        public bool IsZero => TopLeft.IsZero && TopRight.IsZero && BottomRight.IsZero && BottomLeft.IsZero;

        /// <summary>
        /// The radii of an edge moved outwards by the given distance per side (inwards when negative), as CSS Backgrounds and
        /// Borders level 3 derives the inner border edge (corner shaping) and the spread of a box shadow: a rounded corner grows by the distances of
        /// its two sides (horizontally by the left or right one, vertically by the top or bottom one), at least 0; a square
        /// corner stays square.
        /// </summary>
        public CornerRadii Grow(float top, float right, float bottom, float left)
        {
            static CornerRadius Corner(CornerRadius r, float horizontal, float vertical) =>
                r.IsZero ? default : new CornerRadius(Math.Max(0, r.X + horizontal), Math.Max(0, r.Y + vertical));

            return new CornerRadii(
                Corner(TopLeft, left, top),
                Corner(TopRight, right, top),
                Corner(BottomRight, right, bottom),
                Corner(BottomLeft, left, bottom));
        }

        /// <summary>
        /// The radii reduced to fit a box (CSS Backgrounds and Borders level 3 section 5.5 "Overlapping Curves"): negative radii
        /// become zero, a corner with one zero radius is square, and when the radii along a side sum to more than its length,
        /// all radii are scaled by the smallest such ratio.
        /// </summary>
        public CornerRadii FitTo(float width, float height)
        {
            static CornerRadius Clean(CornerRadius r) => r.IsZero ? default : r;

            var tl = Clean(TopLeft);
            var tr = Clean(TopRight);
            var br = Clean(BottomRight);
            var bl = Clean(BottomLeft);

            var factor = 1f;
            factor = Fit(factor, width, tl.X + tr.X);
            factor = Fit(factor, width, bl.X + br.X);
            factor = Fit(factor, height, tl.Y + bl.Y);
            factor = Fit(factor, height, tr.Y + br.Y);

            if (factor >= 1)
                return new CornerRadii(tl, tr, br, bl);

            static CornerRadius Scale(CornerRadius r, float f) => new(r.X * f, r.Y * f);
            return new CornerRadii(Scale(tl, factor), Scale(tr, factor), Scale(br, factor), Scale(bl, factor));

            static float Fit(float current, float length, float sum) => sum > length && sum > 0 ? Math.Min(current, length / sum) : current;
        }
    }
}
