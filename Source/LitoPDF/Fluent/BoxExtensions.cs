using System;
using System.Collections.Generic;
using LitoPDF.Elements;
using LitoPDF.Helpers;
using LitoPDF.Infrastructure;

namespace LitoPDF.Fluent
{
    /// <summary>
    /// The appearance of a box (docs/adr/0006-box-appearance.md): rounded corners, gradients, shadows, clipping of the content
    /// and group opacity. Box calls that follow each other directly (these, <c>Background</c> and the <c>Border…</c> calls)
    /// style one box in any order: <c>.Shadow(…).CornerRadius(8).Background(Colors.White).Border(1).Padding(10)</c>.
    /// All lengths are in points unless a <see cref="Unit"/> is given.
    /// </summary>
    public static class BoxExtensions
    {
        private static IContainer Box(this IContainer element, Action<StyledBox> handler)
        {
            var box = element as StyledBox ?? new StyledBox();
            handler(box);
            return element.Element(box);
        }

        #region Rounded corners

        /// <summary>
        /// Rounds every corner of the box with <paramref name="radius"/>: the background, the border, the shadow and, with
        /// <see cref="ClipContent"/>, the content follow the rounded shape. Radii that do not fit the box are reduced
        /// proportionally, as CSS does. The layout is unchanged: the content keeps its rectangle (add padding).
        /// </summary>
        public static IContainer CornerRadius(this IContainer element, float radius, Unit unit = Unit.Point)
        {
            var value = Validate(radius.ToPoints(unit), nameof(radius));
            return element.Box(x => x.RadiusTopLeft = x.RadiusTopRight = x.RadiusBottomRight = x.RadiusBottomLeft = value);
        }

        /// <summary>Rounds the corners with a radius each, clockwise from the top-left corner (see <see cref="CornerRadius(IContainer, float, Unit)"/>).</summary>
        public static IContainer CornerRadius(this IContainer element, float topLeft, float topRight, float bottomRight, float bottomLeft, Unit unit = Unit.Point)
        {
            var (tl, tr, br, bl) = (Validate(topLeft.ToPoints(unit), nameof(topLeft)), Validate(topRight.ToPoints(unit), nameof(topRight)),
                Validate(bottomRight.ToPoints(unit), nameof(bottomRight)), Validate(bottomLeft.ToPoints(unit), nameof(bottomLeft)));

            return element.Box(x =>
            {
                x.RadiusTopLeft = tl;
                x.RadiusTopRight = tr;
                x.RadiusBottomRight = br;
                x.RadiusBottomLeft = bl;
            });
        }

        public static IContainer CornerRadiusTopLeft(this IContainer element, float radius, Unit unit = Unit.Point)
        {
            var value = Validate(radius.ToPoints(unit), nameof(radius));
            return element.Box(x => x.RadiusTopLeft = value);
        }

        public static IContainer CornerRadiusTopRight(this IContainer element, float radius, Unit unit = Unit.Point)
        {
            var value = Validate(radius.ToPoints(unit), nameof(radius));
            return element.Box(x => x.RadiusTopRight = value);
        }

        public static IContainer CornerRadiusBottomRight(this IContainer element, float radius, Unit unit = Unit.Point)
        {
            var value = Validate(radius.ToPoints(unit), nameof(radius));
            return element.Box(x => x.RadiusBottomRight = value);
        }

        public static IContainer CornerRadiusBottomLeft(this IContainer element, float radius, Unit unit = Unit.Point)
        {
            var value = Validate(radius.ToPoints(unit), nameof(radius));
            return element.Box(x => x.RadiusBottomLeft = value);
        }

        #endregion

        #region Gradients

        /// <summary>
        /// Fills the box with a linear gradient: <paramref name="angle"/> in degrees, 0 = left to right, 90 = top to bottom,
        /// 180 = right to left (clockwise on the page). The colours (hex, alpha included) are spread evenly; the gradient line
        /// runs through the centre and is as long as the box in that direction, so the first and the last colour meet two
        /// opposite corners (CSS <c>linear-gradient</c>). Replaces the background of this box.
        /// </summary>
        public static IContainer BackgroundLinearGradient(this IContainer element, float angle, params string[] colors)
        {
            return element.BackgroundLinearGradient(angle, [.. BoxGradient.Even(ValidateColors(colors))]);
        }

        /// <summary>Fills the box with a linear gradient of explicit colour stops (see the overload with colours).</summary>
        public static IContainer BackgroundLinearGradient(this IContainer element, float angle, params ColorStop[] stops)
        {
            if (!float.IsFinite(angle))
                throw new ArgumentException("The angle of a gradient must be a finite number of degrees.", nameof(angle));

            var validated = ValidateStops(stops);
            return element.Box(x =>
            {
                x.BackgroundGradient = new BoxGradient(false, angle, 0.5f, 0.5f, validated);
                x.BackgroundColor = null;
            });
        }

