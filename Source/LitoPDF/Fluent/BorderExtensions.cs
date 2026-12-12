using System;
using LitoPDF.Elements;
using LitoPDF.Helpers;
using LitoPDF.Infrastructure;

namespace LitoPDF.Fluent
{
    public static class BorderExtensions
    {
        // a border styles the box it follows directly (background, corner radius …), or starts a box of its own
        private static IContainer Border(this IContainer element, Action<StyledBox> handler)
        {
            var border = element as StyledBox ?? new Border();
            handler(border);

            return element.Element(border);
        }
        
        public static IContainer Border(this IContainer element, float value, Unit unit = Unit.Point)
        {
            return element
                .BorderHorizontal(value, unit)
                .BorderVertical(value, unit);
        }
        
        public static IContainer BorderVertical(this IContainer element, float value, Unit unit = Unit.Point)
        {
            return element
                .BorderLeft(value, unit)
                .BorderRight(value, unit);
        }
        
        public static IContainer BorderHorizontal(this IContainer element, float value, Unit unit = Unit.Point)
        {
            return element
                .BorderTop(value, unit)
                .BorderBottom(value, unit);
        }
        
        public static IContainer BorderLeft(this IContainer element, float value, Unit unit = Unit.Point)
        {
            return element.Border(x => x.Left = value.ToPoints(unit));
        }
        
        public static IContainer BorderRight(this IContainer element, float value, Unit unit = Unit.Point)
        {
            return element.Border(x => x.Right = value.ToPoints(unit));
        }
        
        public static IContainer BorderTop(this IContainer element, float value, Unit unit = Unit.Point)
        {
            return element.Border(x => x.Top = value.ToPoints(unit));
        }
        
        public static IContainer BorderBottom(this IContainer element, float value, Unit unit = Unit.Point)
        {
            return element.Border(x => x.Bottom = value.ToPoints(unit));
        }
        
        public static IContainer BorderColor(this IContainer element, string color)
        {
            ColorValidator.Validate(color);
            return element.Border(x =>
            {
                x.BorderColor = color;
                x.BorderTopColor = x.BorderRightColor = x.BorderBottomColor = x.BorderLeftColor = null;
                x.BorderGradient = null;
            });
        }

        /// <summary>The colour of the top side of the border, over <see cref="BorderColor"/>. Sides of different colours meet along the lines from the outer to the inner corners.</summary>
        public static IContainer BorderTopColor(this IContainer element, string color)
        {
            ColorValidator.Validate(color);
            return element.Border(x => x.BorderTopColor = color);
        }

        /// <summary>The colour of the right side of the border, over <see cref="BorderColor"/>.</summary>
        public static IContainer BorderRightColor(this IContainer element, string color)
        {
            ColorValidator.Validate(color);
            return element.Border(x => x.BorderRightColor = color);
        }

        /// <summary>The colour of the bottom side of the border, over <see cref="BorderColor"/>.</summary>
        public static IContainer BorderBottomColor(this IContainer element, string color)
        {
            ColorValidator.Validate(color);
            return element.Border(x => x.BorderBottomColor = color);
        }

        /// <summary>The colour of the left side of the border, over <see cref="BorderColor"/>.</summary>
        public static IContainer BorderLeftColor(this IContainer element, string color)
        {
            ColorValidator.Validate(color);
            return element.Border(x => x.BorderLeftColor = color);
        }

        /// <summary>
        /// The border lies inside the box: its outer edge is the edge of the space, so the border takes no room outside and
        /// does not overlap neighbouring content. The content is not moved; add padding to keep it off the border.
        /// </summary>
        public static IContainer BorderAlignmentInside(this IContainer element)
        {
            return element.Border(x => x.BorderAlignment = BorderAlignment.Inside);
        }

        /// <summary>The border is centred on the edge of the box, half inside and half outside. The default.</summary>
        public static IContainer BorderAlignmentCenter(this IContainer element)
        {
            return element.Border(x => x.BorderAlignment = BorderAlignment.Center);
        }

        /// <summary>The border lies outside the box: its inner edge is the edge of the space.</summary>
        public static IContainer BorderAlignmentOutside(this IContainer element)
        {
            return element.Border(x => x.BorderAlignment = BorderAlignment.Outside);
        }

        /// <summary>
        /// Draws the border as dashes (three widths long, two widths apart) along its middle line. Needs the same width on every
        /// side; a border of different widths stays solid.
        /// </summary>
        public static IContainer BorderDashed(this IContainer element)
        {
            return element.Border(x => x.BorderStyle = BorderLineStyle.Dashed);
        }

        /// <summary>
        /// Draws the border as round dots (one width across, two widths apart) along its middle line. Needs the same width on
        /// every side; a border of different widths stays solid.
        /// </summary>
        public static IContainer BorderDotted(this IContainer element)
        {
            return element.Border(x => x.BorderStyle = BorderLineStyle.Dotted);
        }

        /// <summary>
        /// Paints the border with a linear gradient over the box (with its border): <paramref name="angle"/> in degrees,
        /// 0 = left to right, 90 = top to bottom; the colours are spread evenly, the first and the last meet opposite corners.
        /// Replaces the border colours.
        /// </summary>
        public static IContainer BorderLinearGradient(this IContainer element, float angle, params string[] colors)
        {
            return element.BorderLinearGradient(angle, [.. BoxGradient.Even(BoxExtensions.ValidateColors(colors))]);
        }

        /// <summary>Paints the border with a linear gradient of explicit colour stops (see the overload with colours).</summary>
        public static IContainer BorderLinearGradient(this IContainer element, float angle, params ColorStop[] stops)
        {
            if (!float.IsFinite(angle))
                throw new ArgumentException("The angle of a gradient must be a finite number of degrees.", nameof(angle));

            var validated = BoxExtensions.ValidateStops(stops);
            return element.Border(x => x.BorderGradient = new BoxGradient(false, angle, 0.5f, 0.5f, validated));
        }
    }
}
