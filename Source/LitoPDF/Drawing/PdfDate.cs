using System;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace LitoPDF.Drawing
{
    /// <summary>
    /// Writes the document dates into a PDF the way ISO 32000-1 section 7.9.4 defines them:
    /// <c>D:YYYYMMDDHHmmSSOHH'mm</c> with O = + or - and the offset from UTC.
    /// </summary>
    /// <remarks>
    /// SkiaSharp accepts a plain DateTime and appends the offset of the process time zone to its
    /// wall-clock fields whatever the DateTime.Kind is, so a UTC date came out labelled with the
    /// local offset (and with a different one on every machine). The canvas therefore lets Skia write
    /// the dates and then replaces the fixed-length date strings with the correctly formatted ones.
    /// </remarks>
    internal static class PdfDate
    {
        private static readonly Regex InfoDateRegex = new Regex(
            @"/(CreationDate|ModDate) \(D:\d{14}[+\-Z]\d\d'\d\d'\)", RegexOptions.CultureInvariant);

        /// <summary>
        /// Converts a DateTime to the instant that is written: Utc is taken as is, Local is converted
        /// with the offset of the process time zone, Unspecified is taken as UTC (the convention of
        /// the host applications: an instant read from a database has no kind and is UTC).
        /// </summary>
        public static DateTimeOffset ToDateTimeOffset(DateTime value)
        {
            return value.Kind == DateTimeKind.Local
                ? new DateTimeOffset(value)
                : new DateTimeOffset(DateTime.SpecifyKind(value, DateTimeKind.Utc));
        }

        /// <summary>Formats a date as <c>D:YYYYMMDDHHmmSS+HH'mm'</c> (offset 0 as <c>+00'00'</c>).</summary>
        public static string Format(DateTimeOffset value)
        {
            var offset = value.Offset;
            var sign = offset < TimeSpan.Zero ? '-' : '+';
            var absolute = offset.Duration();

            return string.Create(CultureInfo.InvariantCulture,
                $"D:{value:yyyyMMddHHmmss}{sign}{absolute.Hours:00}'{absolute.Minutes:00}'");
        }

        /// <summary>
        /// Replaces the CreationDate and ModDate of the Info dictionary in a finished PDF. The
        /// replacement has the same length as the Skia output, so no cross-reference offset changes.
        /// </summary>
        public static byte[] PatchInfoDates(byte[] pdf, DateTime creation, DateTime modified)
        {
            var text = Encoding.Latin1.GetString(pdf);

            var patched = InfoDateRegex.Replace(text, match =>
            {
                var date = match.Groups[1].Value == "CreationDate" ? creation : modified;
                return $"/{match.Groups[1].Value} ({Format(ToDateTimeOffset(date))})";
            });

            return patched.Length == text.Length ? Encoding.Latin1.GetBytes(patched) : pdf;
        }
    }
}
