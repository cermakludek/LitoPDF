using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using HarfBuzzSharp;
using LitoPDF.Fluent;
using LitoPDF.Infrastructure;
using SkiaSharp;
using SkiaSharp.HarfBuzz;

namespace LitoPDF.Drawing
{
    public class DocumentSpecificFontManager
    {
        // Set by FontManager.MakeDocumentSpecific (dictionaries) and DocumentGenerator (Tag) before first use.
        public string Tag { get; set; } = null!;
        public ConcurrentDictionary<string, FontStyleSet> StyleSets { get; init; } = null!;
        public ConcurrentDictionary<TextStyle, FontMetrics> FontMetrics { get; init; } = null!; // Managed
        public ConcurrentDictionary<TextStyle, SKPaint> FontPaints { get; init; } = null!; // unmanaged
        public ConcurrentDictionary<TextStyle, Font> ShaperFonts { get; init; } = null!; // unmanaged
        public ConcurrentDictionary<TextStyle, SKFont> Fonts { get; init; } = null!; // unmanaged
        public ConcurrentDictionary<TextStyle, TextShaper> TextShapers { get; init; } = null!; // contains unmanaged refs, but disposed using above
        public Action<DocumentSpecificFontManager, IEnumerable<FontToBeSubset>>? SubsetCallback { get; init; }

        // Crucially, DOESN'T contain stuff we inherit from the global FontManager:
        public ConcurrentBag<IDisposable> SafeToDisposeAtSubsetTime { get; init; } = new();

        private readonly Dictionary<SKFont, Dictionary<int, bool>> _glyphAvailability = new();

        /// <summary>Glyph arrays of the shaping results of this document, reused once a text is drawn.</summary>
        internal DocumentArrayPool<ShapedGlyph> GlyphArrays { get; } = new();

        /// <summary>Cluster-end arrays of the shaping results of this document.</summary>
        internal DocumentArrayPool<int> ClusterArrays { get; } = new();

        /// <summary>Line-break arrays (UAX #14 opportunities per character) of the shaping results of this document.</summary>
        internal DocumentArrayPool<byte> BreakArrays { get; } = new();

        internal bool ContainsGlyph(SKFont font, int codepoint)
        {
            if (!_glyphAvailability.TryGetValue(font, out var known))
            {
                known = new Dictionary<int, bool>();
                _glyphAvailability[font] = known;
            }

            if (!known.TryGetValue(codepoint, out var available))
            {
                available = font.ContainsGlyph(codepoint);
                known[codepoint] = available;
            }

            return available;
        }

        internal bool ContainsAllGlyphs(SKFont font, string text)
        {
            for (var i = 0; i < text.Length; i += char.IsSurrogatePair(text, i) ? 2 : 1)
            {
                var codepoint = char.ConvertToUtf32(text, i);

                if (!Elements.Text.FontFallback.IsInvisible(codepoint) && !ContainsGlyph(font, codepoint))
                    return false;
            }

            return true;
        }

        public void ClearCacheReadyForSubsets()
        {
            _glyphAvailability.Clear();

            // take each object out of the bag, so the next call (e.g. at the end of the document) does not dispose it again
            while (SafeToDisposeAtSubsetTime.TryTake(out var disposable))
            {
                disposable.Dispose();
            }
            StyleSets.Clear();
            _ownStyleSets.Clear();
            FontMetrics.Clear();
            FontPaints.Clear();
            ShaperFonts.Clear();
            Fonts.Clear();
            TextShapers.Clear();
            // RegisterLibraryDefaultFonts();
        }

