using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using HarfBuzzSharp;
using SkiaSharp;
using SkiaSharp.HarfBuzz;

namespace LitoPDF.Pdf.Fonts
{
    /// <summary>
    /// Subsets a typeface with the HarfBuzz subsetter (hb-subset), keeping the original glyph IDs.
    /// The native functions are those of the <c>libHarfBuzzSharp</c> library the core already loads for shaping.
    /// This is a small internal copy of the declarations of <c>LitoPDF.FontSubset</c>: the PDF writer needs subset
    /// flags and dropped tables, which the public API of that package does not offer, and the core package does not
    /// take a dependency on it (see docs/sources-log.md and the commit message that added the subsetter).
    /// </summary>
    internal static partial class HarfBuzzSubsetter
    {
#if __IOS__ || __TVOS__
        private const string HarfBuzz = "@rpath/libHarfBuzzSharp.framework/libHarfBuzzSharp";
#else
        private const string HarfBuzz = "libHarfBuzzSharp";
#endif

        // hb_subset_flags_t (hb-subset.h)
        private const uint RetainGlyphIds = 1u << 1;
        private const uint NotdefOutline = 1u << 6;

        // hb_subset_sets_t (hb-subset.h)
        private const int GlyphIndexSet = 0;
        private const int DropTableTagSet = 3;

        /// <summary>
        /// Returns the subset font file (an sfnt: TrueType or OpenType/CFF) holding <paramref name="glyphs"/>,
        /// glyph 0, and the glyphs they are built from (composite glyph components), all at their original glyph IDs;
        /// every other glyph ID stays in the font as an empty glyph.
        /// </summary>
        public static byte[] Subset(SKTypeface typeface, IEnumerable<ushort> glyphs, IEnumerable<uint> dropTables)
        {
            using var stream = typeface.OpenStream(out var ttcIndex)
                ?? throw new NotSupportedException($"The font program of the typeface '{typeface.FamilyName}' cannot be read, so it cannot be embedded.");
            using var blob = stream.ToHarfBuzzBlob();
            using var face = new Face(blob, ttcIndex);

            var input = hb_subset_input_create_or_fail();
            if (input == IntPtr.Zero)
                throw new InvalidOperationException("HarfBuzz cannot create a subset input.");

            try
            {
                hb_subset_input_set_flags(input, RetainGlyphIds | NotdefOutline);

                var glyphSet = hb_subset_input_set(input, GlyphIndexSet);
                hb_set_add(glyphSet, 0);
                foreach (var glyph in glyphs)
                    hb_set_add(glyphSet, glyph);

                var dropSet = hb_subset_input_set(input, DropTableTagSet);
                foreach (var tag in dropTables)
                    hb_set_add(dropSet, tag);

                var subsetFace = hb_subset_or_fail(face.Handle, input);
                if (subsetFace == IntPtr.Zero)
                    throw new InvalidOperationException($"HarfBuzz cannot subset the typeface '{typeface.FamilyName}'.");

                try
                {
                    var subsetBlob = hb_face_reference_blob(subsetFace);
                    try
                    {
                        var data = hb_blob_get_data(subsetBlob, out var length);
                        if (data == IntPtr.Zero || length == 0)
                            throw new InvalidOperationException($"HarfBuzz returned an empty subset of the typeface '{typeface.FamilyName}'.");

                        var result = new byte[length];
                        Marshal.Copy(data, result, 0, (int)length);
                        return result;
                    }
                    finally
                    {
                        hb_blob_destroy(subsetBlob);
                    }
                }
                finally
                {
                    hb_face_destroy(subsetFace);
                }
            }
            finally
            {
                hb_subset_input_destroy(input);
            }
        }

        /// <summary>The version of the native HarfBuzz library (subset output is identical only for the same version).</summary>
        public static string NativeVersion => Marshal.PtrToStringAnsi(hb_version_string()) ?? "unknown";

        [LibraryImport(HarfBuzz)]
        private static partial IntPtr hb_subset_input_create_or_fail();

        [LibraryImport(HarfBuzz)]
        private static partial void hb_subset_input_destroy(IntPtr input);

        [LibraryImport(HarfBuzz)]
        private static partial void hb_subset_input_set_flags(IntPtr input, uint value);

        [LibraryImport(HarfBuzz)]
        private static partial IntPtr hb_subset_input_set(IntPtr input, int setType);

        [LibraryImport(HarfBuzz)]
        private static partial void hb_set_add(IntPtr set, uint codepoint);

        [LibraryImport(HarfBuzz)]
        private static partial IntPtr hb_subset_or_fail(IntPtr source, IntPtr input);

        [LibraryImport(HarfBuzz)]
        private static partial void hb_face_destroy(IntPtr face);

        [LibraryImport(HarfBuzz)]
        private static partial IntPtr hb_face_reference_blob(IntPtr face);

        [LibraryImport(HarfBuzz)]
        private static partial IntPtr hb_blob_get_data(IntPtr blob, out uint length);

        [LibraryImport(HarfBuzz)]
        private static partial void hb_blob_destroy(IntPtr blob);

        [LibraryImport(HarfBuzz)]
        private static partial IntPtr hb_version_string();
    }
}
