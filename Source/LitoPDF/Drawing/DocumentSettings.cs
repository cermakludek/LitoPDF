using System;
using System.Collections.Generic;

namespace LitoPDF.Drawing
{
    /// <summary>
    /// How one document is generated: the page and time limits, the glyph check, caching and debugging, the PDF
    /// writer, the font subset callback and fonts of this document only. Every property left at null falls back to the
    /// process-wide default in <see cref="Settings"/> (or <see cref="FontManager"/>), read once when the generation starts,
    /// so a generation is not affected by another thread changing those defaults, nor by another document's settings.
    /// </summary>
    /// <remarks>
    /// Give the settings with the document (<see cref="DocumentMetadata.Settings"/>) or with one call
    /// (<c>GeneratePdf(settings, cancellationToken)</c>); a call's settings replace the document's.
    /// </remarks>
    public sealed class DocumentSettings
    {
        /// <summary>
        /// The most pages the document may have; more fails the generation with a <see cref="Exceptions.DocumentLayoutException"/>
        /// (a layout that never ends). Default <see cref="Settings.DocumentLayoutExceptionThreshold"/>.
        /// </summary>
        public int? MaxPages
        {
            get => _maxPages;
            set => _maxPages = value is null or > 0 ? value : throw new ArgumentOutOfRangeException(nameof(value), value, "The page limit must be positive.");
        }

        private int? _maxPages;

        /// <summary>
        /// The longest a generation may take; when it runs longer it stops after the page being laid out and throws a
        /// <see cref="TimeoutException"/>. Default: no limit. The limit is checked once per page, so one page that takes
        /// long is not interrupted.
        /// </summary>
        public TimeSpan? Timeout
        {
            get => _timeout;
            set => _timeout = value is null || value.Value > TimeSpan.Zero ? value : throw new ArgumentOutOfRangeException(nameof(value), value, "The time limit must be positive.");
        }

        private TimeSpan? _timeout;

        /// <summary>Whether a character no font of the text style has fails the document. Default <see cref="Settings.CheckIfAllTextGlyphsAreAvailable"/>.</summary>
        public bool? CheckIfAllTextGlyphsAreAvailable { get; set; }

        /// <summary>
        /// Whether a character missing in a text's fonts is drawn with another registered font that has it (the fonts of
        /// this document first, then the global registrations; never fonts of the operating system). Default
        /// <see cref="Settings.AutomaticFontFallback"/>.
        /// </summary>
        public bool? AutomaticFontFallback { get; set; }

        /// <summary>Whether layout results are cached (faster, a little more memory). Default <see cref="Settings.EnableCaching"/>.</summary>
        public bool? EnableCaching { get; set; }

        /// <summary>Whether a layout exception carries the element trace (slower). Default <see cref="Settings.EnableDebugging"/>.</summary>
        public bool? EnableDebugging { get; set; }

        /// <summary>The writer of <c>GeneratePdf</c>. Default <see cref="Settings.PdfWriter"/>.</summary>
        public PdfWriter? PdfWriter { get; set; }

        /// <summary>
        /// Font subsetting of this document: <see cref="FontSubsetting.Global"/> (default) uses the callback registered with
        /// <see cref="FontManager.RegisterSubsetCallback"/>, <see cref="FontSubsetting.None"/> none,
        /// <see cref="FontSubsetting.Callback"/> <see cref="SubsetCallback"/>. LitoPDF's own writer embeds only the glyphs a
        /// document draws in any case; a callback costs one more layout pass.
        /// </summary>
        public FontSubsetting FontSubsetting { get; set; }

        /// <summary>The subset callback of this document, used with <see cref="FontSubsetting.Callback"/>.</summary>
        public Action<DocumentSpecificFontManager, IEnumerable<FontToBeSubset>>? SubsetCallback { get; set; }

        /// <summary>
        /// Font files (TrueType or OpenType data, also collections) available to this document only, in addition to the
        /// fonts registered with <see cref="FontManager"/>; a family registered here wins over a global one of the same name.
        /// </summary>
        public IList<byte[]> Fonts { get; set; } = new List<byte[]>();

        /// <summary>
        /// Called once after the document is generated with the positions of the elements marked with
        /// <c>CapturePosition(id)</c>, in drawing order (one entry per page an element is drawn on). The positions are those
        /// of the output just written; <c>GetPositions()</c> gives them without writing any output.
        /// </summary>
        public Action<IReadOnlyList<Infrastructure.ElementPosition>>? PositionsCaptured { get; set; }
    }

    /// <summary>Which font subset callback a document uses (<see cref="DocumentSettings.FontSubsetting"/>).</summary>
    public enum FontSubsetting
    {
        /// <summary>The callback of <see cref="FontManager.RegisterSubsetCallback"/>, if one is registered.</summary>
        Global,

        /// <summary>No callback.</summary>
        None,

        /// <summary><see cref="DocumentSettings.SubsetCallback"/>.</summary>
        Callback,
    }

    /// <summary>
    /// The settings of one generation, resolved once when it starts: every value is final, the process-wide defaults
    /// included, so nothing during the generation reads mutable static state.
    /// </summary>
    internal sealed record ResolvedSettings(
        int MaxPages,
        TimeSpan? Timeout,
        bool CheckIfAllTextGlyphsAreAvailable,
        bool EnableCaching,
        bool EnableDebugging,
        PdfWriter PdfWriter,
        Action<DocumentSpecificFontManager, IEnumerable<FontToBeSubset>>? SubsetCallback,
        IReadOnlyList<byte[]> Fonts)
    {
        public static ResolvedSettings Resolve(DocumentSettings? settings)
        {
            settings ??= Empty;

            return new ResolvedSettings(
                MaxPages: settings.MaxPages ?? Settings.DocumentLayoutExceptionThreshold,
                Timeout: settings.Timeout,
                CheckIfAllTextGlyphsAreAvailable: settings.CheckIfAllTextGlyphsAreAvailable ?? Settings.CheckIfAllTextGlyphsAreAvailable,
                EnableCaching: settings.EnableCaching ?? Settings.EnableCaching,
                EnableDebugging: settings.EnableDebugging ?? Settings.EnableDebugging,
                PdfWriter: settings.PdfWriter ?? Settings.PdfWriter,
                SubsetCallback: settings.FontSubsetting switch
                {
                    FontSubsetting.None => null,
                    FontSubsetting.Callback => settings.SubsetCallback
                        ?? throw new ArgumentException("FontSubsetting.Callback needs DocumentSettings.SubsetCallback.", nameof(settings)),
                    _ => FontManager.SubsetCallback,
                },
                Fonts: [.. settings.Fonts ?? []])
            {
                PositionsCaptured = settings.PositionsCaptured,
                AutomaticFontFallback = settings.AutomaticFontFallback ?? Settings.AutomaticFontFallback
            };
        }

        /// <summary>Whether missing characters are drawn with other registered fonts (<see cref="DocumentSettings.AutomaticFontFallback"/>).</summary>
        public bool AutomaticFontFallback { get; init; } = true;

        /// <summary>Receives the captured positions after the drawing pass (<see cref="DocumentSettings.PositionsCaptured"/>).</summary>
        public Action<IReadOnlyList<Infrastructure.ElementPosition>>? PositionsCaptured { get; init; }

        private static readonly DocumentSettings Empty = new();

        /// <summary>The process-wide defaults, for code paths without a document (previews of single elements).</summary>
        public static ResolvedSettings Defaults => Resolve(null);
    }
}