        private void RegisterFontType(SKData fontData, string? customName = null, FontToBeSubset? subsetOf = null)
        {
            foreach (var index in Enumerable.Range(0, 256))
            {
                var typeface = SKTypeface.FromData(fontData, index);

                if (typeface == null)
                    break;

                var typefaceName = customName ?? typeface.FamilyName;

                // A set inherited from the global FontManager is shared by every document: never add to it
                // (nor dispose it), but extend it with a set of this document, which is disposed with the document.
                var fontStyleSet = StyleSets.AddOrUpdate(
                    typefaceName,
                    _ => CreateOwnStyleSet(new FontStyleSet()),
                    (_, existing) => _ownStyleSets.ContainsKey(existing) ? existing : CreateOwnStyleSet(existing.Extend()));

                if (subsetOf == null)
                {
                    fontStyleSet.Add(typeface);

                    if (!_documentFamilyOrder.Contains(typefaceName))
                        _documentFamilyOrder.Add(typefaceName);
                }
                else
                {
                    fontStyleSet.Add(typeface, new SKFontStyle(subsetOf.FontWeight, subsetOf.FontWidth, subsetOf.FontSlant));
                }

                // a subset file holds exactly one font
                if (subsetOf != null)
                    break;
            }
        }

        /// <summary>The families registered globally when this manager was made, in the order of their registration.</summary>
        internal IReadOnlyList<string> GlobalFamilyOrder { get; init; } = [];

        // the families registered for this document only (DocumentSettings.Fonts), in their order
        private readonly List<string> _documentFamilyOrder = new();

        /// <summary>
        /// The families the automatic font fallback tries, in this order: the fonts of this document, then the global
        /// registrations (Lato first). Never fonts of the operating system.
        /// </summary>
        internal IEnumerable<string> FallbackFamilies()
        {
            foreach (var family in _documentFamilyOrder)
                yield return family;

            foreach (var family in GlobalFamilyOrder)
            {
                if (!_documentFamilyOrder.Contains(family))
                    yield return family;
            }
        }

        // the style sets created by this document (all others are shared with the global FontManager)
        private readonly ConcurrentDictionary<FontStyleSet, bool> _ownStyleSets = new();

        private FontStyleSet CreateOwnStyleSet(FontStyleSet styleSet)
        {
            _ownStyleSets[styleSet] = true;
            SafeToDisposeAtSubsetTime.Add(styleSet);
            return styleSet;
        }

        internal bool HasSubsetCallback => SubsetCallback != null;

        internal void FireSubsetCallback(IEnumerable<FontToBeSubset> input)
        {
            SubsetCallback?.Invoke(this, input);
        }

        public void RegisterFont(Stream stream)
        {
            using var fontData = SKData.Create(stream);
            RegisterFontType(fontData);
        }

        /// <summary>
        /// Registers the subset of a font this document uses, under the font family and the style of the font it was made from.
        /// Use it in a subset callback instead of <see cref="RegisterFont"/>: the style read back from a subset file
        /// may differ from the original (on Linux a Semibold subset was matched as Bold), and the font family may be
        /// registered under a custom name.
        /// </summary>
        public void RegisterSubsetFont(Stream stream, FontToBeSubset subsetOf)
        {
            using var fontData = SKData.Create(stream);
            RegisterFontType(fontData, subsetOf.FontFamily, subsetOf);
        }

        public void RegisterFontFromEmbeddedResource(string pathName)
        {
            using var stream = Assembly.GetCallingAssembly().GetManifestResourceStream(pathName);

            if (stream == null)
                throw new ArgumentException(
                    $"Cannot load font file from an embedded resource. Please make sure that the resource is available or the path is correct: {pathName}");

            RegisterFont(stream);
        }

        private void RegisterLibraryDefaultFonts()
        {
            var fontFileNames = new[]
            {
                "Lato-Black.ttf",
                "Lato-BlackItalic.ttf",
                "Lato-Bold.ttf",
                "Lato-BoldItalic.ttf",
                "Lato-Hairline.ttf",
                "Lato-HairlineItalic.ttf",
                "Lato-Heavy.ttf",
                "Lato-HeavyItalic.ttf",
                "Lato-Italic.ttf",
                "Lato-Light.ttf",
                "Lato-LightItalic.ttf",
                "Lato-Medium.ttf",
                "Lato-MediumItalic.ttf",
                "Lato-Regular.ttf",
                "Lato-Semibold.ttf",
                "Lato-SemiboldItalic.ttf",
                "Lato-Thin.ttf",
                "Lato-ThinItalic.ttf"
            };

            foreach (var fileName in fontFileNames)
            {
                var filePath = $"LitoPDF.Resources.DefaultFont.{fileName}";

                using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(filePath)
                    ?? throw new InvalidOperationException($"Cannot load the library default font from the embedded resource: {filePath}");
                RegisterFont(stream);
            }
        }


