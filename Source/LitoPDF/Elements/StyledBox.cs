using System;
using System.Collections.Generic;
using LitoPDF.Drawing.Vector;
using LitoPDF.Helpers;
using LitoPDF.Infrastructure;
using SkiaSharp;

namespace LitoPDF.Elements
{
    /// <summary>Where a border lies relative to the edge of its box.</summary>
    internal enum BorderAlignment : byte
    {
        /// <summary>Centred on the edge: half the width inside, half outside (the behaviour of every border before 2026.12.4).</summary>
        Center,

        /// <summary>Inside the box: the outer edge of the border is the edge of the box.</summary>
        Inside,

        /// <summary>Outside the box: the inner edge of the border is the edge of the box.</summary>
        Outside,
    }

    /// <summary>The line of a border.</summary>
    internal enum BorderLineStyle : byte
    {
        Solid,
        Dashed,
        Dotted,
    }

    /// <summary>A gradient of a box's background or border, in the box's own terms (angle, relative centre, colour stops).</summary>
    /// <param name="Radial">A radial gradient (else linear).</param>
    /// <param name="Angle">Linear: the direction in degrees, 0 = left to right, 90 = top to bottom (clockwise on the page).</param>
    /// <param name="CenterX">Radial: the centre, 0 = left edge, 1 = right edge.</param>
    /// <param name="CenterY">Radial: the centre, 0 = top edge, 1 = bottom edge.</param>
    /// <param name="Stops">The colour stops, offsets from 0 to 1 along the gradient.</param>
    internal sealed record BoxGradient(bool Radial, float Angle, float CenterX, float CenterY, IReadOnlyList<ColorStop> Stops)
    {
        /// <summary>
        /// The gradient over a rectangle. Linear: the gradient line runs through the centre in the direction of the angle and is
        /// as long as the rectangle's extent in that direction (CSS <c>linear-gradient</c>), so its first and last colours meet
        /// two opposite corners. Radial: a circle from the centre to the farthest corner (CSS <c>farthest-corner</c>).
        /// </summary>
        public GradientPaint ToPaint(SKRect rect)
        {
            var stops = new GradientStop[Stops.Count];
            for (var i = 0; i < stops.Length; i++)
                stops[i] = new GradientStop(Stops[i].Offset, SKColor.Parse(Stops[i].Color));

            if (Radial)
            {
                var center = new SKPoint(rect.Left + CenterX * rect.Width, rect.Top + CenterY * rect.Height);
                var radius = 0f;
                foreach (var corner in (ReadOnlySpan<SKPoint>)[new(rect.Left, rect.Top), new(rect.Right, rect.Top), new(rect.Right, rect.Bottom), new(rect.Left, rect.Bottom)])
                    radius = Math.Max(radius, SKPoint.Distance(center, corner));

                return RadialGradientPaint.Circle(center, Math.Max(radius, 0.001f), stops);
            }

            var (sin, cos) = Math.SinCos(Angle * Math.PI / 180);
            var half = (float)(Math.Abs(rect.Width * cos) + Math.Abs(rect.Height * sin)) / 2;
            var direction = new SKPoint((float)cos * half, (float)sin * half);
            var middle = new SKPoint(rect.MidX, rect.MidY);

            return new LinearGradientPaint(middle - direction, middle + direction, stops);
        }

        /// <summary>Colours spread evenly from 0 to 1.</summary>
        public static IReadOnlyList<ColorStop> Even(IReadOnlyList<string> colors)
        {
            var stops = new ColorStop[colors.Count];
            for (var i = 0; i < stops.Length; i++)
                stops[i] = new ColorStop(colors.Count == 1 ? 0 : i / (float)(colors.Count - 1), colors[i]);
            return stops;
        }
    }

    /// <summary>A shadow of a box, as CSS <c>box-shadow</c> without <c>inset</c> (points, blur radius = 2 sigma).</summary>
    internal readonly record struct BoxShadow(string Color, float OffsetX, float OffsetY, float Blur, float Spread);

