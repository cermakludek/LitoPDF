using System;
using LitoPDF.Helpers;
using LitoPDF.Infrastructure;

namespace LitoPDF
{
    /// <summary>
    /// Process-wide defaults. Each generation reads them once when it starts; a document overrides any of them with
    /// <see cref="Drawing.DocumentSettings"/>, so prefer that over changing these while documents are generated.
    /// </summary>
    public static class Settings
    {
        /// <summary>
        /// This value represents the maximum number of pages that the library produces.
        /// This is useful when layout constraints are too strong, e.g. one element does not fit in another.
        /// In such cases, the library would produce document of infinite length, consuming all available resources.
        /// To break the algorithm and save the environment, the library breaks the rendering process after reaching specified length of document.
        /// If your content requires generating longer documents, please assign the most reasonable value.
        /// </summary>
        public static int DocumentLayoutExceptionThreshold { get; set; } = 250;
        
        /// <summary>
        /// This flag generates additional document elements to cache layout calculation results.
        /// In the vast majority of cases, this significantly improves performance, while slightly increasing memory consumption.
        /// </summary>
        /// <remarks>By default, this flag is enabled only when the debugger is NOT attached.</remarks>
        public static bool EnableCaching { get; set; } = !System.Diagnostics.Debugger.IsAttached;
        
        /// <summary>
        /// This flag generates additional document elements to improve layout debugging experience.
        /// When the DocumentLayoutException is thrown, the library is able to provide additional execution context.
        /// It includes layout calculation results and path to the problematic area.
        /// </summary>
        /// <remarks>By default, this flag is enabled only when the debugger IS attached.</remarks>
        public static bool EnableDebugging { get; set; } = System.Diagnostics.Debugger.IsAttached;
        
        /// <summary>
        /// This flag enables checking the font glyph availability.
        /// If your text contains a character that neither the specified font nor any of its fallback fonts
        /// (see <c>TextStyle.Fallback</c>) contains,
        /// 1) when this flag is enabled: the DocumentDrawingException is thrown, naming the character and the fonts that contain it. OR
        /// 2) when this flag is disabled: a placeholder box ("tofu") is drawn in the produced PDF file without any warning.
        /// Characters that never draw a glyph (zero width and other default ignorable format characters) are not checked.
        /// </summary>
        /// <remarks>By default, this flag is enabled, whether a debugger is attached or not.</remarks>
        public static bool CheckIfAllTextGlyphsAreAvailable { get; set; } = true;

        /// <summary>
        /// Whether a character that neither the font of a text nor its <c>TextStyle.Fallback</c> chain contains is drawn
        /// with another <b>registered</b> font that has it: the fonts of the document (<c>DocumentSettings.Fonts</c>) in
        /// their order, then the fonts registered with <c>FontManager</c> in the order of their registration (the default
        /// Lato first). Fonts installed in the operating system are never used for this. When no registered font has the
        /// character, <see cref="CheckIfAllTextGlyphsAreAvailable"/> decides as before. The choice is made per grapheme
        /// cluster (a letter keeps its combining marks), and spaces, digits and punctuation between two characters of
        /// the same fallback font stay in that font, so a phrase of a script is shaped as one run.
        /// </summary>
        /// <remarks>Enabled by default; <c>DocumentSettings.AutomaticFontFallback</c> overrides it for one document.</remarks>
        public static bool AutomaticFontFallback { get; set; } = true;

        /// <summary>
        /// Which writer produces PDF output (<c>GeneratePdf</c>): <see cref="LitoPDF.PdfWriter.Skia"/> (SkiaSharp's
        /// <c>SKDocument</c>, the former output) or <see cref="LitoPDF.PdfWriter.LitoPdf"/> (LitoPDF's own managed writer). Applies to the whole process; the other outputs (images, SVG) always use Skia.
        /// </summary>
        /// <remarks>
        /// The default is <see cref="LitoPDF.PdfWriter.LitoPdf"/>, or the value of the environment variable
        /// <c>LITOPDF_PDF_WRITER</c> (<c>skia</c> or <c>litopdf</c>) when it is set, so a whole test run can switch writers.
        /// </remarks>
        public static PdfWriter PdfWriter { get; set; } = DefaultPdfWriter();

        private static PdfWriter DefaultPdfWriter()
        {
            var value = Environment.GetEnvironmentVariable("LITOPDF_PDF_WRITER");

            if (string.IsNullOrWhiteSpace(value))
                return PdfWriter.LitoPdf;

            return Enum.TryParse<PdfWriter>(value.Trim(), ignoreCase: true, out var writer) && Enum.IsDefined(writer)
                ? writer
                : throw new ArgumentException($"The environment variable LITOPDF_PDF_WRITER has an unknown value '{value}'; use 'skia' or 'litopdf'.");
        }

        static Settings()
        {
            NativeDependencyCompatibilityChecker.Test();
        }
    }
}