        /// <summary>
        /// Fills the box with a radial gradient from its centre (the first colour) to its farthest corner (the last), the
        /// colours spread evenly (CSS <c>radial-gradient(circle farthest-corner)</c>). Replaces the background of this box.
        /// </summary>
        public static IContainer BackgroundRadialGradient(this IContainer element, params string[] colors)
        {
            return element.BackgroundRadialGradient(0.5f, 0.5f, [.. BoxGradient.Even(ValidateColors(colors))]);
        }

        /// <summary>Fills the box with a radial gradient of explicit colour stops from its centre to its farthest corner.</summary>
        public static IContainer BackgroundRadialGradient(this IContainer element, params ColorStop[] stops)
        {
            return element.BackgroundRadialGradient(0.5f, 0.5f, stops);
        }

        /// <summary>
        /// Fills the box with a radial gradient around a centre given relative to the box (<paramref name="centerX"/> 0 = left
        /// edge, 1 = right edge; <paramref name="centerY"/> 0 = top, 1 = bottom), to the farthest corner.
        /// </summary>
        public static IContainer BackgroundRadialGradient(this IContainer element, float centerX, float centerY, params ColorStop[] stops)
        {
            if (!float.IsFinite(centerX) || !float.IsFinite(centerY))
                throw new ArgumentException("The centre of a radial gradient must be finite.");

            var validated = ValidateStops(stops);
            return element.Box(x =>
            {
                x.BackgroundGradient = new BoxGradient(true, 0, centerX, centerY, validated);
                x.BackgroundColor = null;
            });
        }

        internal static IReadOnlyList<string> ValidateColors(string[] colors)
        {
            if (colors is not { Length: >= 1 })
                throw new ArgumentException("A gradient needs at least one colour.", nameof(colors));

            foreach (var color in colors)
                ColorValidator.Validate(color);

            return colors;
        }

        internal static IReadOnlyList<ColorStop> ValidateStops(ColorStop[] stops)
        {
            if (stops is not { Length: >= 1 })
                throw new ArgumentException("A gradient needs at least one colour stop.", nameof(stops));

            foreach (var stop in stops)
            {
                ColorValidator.Validate(stop.Color);

                if (!float.IsFinite(stop.Offset))
                    throw new ArgumentException("The offset of a colour stop must be a finite number from 0 to 1.", nameof(stops));
            }

            return [.. stops];
        }

        #endregion

        #region Shadow, clip, opacity

        /// <summary>
        /// Adds a shadow behind the box, as CSS <c>box-shadow</c> draws it: the outer edge of the box (with its border and
        /// rounded corners) grown by <paramref name="spread"/>, moved by the offset and blurred by <paramref name="blur"/> (the
        /// blur radius; the Gaussian's standard deviation is half of it). It is drawn only outside the box, so it does not
        /// darken a translucent background. Several calls add several shadows, the first on top. Shadows take no room in the
        /// layout and are decoration (artifacts) in a tagged PDF.
        /// </summary>
        /// <param name="element">The box.</param>
        /// <param name="color">The colour, usually translucent, e.g. <c>#40000000</c>.</param>
        /// <param name="offsetX">Horizontal offset in points (positive: to the right).</param>
        /// <param name="offsetY">Vertical offset in points (positive: down).</param>
        /// <param name="blur">Blur radius in points; 0 is a sharp shadow.</param>
        /// <param name="spread">How much the shadow is larger (or, negative, smaller) than the box, in points.</param>
        public static IContainer Shadow(this IContainer element, string color, float offsetX = 0, float offsetY = 0, float blur = 0, float spread = 0)
        {
            ColorValidator.Validate(color);

            if (!float.IsFinite(offsetX) || !float.IsFinite(offsetY) || !float.IsFinite(spread))
                throw new ArgumentException("The offset and spread of a shadow must be finite.");

            var blurRadius = Validate(blur, nameof(blur));
            return element.Box(x => (x.Shadows ??= []).Add(new BoxShadow(color, offsetX, offsetY, blurRadius, spread)));
        }

        /// <summary>
        /// Clips the content of the box to its inside: the inner edge of the border with its rounded corners (the box itself
        /// when it has no border), e.g. an image in a card with rounded corners. Content outside is cut off, not moved.
        /// </summary>
        public static IContainer ClipContent(this IContainer element)
        {
            return element.Box(x => x.ClipContent = true);
        }

        /// <summary>
        /// Draws the content with an <paramref name="opacity"/> from 0 (invisible) to 1 (opaque) as one layer: overlapping parts
        /// of the content do not show through each other, the whole content is blended with what lies under it (CSS
        /// <c>opacity</c>). The PDF gets a transparency group, which PDF/A-2 and PDF/A-3 allow; tagged content inside keeps its
        /// structure. Text stays text.
        /// </summary>
        public static IContainer Opacity(this IContainer element, float opacity)
        {
            if (float.IsNaN(opacity))
                throw new ArgumentException("The opacity must be a number from 0 to 1.", nameof(opacity));

            return element.Element(new Opacity { Value = Math.Clamp(opacity, 0, 1) });
        }

        #endregion

        private static float Validate(float value, string name)
        {
            if (!float.IsFinite(value) || value < 0)
                throw new ArgumentException("The value must be a finite, non-negative number of points.", name);

            return value;
        }
    }
}
