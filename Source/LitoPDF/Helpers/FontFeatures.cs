namespace LitoPDF.Helpers
{
    /// <summary>
    /// Tags of commonly used OpenType layout features (OpenType specification, "Feature tags"), for
    /// <c>FontFeature(tag, …)</c>. A feature the font does not have changes nothing; LitoPDF does not synthesise it
    /// (e.g. no fake small capitals).
    /// </summary>
    public static class FontFeatures
    {
        /// <summary>Standard ligatures (fi, fl, ff …). Off by default in LitoPDF.</summary>
        public const string StandardLigatures = "liga";

        /// <summary>Contextual ligatures. Off by default in LitoPDF.</summary>
        public const string ContextualLigatures = "clig";

        /// <summary>Discretionary ligatures (ct, st …). Off by default, as in every shaper.</summary>
        public const string DiscretionaryLigatures = "dlig";

        /// <summary>Historical ligatures. Off by default.</summary>
        public const string HistoricalLigatures = "hlig";

        /// <summary>Contextual alternates. On by default (HarfBuzz).</summary>
        public const string ContextualAlternates = "calt";

        /// <summary>Kerning. On by default.</summary>
        public const string Kerning = "kern";

        /// <summary>Small capitals from lowercase letters.</summary>
        public const string SmallCapitals = "smcp";

        /// <summary>Small capitals from capital letters.</summary>
        public const string CapitalsToSmallCapitals = "c2sc";

        /// <summary>Case-sensitive forms (punctuation raised for all-capital text).</summary>
        public const string CaseSensitiveForms = "case";

        /// <summary>Tabular figures (every digit of the same width, for columns of numbers).</summary>
        public const string TabularFigures = "tnum";

        /// <summary>Proportional figures.</summary>
        public const string ProportionalFigures = "pnum";

        /// <summary>Old-style (text) figures.</summary>
        public const string OldstyleFigures = "onum";

        /// <summary>Lining figures.</summary>
        public const string LiningFigures = "lnum";

        /// <summary>Slashed zero.</summary>
        public const string SlashedZero = "zero";

        /// <summary>Fractions (1/2 drawn as one fraction).</summary>
        public const string Fractions = "frac";

        /// <summary>Ordinals.</summary>
        public const string Ordinals = "ordn";

        /// <summary>Stylistic alternates.</summary>
        public const string StylisticAlternates = "salt";
    }
}
