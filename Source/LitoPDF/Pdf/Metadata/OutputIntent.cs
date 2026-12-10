using System;
using System.IO;
using LitoPDF.Pdf.Objects;

namespace LitoPDF.Pdf.Metadata
{
    /// <summary>
    /// The sRGB output intent of the document (ISO 32000-1 section 14.11.5, ISO 19005-2 section 6.2.3): a
    /// <c>GTS_PDFA1</c> output intent whose destination profile is a compact sRGB ICC profile (version 2.1, display class,
    /// 736 bytes; "Compact ICC Profiles" by Clinton Ingram, CC0 1.0, see NOTICE.md). It tells a reader that every
    /// device colour of the document (DeviceRGB, and DeviceGray) is sRGB, which is what LitoPDF's colours are.
    /// </summary>
    internal static class OutputIntent
    {
        public const string ConditionIdentifier = "sRGB IEC61966-2.1";
        private const string ProfileResource = "LitoPDF.Resources.ColorProfiles.sRGB-v2-magic.icc";

        private static readonly Lazy<byte[]> Profile = new(LoadProfile);

        /// <summary>The bytes of the embedded ICC profile.</summary>
        internal static ReadOnlySpan<byte> SrgbProfile => Profile.Value;

        /// <summary>Writes the ICC profile stream and returns the output intent dictionary that refers to it.</summary>
        public static PdfDictionary Write(PdfFileWriter writer)
        {
            var profile = writer.WriteCompressedStream(new PdfDictionary().Set("N", new PdfInteger(3)), Profile.Value);

            return new PdfDictionary()
                .SetName("Type", "OutputIntent")
                .SetName("S", "GTS_PDFA1")
                .Set("OutputConditionIdentifier", PdfString.FromText(ConditionIdentifier))
                .Set("RegistryName", PdfString.FromText("http://www.color.org"))
                .Set("Info", PdfString.FromText(ConditionIdentifier))
                .Set("DestOutputProfile", profile);
        }

        private static byte[] LoadProfile()
        {
            using var stream = typeof(OutputIntent).Assembly.GetManifestResourceStream(ProfileResource)
                ?? throw new InvalidOperationException($"The embedded resource {ProfileResource} is missing.");
            using var memory = new MemoryStream();
            stream.CopyTo(memory);
            return memory.ToArray();
        }
    }
}
