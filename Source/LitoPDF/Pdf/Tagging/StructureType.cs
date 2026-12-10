using System;
using System.Text;

namespace LitoPDF.Pdf.Tagging
{
    /// <summary>
    /// The standard structure types LitoPDF writes (ISO 32000-1 section 14.8.4, tables 333 to 338). Only standard types
    /// are used, so the document needs no role map.
    /// </summary>
    internal enum StructureType : byte
    {
        Document,
        P,
        H1,
        H2,
        H3,
        H4,
        H5,
        H6,
        L,
        LI,
        Lbl,
        LBody,
        Table,
        THead,
        TBody,
        TFoot,
        TR,
        TH,
        TD,
        Figure,
        Link,
        Form,
    }

    /// <summary>What an artifact is (ISO 32000-1 section 14.8.2.2, table 330).</summary>
    internal enum ArtifactKind : byte
    {
        /// <summary>A decoration without a declared type (<c>/Artifact BMC</c>): borders, backgrounds, lines, layers.</summary>
        Plain,

        /// <summary>A running page header (<c>/Type /Pagination /Subtype /Header</c>).</summary>
        PageHeader,

        /// <summary>A running page footer (<c>/Type /Pagination /Subtype /Footer</c>).</summary>
        PageFooter,

        /// <summary>Content repeated because of pagination, e.g. a table header on the following pages (<c>/Type /Pagination</c>).</summary>
        Pagination,
    }

    internal static class StructureTypes
    {
        private static readonly string[] Names = Enum.GetNames<StructureType>();
        private static readonly byte[][] NameBytes = Array.ConvertAll(Names, Encoding.ASCII.GetBytes);

        public static string Name(this StructureType type) => Names[(int)type];

        public static byte[] NameBytesOf(StructureType type) => NameBytes[(int)type];

        public static StructureType Heading(int level) => (StructureType)((int)StructureType.H1 + Math.Clamp(level, 1, 6) - 1);

        /// <summary>
        /// Block-level elements whose text is their own content: a text block inside one of them adds no paragraph of its
        /// own (a heading is not a paragraph inside a heading; a table cell holds its text directly).
        /// </summary>
        public static bool HoldsText(this StructureType type) => type is StructureType.P
            or StructureType.H1 or StructureType.H2 or StructureType.H3 or StructureType.H4 or StructureType.H5 or StructureType.H6
            or StructureType.Lbl or StructureType.LBody or StructureType.TH or StructureType.TD or StructureType.Link
            or StructureType.Figure;
    }
}
