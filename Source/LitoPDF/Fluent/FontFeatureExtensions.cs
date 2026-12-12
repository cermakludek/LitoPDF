using LitoPDF.Helpers;
using LitoPDF.Infrastructure;

namespace LitoPDF.Fluent
{
    /// <summary>
    /// OpenType feature control of a text style (OpenType specification, "Feature tags"). Without these calls a text is
    /// shaped as before: standard and contextual ligatures off (<c>liga</c>, <c>clig</c>), every other feature as HarfBuzz
    /// applies it (kerning, contextual alternates and mark positioning on; discretionary features off). Features combine
    /// per tag: a span keeps the features of its parent style it does not set itself. A feature the font does not have
    /// changes nothing. Text extraction stays lossless: a ligature glyph maps to all its letters in the ToUnicode CMap, and
    /// a run whose glyph stands for other characters elsewhere in the document (small capitals from both cases, say) is
    /// written with <c>/ActualText</c>.
    /// </summary>
    public static class FontFeatureExtensions
    {
        #region TextStyle

        /// <summary>Turns an OpenType feature on or off, e.g. <c>FontFeature("tnum")</c> or <c>FontFeature("kern", false)</c>.</summary>
        public static TextStyle FontFeature(this TextStyle style, string tag, bool enabled = true) => style.FontFeature(tag, enabled ? 1 : 0);

        /// <summary>
        /// Sets an OpenType feature to a value: 0 off, 1 on, a higher number picks an alternate (e.g. <c>FontFeature("salt", 2)</c>).
        /// </summary>
        public static TextStyle FontFeature(this TextStyle style, string tag, int value)
        {
            var features = (style.FontFeatures ?? FontFeatureSet.Empty).With(tag, value);
            return style.Mutate(TextStyleProperty.FontFeatures, features);
        }

        /// <summary>Standard and contextual ligatures (<c>liga</c>, <c>clig</c>; off by default).</summary>
        public static TextStyle Ligatures(this TextStyle style, bool enabled = true) =>
            style.FontFeature(FontFeatures.StandardLigatures, enabled).FontFeature(FontFeatures.ContextualLigatures, enabled);

        /// <summary>Discretionary ligatures (<c>dlig</c>).</summary>
        public static TextStyle DiscretionaryLigatures(this TextStyle style, bool enabled = true) =>
            style.FontFeature(FontFeatures.DiscretionaryLigatures, enabled);

        /// <summary>Kerning (<c>kern</c>; on by default).</summary>
        public static TextStyle Kerning(this TextStyle style, bool enabled = true) =>
            style.FontFeature(FontFeatures.Kerning, enabled);

        /// <summary>Small capitals for lowercase letters (<c>smcp</c>); needs a font with the feature.</summary>
        public static TextStyle SmallCaps(this TextStyle style, bool enabled = true) =>
            style.FontFeature(FontFeatures.SmallCapitals, enabled);

        /// <summary>Small capitals for all letters (<c>smcp</c> and <c>c2sc</c>); needs a font with the features.</summary>
        public static TextStyle AllSmallCaps(this TextStyle style, bool enabled = true) =>
            style.FontFeature(FontFeatures.SmallCapitals, enabled).FontFeature(FontFeatures.CapitalsToSmallCapitals, enabled);

        /// <summary>Tabular figures (<c>tnum</c>; turns <c>pnum</c> off): digits of equal width that line up in columns.</summary>
        public static TextStyle TabularNumbers(this TextStyle style, bool enabled = true) => enabled
            ? style.FontFeature(FontFeatures.TabularFigures).FontFeature(FontFeatures.ProportionalFigures, false)
            : style.FontFeature(FontFeatures.TabularFigures, false);

        /// <summary>Proportional figures (<c>pnum</c>; turns <c>tnum</c> off).</summary>
        public static TextStyle ProportionalNumbers(this TextStyle style, bool enabled = true) => enabled
            ? style.FontFeature(FontFeatures.ProportionalFigures).FontFeature(FontFeatures.TabularFigures, false)
            : style.FontFeature(FontFeatures.ProportionalFigures, false);

        /// <summary>Old-style figures (<c>onum</c>; turns <c>lnum</c> off).</summary>
        public static TextStyle OldstyleNumbers(this TextStyle style, bool enabled = true) => enabled
            ? style.FontFeature(FontFeatures.OldstyleFigures).FontFeature(FontFeatures.LiningFigures, false)
            : style.FontFeature(FontFeatures.OldstyleFigures, false);