        internal SKPaint ToPaint(TextStyle style)
        {
            // Danger Will Robinson!
            // Note that _some_ of our FontPaints will have been copied over
            // from the original (non-document-specific FontManager).
            // It's crucial that we don't dispose of those, because they'll be used for the next document.
            // But, objects like these that we are creating below _do_ need to be eligible for disposal.

            // Text is drawn from SKTextBlob runs that carry their own SKFont (see ToFont),
            // so the paint supplies only the color and anti-aliasing.
            return FontPaints.GetOrAdd(style, style1 =>
            {
                var paint = new SKPaint
                {
                    Color = SKColor.Parse(style1.Color),
                    IsAntialias = true
                };
                SafeToDisposeAtSubsetTime.Add(paint);
                return paint;

            });
        }

        private SKFont CreateFont(TextStyle style)
        {
            var targetTypeface = GetTypeface(style);

            // The same font that SKPaint.ToFont() produced from the former text paint
            // (typeface, size, skew, fake bold; anti-aliased edging and linear metrics of that paint).
            return new SKFont
            {
                Typeface = targetTypeface,
                Size = (style.Size ?? 12) * GetTextScale(style),
                ScaleX = 1f,
                SkewX = GetTextSkew(style, targetTypeface),
                Embolden = UseFakeBoldText(style, targetTypeface),
                Edging = SKFontEdging.Antialias,
                LinearMetrics = true
            };

            static float GetTextScale(TextStyle style)
            {
                return style.FontPosition switch
                {
                    FontPosition.Normal => 1f,
                    FontPosition.Subscript => 0.625f,
                    FontPosition.Superscript => 0.625f,
                    _ => throw new ArgumentOutOfRangeException()
                };
            }

            static float GetTextSkew(TextStyle originalTextStyle, SKTypeface targetTypeface)
            {
                // requested italic text but got typeface that is not italic
                var useObliqueText = originalTextStyle.IsItalic == true && !targetTypeface.IsItalic;

                return useObliqueText ? -0.25f : 0;
            }

            static bool UseFakeBoldText(TextStyle originalTextStyle, SKTypeface targetTypeface)
            {
                // requested bold text but got typeface that is not bold
                using var targetTypeFaceStyle = targetTypeface.FontStyle;
                var isBold = targetTypeFaceStyle.Weight >= (int)SKFontStyleWeight.SemiBold;
                return originalTextStyle.FontWeight > FontWeight.Medium && !isBold;
            }
        }

        private SKTypeface GetTypeface(TextStyle style)
        {
            var weight = (SKFontStyleWeight)(style.FontWeight ?? FontWeight.Normal);

            // superscript and subscript use slightly bolder font to match visually line thickness
            if (style.FontPosition is FontPosition.Superscript or FontPosition.Subscript)
            {
                var weightValue = (int)weight;
                weightValue = Math.Min(weightValue + 100, 1000);

                weight = (SKFontStyleWeight)(weightValue);
            }

            var slant = (style.IsItalic ?? false) ? SKFontStyleSlant.Italic : SKFontStyleSlant.Upright;

            using var fontStyle = new SKFontStyle(weight, SKFontStyleWidth.Normal, slant);

            var fontFamily = style.FontFamily ?? throw new ArgumentException("The text style has no font family.", nameof(style));

            if (StyleSets.TryGetValue(fontFamily, out var fontStyleSet))
            {
                // a registered style set always contains at least one typeface
                return fontStyleSet.Match(fontStyle) ?? throw new InvalidOperationException($"The font family '{fontFamily}' has no typeface.");
            }

            return SKFontManager.Default.MatchFamily(fontFamily, fontStyle) ?? throw TypefaceNotFound();

            ArgumentException TypefaceNotFound()
            {
                var availableFontNames = string.Join(", ", SKFontManager.Default.GetFontFamilies());

                return new ArgumentException(
                    $"The typeface '{style.FontFamily}' could not be found. " +
                    $"Please consider the following options: " +
                    $"1) install the font on your operating system or execution environment. " +
                    $"2) load a font file specifically for LitoPDF usage via the LitoPDF.Drawing.FontManager.RegisterFontType(Stream fileContentStream) static method. " +
                    $"Available font family names: [{availableFontNames}]");
            }
        }

