using System;
using LitoPDF.Infrastructure;

namespace LitoPDF.Helpers
{
    public class PageSize
    {
        public readonly float Width;
        public readonly float Height;
        
        public PageSize(float width, float height, Unit unit = Unit.Point)
        {
            Width = width.ToPoints(unit);
            Height = height.ToPoints(unit);
        }

        public static implicit operator Size(PageSize pageSize) => new Size(pageSize.Width, pageSize.Height);
    }

    /// <summary>
    /// Standard paper sizes in points (1/72 inch), portrait unless stated. The ISO sizes are defined in millimetres
    /// (ISO 216 A and B series, ISO 269 envelopes C4 and DL) and converted exactly, e.g. A4 = 210 × 297 mm =
    /// 595.28 × 841.89 pt; the North American sizes are whole inches or fractions (ANSI/ASME Y14.1 architectural
    /// sizes, US #10 envelope).
    /// </summary>
    public struct PageSizes
    {
        public const int PointsPerInch = 72;

        public static PageSize A0 => new PageSize(841, 1189, Unit.Millimetre);
        public static PageSize A1 => new PageSize(594, 841, Unit.Millimetre);
        public static PageSize A2 => new PageSize(420, 594, Unit.Millimetre);
        public static PageSize A3 => new PageSize(297, 420, Unit.Millimetre);
        public static PageSize A4 => new PageSize(210, 297, Unit.Millimetre);
        public static PageSize A5 => new PageSize(148, 210, Unit.Millimetre);
        public static PageSize A6 => new PageSize(105, 148, Unit.Millimetre);
        public static PageSize A7 => new PageSize(74, 105, Unit.Millimetre);
        public static PageSize A8 => new PageSize(52, 74, Unit.Millimetre);
        public static PageSize A9 => new PageSize(37, 52, Unit.Millimetre);
        public static PageSize A10 => new PageSize(26, 37, Unit.Millimetre);

        public static PageSize B0 => new PageSize(1000, 1414, Unit.Millimetre);
        public static PageSize B1 => new PageSize(707, 1000, Unit.Millimetre);
        public static PageSize B2 => new PageSize(500, 707, Unit.Millimetre);
        public static PageSize B3 => new PageSize(353, 500, Unit.Millimetre);
        public static PageSize B4 => new PageSize(250, 353, Unit.Millimetre);
        public static PageSize B5 => new PageSize(176, 250, Unit.Millimetre);
        public static PageSize B6 => new PageSize(125, 176, Unit.Millimetre);
        public static PageSize B7 => new PageSize(88, 125, Unit.Millimetre);
        public static PageSize B8 => new PageSize(62, 88, Unit.Millimetre);
        public static PageSize B9 => new PageSize(44, 62, Unit.Millimetre);
        public static PageSize B10 => new PageSize(31, 44, Unit.Millimetre);

        /// <summary>US #10 envelope, 9.5 × 4.125 in, landscape (as it has always been here).</summary>
        public static PageSize Env10 => new PageSize(9.5f, 4.125f, Unit.Inch);
        public static PageSize EnvC4 => new PageSize(229, 324, Unit.Millimetre);
        public static PageSize EnvDL => new PageSize(110, 220, Unit.Millimetre);

        public static PageSize Executive => new PageSize(7.25f, 10.5f, Unit.Inch);
        public static PageSize Legal => new PageSize(8.5f, 14, Unit.Inch);
        public static PageSize Letter => new PageSize(8.5f, 11, Unit.Inch);

        public static PageSize ARCH_A => new PageSize(9, 12, Unit.Inch);
        public static PageSize ARCH_B => new PageSize(12, 18, Unit.Inch);
        public static PageSize ARCH_C => new PageSize(18, 24, Unit.Inch);
        public static PageSize ARCH_D => new PageSize(24, 36, Unit.Inch);
        public static PageSize ARCH_E => new PageSize(36, 48, Unit.Inch);
        public static PageSize ARCH_E1 => new PageSize(30, 42, Unit.Inch);
        public static PageSize ARCH_E2 => new PageSize(26, 38, Unit.Inch);
        public static PageSize ARCH_E3 => new PageSize(27, 39, Unit.Inch);
    }

    public static class PageSizeExtensions
    {
        public static PageSize Portrait(this PageSize size)
        {
            return new PageSize(Math.Min(size.Width, size.Height), Math.Max(size.Width, size.Height));
        }

        public static PageSize Landscape(this PageSize size)
        {
            return new PageSize(Math.Max(size.Width, size.Height), Math.Min(size.Width, size.Height));
        }
    }
}