    /// <summary>
    /// The appearance of a box (docs/adr/0006-box-appearance.md): background (colour or gradient), border (widths and colours
    /// per side, alignment, solid, dashed or dotted, or a gradient), rounded corners, shadows and clipping of the content.
    /// It takes the space of its child and draws around it: shadows, background, the child, the border.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The fluent calls that style a box (<c>Background</c>, <c>Border…</c>, <c>CornerRadius…</c>, <c>Shadow</c>,
    /// <c>ClipContent</c>, the gradients) style the same element when they follow each other directly, in any order; a second
    /// <c>Background(color)</c> on a box that has a background draws another one inside it, as before.
    /// </para>
    /// <para>
    /// A box that uses none of the appearance features added in 2026.12.4 (only a solid background, centred solid borders of
    /// one colour, square corners) draws exactly as the separate <c>Background</c> and <c>Border</c> elements did, so existing
    /// documents keep their bytes.
    /// </para>
    /// </remarks>
    internal class StyledBox : ContainerElement
    {
        public string? BackgroundColor { get; set; }
        public BoxGradient? BackgroundGradient { get; set; }

        public float Top { get; set; }
        public float Right { get; set; }
        public float Bottom { get; set; }
        public float Left { get; set; }

        public string BorderColor { get; set; } = Colors.Black;
        public string? BorderTopColor { get; set; }
        public string? BorderRightColor { get; set; }
        public string? BorderBottomColor { get; set; }
        public string? BorderLeftColor { get; set; }
        public BoxGradient? BorderGradient { get; set; }
        public BorderAlignment BorderAlignment { get; set; }
        public BorderLineStyle BorderStyle { get; set; }

        public float RadiusTopLeft { get; set; }
        public float RadiusTopRight { get; set; }
        public float RadiusBottomRight { get; set; }
        public float RadiusBottomLeft { get; set; }

        public List<BoxShadow>? Shadows { get; set; }
        public bool ClipContent { get; set; }

        private bool HasBorder => Top > 0 || Right > 0 || Bottom > 0 || Left > 0;

        private bool HasRadius => RadiusTopLeft > 0 || RadiusTopRight > 0 || RadiusBottomRight > 0 || RadiusBottomLeft > 0;

        private bool HasSideColors => BorderTopColor != null || BorderRightColor != null || BorderBottomColor != null || BorderLeftColor != null;

        /// <summary>Whether the box draws as the former <c>Background</c> and <c>Border</c> elements did.</summary>
        private bool IsPlain =>
            !HasRadius && Shadows is not { Count: > 0 } && BackgroundGradient == null && BorderGradient == null &&
            BorderAlignment == BorderAlignment.Center && BorderStyle == BorderLineStyle.Solid && !HasSideColors && !ClipContent;

        /// <summary>The former <c>Border</c> element drew its four bars even without widths; a plain background did not.</summary>
        private protected virtual bool AlwaysDrawsPlainBorder => false;

        internal override void Draw(Size availableSpace)
        {
            if (IsPlain)
            {
                DrawPlain(availableSpace);
                return;
            }

            var box = new SKRect(0, 0, availableSpace.Width, availableSpace.Height);
            var geometry = new BorderGeometry(this, box);

            if (Shadows is { Count: > 0 })
                DrawShadows(geometry);

            DrawBackground(geometry);

            if (ClipContent)
            {
                Canvas.Save();
                Canvas.ClipPath(geometry.InnerPath(), FillRule.NonZero);
                base.Draw(availableSpace);
                Canvas.Restore();
            }
            else
            {
                base.Draw(availableSpace);
            }

            if (HasBorder)
                DrawBorder(geometry);
        }

        #region Plain box (the former Background and Border elements)

        private void DrawPlain(Size availableSpace)
        {
            if (BackgroundColor != null)
                Canvas.DrawRectangle(Position.Zero, availableSpace, BackgroundColor);

            base.Draw(availableSpace);

            if (HasBorder || AlwaysDrawsPlainBorder)
                DrawPlainBorder(availableSpace);
        }

        private void DrawPlainBorder(Size availableSpace)
        {
            var color = BorderColor;

            // the same width on every side: one rectangle stroked along the edge of the space, the line centred on it,
            // covers exactly what the four bars below cover (outer edge half the width outside the space), and viewers
            // draw a stroked outline as one line instead of four abutting filled bars
            if (Top > 0 && Top == Right && Top == Bottom && Top == Left &&
                availableSpace.Width >= Size.Epsilon && availableSpace.Height >= Size.Epsilon)
            {
                Canvas.DrawStrokedRectangle(new Position(0, 0), availableSpace, Top, color);
                return;
            }

            Canvas.DrawRectangle(
                new Position(-Left/2, -Top/2),
                new Size(availableSpace.Width + Left/2 + Right/2, Top),
                color);

            Canvas.DrawRectangle(
                new Position(-Left/2, -Top/2),
                new Size(Left, availableSpace.Height + Top/2 + Bottom/2),
                color);

            Canvas.DrawRectangle(
                new Position(-Left/2, availableSpace.Height-Bottom/2),
                new Size(availableSpace.Width + Left/2 + Right/2, Bottom),
                color);

            Canvas.DrawRectangle(
                new Position(availableSpace.Width-Right/2, -Top/2),
                new Size(Right, availableSpace.Height + Top/2 + Bottom/2),
                color);
        }