        /// <summary>Lining figures (<c>lnum</c>; turns <c>onum</c> off).</summary>
        public static TextStyle LiningNumbers(this TextStyle style, bool enabled = true) => enabled
            ? style.FontFeature(FontFeatures.LiningFigures).FontFeature(FontFeatures.OldstyleFigures, false)
            : style.FontFeature(FontFeatures.LiningFigures, false);

        /// <summary>Case-sensitive forms (<c>case</c>): punctuation fitted to capital letters.</summary>
        public static TextStyle CaseSensitiveForms(this TextStyle style, bool enabled = true) =>
            style.FontFeature(FontFeatures.CaseSensitiveForms, enabled);

        #endregion

        #region TextSpanDescriptor

        /// <inheritdoc cref="FontFeature(TextStyle, string, bool)"/>
        public static T FontFeature<T>(this T descriptor, string tag, bool enabled = true) where T : TextSpanDescriptor
        {
            FontFeatureSet.ValidateTag(tag);
            descriptor.MutateTextStyle(x => x.FontFeature(tag, enabled));
            return descriptor;
        }

        /// <inheritdoc cref="FontFeature(TextStyle, string, int)"/>
        public static T FontFeature<T>(this T descriptor, string tag, int value) where T : TextSpanDescriptor
        {
            FontFeatureSet.ValidateTag(tag);
            descriptor.MutateTextStyle(x => x.FontFeature(tag, value));
            return descriptor;
        }

        /// <inheritdoc cref="Ligatures(TextStyle, bool)"/>
        public static T Ligatures<T>(this T descriptor, bool enabled = true) where T : TextSpanDescriptor
        {
            descriptor.MutateTextStyle(x => x.Ligatures(enabled));
            return descriptor;
        }

        /// <inheritdoc cref="DiscretionaryLigatures(TextStyle, bool)"/>
        public static T DiscretionaryLigatures<T>(this T descriptor, bool enabled = true) where T : TextSpanDescriptor
        {
            descriptor.MutateTextStyle(x => x.DiscretionaryLigatures(enabled));
            return descriptor;
        }

        /// <inheritdoc cref="Kerning(TextStyle, bool)"/>
        public static T Kerning<T>(this T descriptor, bool enabled = true) where T : TextSpanDescriptor
        {
            descriptor.MutateTextStyle(x => x.Kerning(enabled));
            return descriptor;
        }

        /// <inheritdoc cref="SmallCaps(TextStyle, bool)"/>
        public static T SmallCaps<T>(this T descriptor, bool enabled = true) where T : TextSpanDescriptor
        {
            descriptor.MutateTextStyle(x => x.SmallCaps(enabled));
            return descriptor;
        }

        /// <inheritdoc cref="AllSmallCaps(TextStyle, bool)"/>
        public static T AllSmallCaps<T>(this T descriptor, bool enabled = true) where T : TextSpanDescriptor
        {
            descriptor.MutateTextStyle(x => x.AllSmallCaps(enabled));
            return descriptor;
        }

        /// <inheritdoc cref="TabularNumbers(TextStyle, bool)"/>
        public static T TabularNumbers<T>(this T descriptor, bool enabled = true) where T : TextSpanDescriptor
        {
            descriptor.MutateTextStyle(x => x.TabularNumbers(enabled));
            return descriptor;
        }

        /// <inheritdoc cref="ProportionalNumbers(TextStyle, bool)"/>
        public static T ProportionalNumbers<T>(this T descriptor, bool enabled = true) where T : TextSpanDescriptor
        {
            descriptor.MutateTextStyle(x => x.ProportionalNumbers(enabled));
            return descriptor;
        }

        /// <inheritdoc cref="OldstyleNumbers(TextStyle, bool)"/>
        public static T OldstyleNumbers<T>(this T descriptor, bool enabled = true) where T : TextSpanDescriptor
        {
            descriptor.MutateTextStyle(x => x.OldstyleNumbers(enabled));
            return descriptor;
        }

        /// <inheritdoc cref="LiningNumbers(TextStyle, bool)"/>
        public static T LiningNumbers<T>(this T descriptor, bool enabled = true) where T : TextSpanDescriptor
        {
            descriptor.MutateTextStyle(x => x.LiningNumbers(enabled));
            return descriptor;
        }

        /// <inheritdoc cref="CaseSensitiveForms(TextStyle, bool)"/>
        public static T CaseSensitiveForms<T>(this T descriptor, bool enabled = true) where T : TextSpanDescriptor
        {
            descriptor.MutateTextStyle(x => x.CaseSensitiveForms(enabled));
            return descriptor;
        }

        #endregion
    }
}