        // Each of these is asked for every span measured or drawn: look the value up first, so the factory lambda (which
        // captures this manager) is allocated only when the value is created.

        internal FontMetrics ToFontMetrics(TextStyle style)
        {
            if (FontMetrics.TryGetValue(style, out var known))
                return known;

            return FontMetrics.GetOrAdd(style, key =>
            {
                var skiaFontMetrics = ToFont(key.NormalPosition()).Metrics;

                return new FontMetrics
                {
                    Ascent = skiaFontMetrics.Ascent,
                    Descent = skiaFontMetrics.Descent,

                    UnderlineThickness = GetUnderlineThickness(),
                    UnderlinePosition = GetUnderlinePosition(),

                    StrikeoutThickness = GetStrikeoutThickness(),
                    StrikeoutPosition = GetStrikeoutPosition()
                };

                // HACK: On MacOS, certain font metrics are not determined accurately.
                // Provide defaults based on other metrics.

                float GetUnderlineThickness()
                {
                    return skiaFontMetrics.UnderlineThickness ?? (skiaFontMetrics.XHeight * 0.15f);
                }

                float GetUnderlinePosition()
                {
                    return skiaFontMetrics.UnderlinePosition ?? (skiaFontMetrics.XHeight * 0.2f);
                }

                float GetStrikeoutThickness()
                {
                    return skiaFontMetrics.StrikeoutThickness ?? (skiaFontMetrics.XHeight * 0.15f);
                }

                float GetStrikeoutPosition()
                {
                    return skiaFontMetrics.StrikeoutPosition ?? (-skiaFontMetrics.XHeight * 0.6f);
                }
            });
        }

        internal Font ToShaperFont(TextStyle style)
        {
            if (ShaperFonts.TryGetValue(style, out var known))
                return known;

            return ShaperFonts.GetOrAdd(style, key =>
            {
                var typeface = ToFont(key).Typeface;

                var typefaceStream = typeface.OpenStream(out var ttcIndex);
                var harfBuzzBlob = typefaceStream.ToHarfBuzzBlob();

                var face = new Face(harfBuzzBlob, ttcIndex)
                {
                    Index = ttcIndex,
                    UnitsPerEm = typeface.UnitsPerEm,
                    GlyphCount = typeface.GlyphCount
                };

                var font = new Font(face);
                SafeToDisposeAtSubsetTime.Add(font);
                SafeToDisposeAtSubsetTime.Add(face);
                SafeToDisposeAtSubsetTime.Add(harfBuzzBlob);
                SafeToDisposeAtSubsetTime.Add(typefaceStream);
                // shaping in the font's own design units: advances and kerning are exact. A scale of 512 per em
                // rounded every advance to 1/512 em, up to 0.01 pt per glyph at 10 pt, which added up along a line
                var unitsPerEm = typeface.UnitsPerEm > 0 ? typeface.UnitsPerEm : TextShaper.FontShapingScale;
                font.SetScale(unitsPerEm, unitsPerEm);
                font.SetFunctionsOpenType();

                return font;
            });
        }

        internal TextShaper ToTextShaper(TextStyle style)
        {
            if (TextShapers.TryGetValue(style, out var known))
                return known;

            return TextShapers.GetOrAdd(style, key => new TextShaper(key, this));
        }

        public SKFont ToFont(TextStyle style)
        {
            if (Fonts.TryGetValue(style, out var known))
                return known;

            return Fonts.GetOrAdd(style, key =>
            {
                var font = CreateFont(key);
                SafeToDisposeAtSubsetTime.Add(font);
                return font;
            });
        }

        public void DisposeDocumentSpecificObjects()
        {
            ClearCacheReadyForSubsets();
        }
    }
}