        #endregion

        #region Shadows

        /// <summary>
        /// Shadows as CSS draws them outside the box: the outer edge of the box (with its border) grown by the spread and moved
        /// by the offset, blurred, and never inside the box itself (cut out by an even-odd clip), so a translucent background
        /// does not show a shadow beneath it. The first shadow is on top.
        /// </summary>
        private void DrawShadows(BorderGeometry geometry)
        {
            var outer = geometry.OuterPath();
            var outerRect = geometry.Outer;

            for (var i = Shadows!.Count - 1; i >= 0; i--)
            {
                var shadow = Shadows[i];
                var color = SKColor.Parse(shadow.Color);
                if (color.Alpha == 0)
                    continue;

                var spread = shadow.Spread;
                var rect = new SKRect(outerRect.Left - spread, outerRect.Top - spread, outerRect.Right + spread, outerRect.Bottom + spread);
                rect.Offset(shadow.OffsetX, shadow.OffsetY);

                if (rect.Width <= 0 || rect.Height <= 0)
                    continue;

                var shape = new VectorPath().AddRoundedRectangle(rect.Left, rect.Top, rect.Width, rect.Height, geometry.OuterRadii.Grow(spread, spread, spread, spread));

                // the area the shadow may reach, minus the box
                var reach = Math.Max(0, shadow.Blur) / 2 * BlurredFill.Extent + 1;
                var area = SKRect.Union(rect, outerRect);
                area.Inflate(reach, reach);
                var clip = new VectorPath().AddRectangle(area.Left, area.Top, area.Width, area.Height);
                AppendPath(clip, outer);

                Canvas.Save();
                Canvas.ClipPath(clip, FillRule.EvenOdd);
                Canvas.FillBlurredPath(shape, color, Math.Max(0, shadow.Blur) / 2);
                Canvas.Restore();
            }
        }

        private static void AppendPath(VectorPath target, VectorPath source)
        {
            var points = source.Points;
            var index = 0;

            foreach (var verb in source.Verbs)
            {
                switch (verb)
                {
                    case PathVerb.Move:
                        target.MoveTo(points[index].X, points[index].Y);
                        index++;
                        break;
                    case PathVerb.Line:
                        target.LineTo(points[index].X, points[index].Y);
                        index++;
                        break;
                    case PathVerb.Cubic:
                        target.CubicTo(points[index].X, points[index].Y, points[index + 1].X, points[index + 1].Y, points[index + 2].X, points[index + 2].Y);
                        index += 3;
                        break;
                    case PathVerb.Close:
                        target.Close();
                        break;
                }
            }
        }

        #endregion

        #region Background

        private void DrawBackground(BorderGeometry geometry)
        {
            var box = geometry.Box;

            if (BackgroundGradient != null)
            {
                Canvas.FillPath(geometry.BoxPath(), BackgroundGradient.ToPaint(box), FillRule.NonZero);
                return;
            }

            if (BackgroundColor == null)
                return;

            // square corners: the rectangle of the plain background (the same output as before)
            if (!HasRadius)
            {
                Canvas.DrawRectangle(Position.Zero, new Size(box.Width, box.Height), BackgroundColor);
                return;
            }

            Canvas.FillPath(geometry.BoxPath(), new SolidPaint(SKColor.Parse(BackgroundColor)), FillRule.NonZero);
        }

        #endregion

        #region Border

        private void DrawBorder(BorderGeometry geometry)
        {
            var uniformWidth = Top == Right && Top == Bottom && Top == Left;
            var style = uniformWidth ? BorderStyle : BorderLineStyle.Solid;

            if (BorderGradient != null)
            {
                DrawBorderPart(geometry, style, BorderGradient.ToPaint(geometry.Outer), clip: null);
                return;
            }

            var top = BorderTopColor ?? BorderColor;
            var right = BorderRightColor ?? BorderColor;
            var bottom = BorderBottomColor ?? BorderColor;
            var left = BorderLeftColor ?? BorderColor;

            if (top == right && top == bottom && top == left)
            {
                DrawBorderPart(geometry, style, new SolidPaint(SKColor.Parse(top)), clip: null);
                return;
            }

            // a colour per side: each side's part of the border, cut along the lines from the outer to the inner corners (CSS)
            DrawSide(Top, top, 0);
            DrawSide(Right, right, 1);
            DrawSide(Bottom, bottom, 2);
            DrawSide(Left, left, 3);

            void DrawSide(float width, string color, int side)
            {
                if (width > 0)
                    DrawBorderPart(geometry, style, new SolidPaint(SKColor.Parse(color)), geometry.SideWedge(side));
            }
        }

