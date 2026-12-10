using LitoPDF.Pdf.Images;
using LitoPDF.Pdf.Objects;

namespace LitoPDF.Pdf.Resources
{
    /// <summary>An image XObject of the document (written once, when the image is first drawn) and its resource name.</summary>
    internal sealed class ImageResource
    {
        public ImageResource(PdfReference reference, string name)
        {
            Reference = reference;
            Name = name;
            NameBytes = System.Text.Encoding.ASCII.GetBytes(name);
        }

        public PdfReference Reference { get; }
        public string Name { get; }
        public byte[] NameBytes { get; }
        public int LastPage { get; set; } = -1;

        /// <summary>Whether the image has a soft mask (alpha), which makes the page that draws it use transparency.</summary>
        public bool HasSoftMask { get; init; }

        /// <summary>
        /// Writes an image XObject (ISO 32000-1 section 8.9.5) with its data unchanged, the soft mask (11.6.5.3) as its own
        /// XObject before it.
        /// </summary>
        public static PdfReference Write(PdfFileWriter writer, PdfImage image)
        {
            PdfReference? softMask = null;

            if (image.SoftMask != null)
                softMask = writer.WriteStream(Dictionary(image.SoftMask, null), image.SoftMask.Data);

            return writer.WriteStream(Dictionary(image, softMask), image.Data);
        }

        private static PdfDictionary Dictionary(PdfImage image, PdfReference? softMask)
        {
            var dictionary = new PdfDictionary()
                .SetName("Type", "XObject")
                .SetName("Subtype", "Image")
                .Set("Width", new PdfInteger(image.Width))
                .Set("Height", new PdfInteger(image.Height))
                .SetName("ColorSpace", image.ColorSpace)
                .Set("BitsPerComponent", new PdfInteger(image.BitsPerComponent))
                .Set("Filter", image.Filter == null ? null : new PdfName(image.Filter));

            if (image.InvertedCmyk)
                dictionary.Set("Decode", new PdfArray(1, 0, 1, 0, 1, 0, 1, 0));

            return dictionary.Set("SMask", softMask);
        }
    }
}
