using System;
using System.IO;
using LitoPDF.Elements;
using LitoPDF.Infrastructure;

namespace LitoPDF.Fluent
{
    /// <summary>
    /// SVG images drawn as vector graphics: paths, gradients, clips and text stay vectors and text in the PDF (see
    /// <see cref="SvgImage"/> for the supported features and docs/adr/0005-svg.md for the details).
    /// </summary>
    public static class SvgExtensions
    {
        /// <summary>
        /// Draws SVG markup. The markup is parsed on every call: for an image used more than once (a logo in every document)
        /// parse it once with <see cref="SvgImage.FromText"/> and use <see cref="Svg(IContainer, SvgImage, ImageScaling)"/>.
        /// </summary>
        /// <param name="parent">The container the drawing fills.</param>
        /// <param name="svgMarkup">The SVG document as text (not a file path: use <see cref="SvgImage.FromFile"/>).</param>
        /// <param name="scaling">As for raster images: the width of the space (default), its height, the largest size that fits
        /// (all three keep the SVG's aspect ratio), or <see cref="ImageScaling.Resize"/>, the whole space, where the root's
        /// <c>preserveAspectRatio</c> places the drawing.</param>
        public static void Svg(this IContainer parent, string svgMarkup, ImageScaling scaling = ImageScaling.FitWidth)
        {
            parent.Svg(SvgImage.FromText(svgMarkup), scaling);
        }

        /// <summary>Draws an SVG document read from a stream (left open).</summary>
        public static void Svg(this IContainer parent, Stream svgStream, ImageScaling scaling = ImageScaling.FitWidth)
        {
            parent.Svg(SvgImage.FromStream(svgStream), scaling);
        }

        /// <summary>Draws a parsed SVG image; the instance may be shared by any number of documents and threads.</summary>
        public static void Svg(this IContainer parent, SvgImage svgImage, ImageScaling scaling = ImageScaling.FitWidth)
        {
            ArgumentNullException.ThrowIfNull(svgImage);

            if (scaling != ImageScaling.Resize)
            {
                var option = scaling switch
                {
                    ImageScaling.FitWidth => AspectRatioOption.FitWidth,
                    ImageScaling.FitHeight => AspectRatioOption.FitHeight,
                    ImageScaling.FitArea => AspectRatioOption.FitArea,
                    _ => throw new ArgumentOutOfRangeException(nameof(scaling)),
                };

                parent = parent.AspectRatio(svgImage.Width / svgImage.Height, option);
            }

            parent.Element(new SvgDrawing { Image = svgImage });
        }
    }
}