        private void DrawBorderPart(BorderGeometry geometry, BorderLineStyle style, VectorPaint paint, VectorPath? clip)
        {
            if (clip != null)
            {
                Canvas.Save();
                Canvas.ClipPath(clip, FillRule.NonZero);
            }

            if (style == BorderLineStyle.Solid)
            {
                // the ring between the outer and the inner edge
                var ring = geometry.OuterPath();
                AppendPath(ring, geometry.InnerPath());
                Canvas.FillPath(ring, paint, FillRule.EvenOdd);
            }
            else
            {
                // dashes and dots along the middle line of the border, all sides of the same width
                var width = Top;
                var stroke = style == BorderLineStyle.Dashed
                    ? new StrokeStyle(width) { Dash = [3 * width, 2 * width] }
                    : new StrokeStyle(width) { Cap = LineCap.Round, Join = LineJoin.Round, Dash = [0, 2 * width] };

                Canvas.StrokePath(geometry.MiddlePath(), paint, stroke);
            }

            if (clip != null)
                Canvas.Restore();
        }

        #endregion

        public override string ToString()
        {
            return $"Box: Background({BackgroundColor}) Border: Top({Top}) Right({Right}) Bottom({Bottom}) Left({Left}) Color({BorderColor})";
        }
    }

    /// <summary>
    /// The edges of a box with its border: the outer and inner edge of the border band (by the alignment and the widths of the
    /// sides) and their corner radii. A corner of radius r on the box edge has the radius r + d on an edge d further out and
    /// max(0, r − d) on an edge d further in (separately in x and y, so different side widths give elliptical corners, as CSS
    /// draws them); a square corner stays square.
    /// </summary>
    internal readonly struct BorderGeometry
    {
        public BorderGeometry(StyledBox box, SKRect rect)
        {
            Box = rect;

            // how much of each side's width lies outside the box edge
            var outward = box.BorderAlignment switch
            {
                BorderAlignment.Inside => 0f,
                BorderAlignment.Outside => 1f,
                _ => 0.5f
            };

            var (top, right, bottom, left) = (Math.Max(0, box.Top), Math.Max(0, box.Right), Math.Max(0, box.Bottom), Math.Max(0, box.Left));
            Widths = (top, right, bottom, left);
            Outward = outward;

            Outer = new SKRect(rect.Left - outward * left, rect.Top - outward * top, rect.Right + outward * right, rect.Bottom + outward * bottom);
            Inner = new SKRect(rect.Left + (1 - outward) * left, rect.Top + (1 - outward) * top, rect.Right - (1 - outward) * right, rect.Bottom - (1 - outward) * bottom);

            Radii = new CornerRadii(
                new CornerRadius(Math.Max(0, box.RadiusTopLeft)), new CornerRadius(Math.Max(0, box.RadiusTopRight)),
                new CornerRadius(Math.Max(0, box.RadiusBottomRight)), new CornerRadius(Math.Max(0, box.RadiusBottomLeft)));

            OuterRadii = Radii.Grow(outward * top, outward * right, outward * bottom, outward * left);
            InnerRadii = Radii.Grow(-(1 - outward) * top, -(1 - outward) * right, -(1 - outward) * bottom, -(1 - outward) * left);
        }

        public SKRect Box { get; }
        public SKRect Outer { get; }
        public SKRect Inner { get; }
        public CornerRadii Radii { get; }
        public CornerRadii OuterRadii { get; }
        public CornerRadii InnerRadii { get; }
        public (float Top, float Right, float Bottom, float Left) Widths { get; }
        public float Outward { get; }

        public VectorPath BoxPath() => new VectorPath().AddRoundedRectangle(Box.Left, Box.Top, Box.Width, Box.Height, Radii);

        public VectorPath OuterPath() => new VectorPath().AddRoundedRectangle(Outer.Left, Outer.Top, Outer.Width, Outer.Height, OuterRadii);

        public VectorPath InnerPath() => new VectorPath().AddRoundedRectangle(Inner.Left, Inner.Top, Math.Max(0, Inner.Width), Math.Max(0, Inner.Height), InnerRadii);

        /// <summary>The middle line of a border of one width on every side, for dashed and dotted borders.</summary>
        public VectorPath MiddlePath()
        {
            var width = Widths.Top;
            var shift = (Outward - 0.5f) * width;
            var middle = new SKRect(Box.Left - shift, Box.Top - shift, Box.Right + shift, Box.Bottom + shift);
            return new VectorPath().AddRoundedRectangle(middle.Left, middle.Top, Math.Max(0, middle.Width), Math.Max(0, middle.Height), Radii.Grow(shift, shift, shift, shift));
        }

        /// <summary>
        /// The part of the plane that belongs to one side (0 top, 1 right, 2 bottom, 3 left): the quadrilateral between the
        /// outer corners of the side and points on the lines from each outer corner through the inner corner, far enough to
        /// hold the whole corner (also a rounded one) but not past the centre of the box.
        /// </summary>
        public VectorPath SideWedge(int side)
        {
            var corners = new[]
            {
                (Outer: new SKPoint(Outer.Left, Outer.Top), Inner: new SKPoint(Inner.Left, Inner.Top)),
                (Outer: new SKPoint(Outer.Right, Outer.Top), Inner: new SKPoint(Inner.Right, Inner.Top)),
                (Outer: new SKPoint(Outer.Right, Outer.Bottom), Inner: new SKPoint(Inner.Right, Inner.Bottom)),
                (Outer: new SKPoint(Outer.Left, Outer.Bottom), Inner: new SKPoint(Inner.Left, Inner.Bottom)),
            };

            var reach = Math.Max(Math.Max(Math.Max(OuterRadii.TopLeft.X, OuterRadii.TopLeft.Y), Math.Max(OuterRadii.TopRight.X, OuterRadii.TopRight.Y)),
                Math.Max(Math.Max(OuterRadii.BottomRight.X, OuterRadii.BottomRight.Y), Math.Max(OuterRadii.BottomLeft.X, OuterRadii.BottomLeft.Y)));
            reach = Math.Max(reach, Math.Max(Math.Max(Widths.Top, Widths.Bottom), Math.Max(Widths.Left, Widths.Right))) + 1;

            var center = new SKPoint(Outer.MidX, Outer.MidY);
            var a = corners[side];
            var b = corners[(side + 1) % 4];

            return new VectorPath()
                .MoveTo(a.Outer.X, a.Outer.Y)
                .LineTo(b.Outer.X, b.Outer.Y)
                .LineTo(Far(b).X, Far(b).Y)
                .LineTo(Far(a).X, Far(a).Y)
                .Close();

            SKPoint Far((SKPoint Outer, SKPoint Inner) corner)
            {
                var direction = corner.Inner - corner.Outer;
                if (direction.X == 0 && direction.Y == 0)
                    direction = center - corner.Outer;

                // as far along the line as the corner reaches in either direction, but not past the centre
                var length = Math.Max(Math.Abs(direction.X), Math.Abs(direction.Y));
                if (length <= 0)
                    return corner.Outer;

                var point = corner.Outer + new SKPoint(direction.X / length * reach, direction.Y / length * reach);
                var x = corner.Outer.X <= center.X ? Math.Min(point.X, center.X) : Math.Max(point.X, center.X);
                var y = corner.Outer.Y <= center.Y ? Math.Min(point.Y, center.Y) : Math.Max(point.Y, center.Y);
                return new SKPoint(x, y);
            }
        }
    }

    /// <summary>The former <c>Background</c> element: a box with a background colour (black unless set).</summary>
    internal sealed class Background : StyledBox
    {
        public Background()
        {
            BackgroundColor = Colors.Black;
        }

        public string Color
        {
            get => BackgroundColor ?? Colors.Black;
            set => BackgroundColor = value;
        }
    }

    /// <summary>The former <c>Border</c> element: a box with a border.</summary>
    internal sealed class Border : StyledBox
    {
        public string Color
        {
            get => BorderColor;
            set => BorderColor = value;
        }

        private protected override bool AlwaysDrawsPlainBorder => true;

        public override string ToString()
        {
            return $"Border: Top({Top}) Right({Right}) Bottom({Bottom}) Left({Left}) Color({Color})";
        }
    }
}
