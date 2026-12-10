using System;
using System.Buffers.Binary;
using SkiaSharp;

namespace LitoPDF.Pdf.Fonts
{
    /// <summary>
    /// The embedding permission of a font (OpenType <c>OS/2</c> table, field <c>fsType</c>). PDF/A requires every font
    /// to be embedded legally (ISO 19005-2 section 6.2.11.4.1), so a PDF/A document refuses a font with the
    /// "Restricted License embedding" value.
    /// </summary>
    internal static class FontLicensing
    {
        private const uint Os2Tag = 0x4F532F32; // 'OS/2'
        private const int FsTypeOffset = 8;

        // bits 0–3 are a usage permission value: 0 installable, 2 restricted, 4 preview & print, 8 editable
        private const ushort UsagePermissionMask = 0x000F;
        private const ushort RestrictedLicense = 0x0002;

        public static bool IsEmbeddingRestricted(SKTypeface typeface)
        {
            if (!typeface.TryGetTableData(Os2Tag, out var os2) || os2 is not { Length: >= FsTypeOffset + 2 })
                return false;

            var fsType = BinaryPrimitives.ReadUInt16BigEndian(os2.AsSpan(FsTypeOffset));
            return (fsType & UsagePermissionMask) == RestrictedLicense;
        }
    }
}
