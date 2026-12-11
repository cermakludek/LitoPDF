using System;
using System.Buffers;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using LitoPDF.Drawing;

namespace LitoPDF.Pdf.Metadata
{
    /// <summary>
    /// The document metadata as an XMP packet (Adobe XMP Specification Part 1, ISO 16684-1) for the catalog's
    /// <c>/Metadata</c> stream (ISO 32000-1 section 14.3.2), consistent with the Info dictionary as ISO 19005-2 section
    /// 6.6.2.3 and the table of ISO 32000-1 14.3.3 map the entries:
    /// <list type="table">
    /// <item><term>Title</term><description><c>dc:title</c> (language alternative, <c>x-default</c>)</description></item>
    /// <item><term>Author</term><description><c>dc:creator</c> (ordered array with one entry)</description></item>
    /// <item><term>Subject</term><description><c>dc:description</c> (language alternative, <c>x-default</c>)</description></item>
    /// <item><term>Keywords</term><description><c>pdf:Keywords</c></description></item>
    /// <item><term>Creator</term><description><c>xmp:CreatorTool</c></description></item>
    /// <item><term>Producer</term><description><c>pdf:Producer</c></description></item>
    /// <item><term>CreationDate, ModDate</term><description><c>xmp:CreateDate</c>, <c>xmp:ModifyDate</c> (and <c>xmp:MetadataDate</c>), the same instant and offset</description></item>
    /// </list>
    /// Plus <c>dc:language</c>, the PDF/A identification (<c>pdfaid:part</c>, <c>pdfaid:conformance</c>), the PDF/UA
    /// identification (<c>pdfuaid:part</c>, described by an extension schema in PDF/A files) and the caller's
    /// properties with their PDF/A extension schema descriptions (ISO 19005-2 section 6.6.2.3.3). The packet has no
    /// <c>bytes</c> or <c>encoding</c> attribute in its header, is UTF-8 and is padded with whitespace; the output depends
    /// only on the input.
    /// </summary>
    internal static class XmpPacket
    {
        public const string RdfNamespace = "http://www.w3.org/1999/02/22-rdf-syntax-ns#";
        public const string DublinCoreNamespace = "http://purl.org/dc/elements/1.1/";
        public const string XmpBasicNamespace = "http://ns.adobe.com/xap/1.0/";
        public const string AdobePdfNamespace = "http://ns.adobe.com/pdf/1.3/";
        public const string PdfAIdNamespace = "http://www.aiim.org/pdfa/ns/id/";
        public const string PdfAExtensionNamespace = "http://www.aiim.org/pdfa/ns/extension/";
        public const string PdfASchemaNamespace = "http://www.aiim.org/pdfa/ns/schema#";
        public const string PdfAPropertyNamespace = "http://www.aiim.org/pdfa/ns/property#";
        public const string PdfUAIdNamespace = "http://www.aiim.org/pdfua/ns/id/";

        // whitespace after the packet, so the metadata can be edited in place (XMP Part 1, 7.3.2: about 2 KB is usual)
        private const int PaddingLines = 20;
        private const int PaddingLineLength = 100;

        private static readonly HashSet<string> ReservedPrefixes = new(StringComparer.Ordinal)
        {
            "x", "rdf", "dc", "xmp", "xmpRights", "xmpMM", "xmpidq", "xmpTPg", "xmpDM", "xmpBJ", "pdf", "photoshop", "tiff",
            "exif", "aux", "crs", "stEvt", "stRef", "stDim", "stVer", "stJob", "pdfaid", "pdfaExtension", "pdfaSchema",
            "pdfaProperty", "pdfaType", "pdfaField", "pdfuaid"
        };

        private static readonly HashSet<string> ReservedNamespaces = new(StringComparer.Ordinal)
        {
            "adobe:ns:meta/", RdfNamespace, DublinCoreNamespace, XmpBasicNamespace, AdobePdfNamespace, PdfAIdNamespace,
            PdfAExtensionNamespace, PdfASchemaNamespace, PdfAPropertyNamespace,
            "http://www.aiim.org/pdfa/ns/type#", "http://www.aiim.org/pdfa/ns/field#", "http://www.aiim.org/pdfua/ns/id/",
            "http://ns.adobe.com/xap/1.0/rights/", "http://ns.adobe.com/xap/1.0/mm/", "http://ns.adobe.com/xmp/Identifier/qual/1.0/",
            "http://ns.adobe.com/xap/1.0/t/pg/", "http://ns.adobe.com/xmp/1.0/DynamicMedia/", "http://ns.adobe.com/xap/1.0/bj/",
            "http://ns.adobe.com/photoshop/1.0/", "http://ns.adobe.com/tiff/1.0/", "http://ns.adobe.com/exif/1.0/",
            "http://ns.adobe.com/exif/1.0/aux/", "http://ns.adobe.com/camera-raw-settings/1.0/",
            "http://www.w3.org/XML/1998/namespace"
        };

        // BCP 47 in its simple form: a primary language subtag and further subtags of letters and digits
        private static readonly Regex LanguageTag = new("^[A-Za-z]{1,8}(-[A-Za-z0-9]{1,8})*$", RegexOptions.CultureInvariant);

        internal static bool IsReservedPrefix(string prefix) =>
            ReservedPrefixes.Contains(prefix) || prefix.StartsWith("xml", StringComparison.OrdinalIgnoreCase);

        internal static bool IsReservedNamespace(string namespaceUri) => ReservedNamespaces.Contains(namespaceUri);

        internal static bool IsLanguageTag(string value) => LanguageTag.IsMatch(value);

        /// <summary>The values the packet describes, already cleaned (<see cref="CleanText"/>) and equal to the Info dictionary.</summary>
        internal sealed record Values(
            string? Title,
            string? Author,
            string? Subject,
            string? Keywords,
            string? Creator,
            string Producer,
            DateTimeOffset CreationDate,
            DateTimeOffset ModifiedDate,
            string? Language,
            PdfConformance Conformance,
            IReadOnlyList<XmpProperty> Properties,
            bool PdfUA1 = false);

        public static byte[] Build(Values values)
        {
            var xml = new StringBuilder(4096);

            // the begin attribute is the byte order mark (U+FEFF), the id is fixed by the specification
            xml.Append("<?xpacket begin=\"﻿\" id=\"W5M0MpCehiHzreSzNTczkc9d\"?>\n");
            xml.Append("<x:xmpmeta xmlns:x=\"adobe:ns:meta/\">\n");
            xml.Append("<rdf:RDF xmlns:rdf=\"").Append(RdfNamespace).Append("\">\n");

            // Dublin Core
            BeginDescription(xml, "dc", DublinCoreNamespace);
            xml.Append("<dc:format>application/pdf</dc:format>\n");
            if (values.Title != null)
                LanguageAlternative(xml, "dc:title", values.Title);
            if (values.Author != null)
                Escape(xml.Append("<dc:creator><rdf:Seq><rdf:li>"), values.Author).Append("</rdf:li></rdf:Seq></dc:creator>\n");
            if (values.Subject != null)
                LanguageAlternative(xml, "dc:description", values.Subject);
            if (values.Language != null)
                Escape(xml.Append("<dc:language><rdf:Bag><rdf:li>"), values.Language).Append("</rdf:li></rdf:Bag></dc:language>\n");
            EndDescription(xml);

            // XMP basic
            BeginDescription(xml, "xmp", XmpBasicNamespace);
            if (values.Creator != null)
                Simple(xml, "xmp:CreatorTool", values.Creator);
            Simple(xml, "xmp:CreateDate", FormatDate(values.CreationDate));
            Simple(xml, "xmp:ModifyDate", FormatDate(values.ModifiedDate));
            Simple(xml, "xmp:MetadataDate", FormatDate(values.ModifiedDate));
            EndDescription(xml);

            // Adobe PDF
            BeginDescription(xml, "pdf", AdobePdfNamespace);
            Simple(xml, "pdf:Producer", values.Producer);
            if (values.Keywords != null)
                Simple(xml, "pdf:Keywords", values.Keywords);
            EndDescription(xml);

            // PDF/A identification (ISO 19005-2 section 6.6.4)
            if (values.Conformance != PdfConformance.None)
            {
                var (part, level) = Identification(values.Conformance);
                BeginDescription(xml, "pdfaid", PdfAIdNamespace);
                Simple(xml, "pdfaid:part", part.ToString(CultureInfo.InvariantCulture));
                Simple(xml, "pdfaid:conformance", level);
                EndDescription(xml);
            }

            // PDF/UA identification (ISO 14289-1 section 5): pdfuaid:part 1
            if (values.PdfUA1)
            {
                BeginDescription(xml, "pdfuaid", PdfUAIdNamespace);
                Simple(xml, "pdfuaid:part", "1");
                EndDescription(xml);
            }

            // the PDF/UA identification schema is not one of PDF/A's predefined schemas: a PDF/A file describes it
            WriteCustomProperties(xml, values.Properties, describeUA: values.PdfUA1 && values.Conformance != PdfConformance.None);

            xml.Append("</rdf:RDF>\n");
            xml.Append("</x:xmpmeta>\n");

            for (var i = 0; i < PaddingLines; i++)
                xml.Append(' ', PaddingLineLength - 1).Append('\n');

            // "w": the packet may be modified in place
            xml.Append("<?xpacket end=\"w\"?>");

            // UTF-8 straight from the builder's chunks, without an intermediate string; the stateful encoder keeps a
            // surrogate pair that a chunk boundary splits
            var encoder = Encoding.UTF8.GetEncoder();
            var buffer = ArrayPool<byte>.Shared.Rent(Encoding.UTF8.GetMaxByteCount(xml.Length));

            try
            {
                var written = 0;
                foreach (var chunk in xml.GetChunks())
                    written += encoder.GetBytes(chunk.Span, buffer.AsSpan(written), flush: false);
                written += encoder.GetBytes(ReadOnlySpan<char>.Empty, buffer.AsSpan(written), flush: true);

                return buffer.AsSpan(0, written).ToArray();
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer);
            }
        }

        /// <summary><c>pdfaid:part</c> and <c>pdfaid:conformance</c> of a level.</summary>
        internal static (int Part, string Conformance) Identification(PdfConformance conformance) => conformance switch
        {
            PdfConformance.PdfA2b => (2, "B"),
            PdfConformance.PdfA2u => (2, "U"),
            PdfConformance.PdfA3b => (3, "B"),
            PdfConformance.PdfA3u => (3, "U"),
            PdfConformance.PdfA2a => (2, "A"),
            PdfConformance.PdfA3a => (3, "A"),
            _ => throw new ArgumentOutOfRangeException(nameof(conformance), conformance, "Unknown PDF/A conformance level.")
        };

        /// <summary>
        /// The caller's properties, one description per namespace, and the PDF/A extension schema that describes them
        /// (ISO 19005-2 section 6.6.2.3.3: a bag of schemas, each with its namespace URI, prefix and a sequence of
        /// properties with name, value type, category and description).
        /// </summary>
        private static void WriteCustomProperties(StringBuilder xml, IReadOnlyList<XmpProperty> properties, bool describeUA)
        {
            if (properties.Count > 0 || describeUA)
                WriteCustomProperties(xml, properties.Count > 0 ? GroupSchemas(properties) : [], describeUA);
        }

        /// <summary>
        /// The caller's properties grouped by namespace, in the order of first use. Throws when a prefix stands for two
        /// namespaces, a namespace has two prefixes, or a property is given twice; the canvas calls it before the first
        /// page, so a mistake fails early.
        /// </summary>
        internal static List<(string Namespace, string Prefix, string Description, List<XmpProperty> Properties)> GroupSchemas(IReadOnlyList<XmpProperty> properties)
        {
            var schemas = new List<(string Namespace, string Prefix, string Description, List<XmpProperty> Properties)>();

            foreach (var property in properties)
            {
                var index = schemas.FindIndex(x => x.Namespace == property.NamespaceUri);

                if (index < 0)
                {
                    if (schemas.Any(x => x.Prefix == property.Prefix))
                        throw new InvalidOperationException($"The XMP prefix '{property.Prefix}' is used for two namespaces; give each namespace its own prefix.");

                    schemas.Add((property.NamespaceUri, property.Prefix, string.Empty, []));
                    index = schemas.Count - 1;
                }

                var schema = schemas[index];

                if (schema.Prefix != property.Prefix)
                    throw new InvalidOperationException($"The XMP namespace '{property.NamespaceUri}' is used with the prefixes '{schema.Prefix}' and '{property.Prefix}'; use one prefix.");

                if (schema.Properties.Any(x => x.Name == property.Name))
                    throw new InvalidOperationException($"The XMP property '{property.Prefix}:{property.Name}' is given twice.");

                if (schema.Description.Length == 0 && !string.IsNullOrWhiteSpace(property.SchemaDescription))
                    schemas[index] = schema with { Description = property.SchemaDescription };

                schema.Properties.Add(property);
            }

            return schemas;
        }

        private static void WriteCustomProperties(StringBuilder xml, List<(string Namespace, string Prefix, string Description, List<XmpProperty> Properties)> schemas, bool describeUA)
        {
            xml.Append("<rdf:Description rdf:about=\"\" xmlns:pdfaExtension=\"").Append(PdfAExtensionNamespace)
                .Append("\" xmlns:pdfaSchema=\"").Append(PdfASchemaNamespace)
                .Append("\" xmlns:pdfaProperty=\"").Append(PdfAPropertyNamespace).Append("\">\n");
            xml.Append("<pdfaExtension:schemas>\n<rdf:Bag>\n");

            if (describeUA)
            {
                xml.Append("<rdf:li rdf:parseType=\"Resource\">\n");
                Simple(xml, "pdfaSchema:schema", "PDF/UA Universal Accessibility Schema");
                Simple(xml, "pdfaSchema:namespaceURI", PdfUAIdNamespace);
                Simple(xml, "pdfaSchema:prefix", "pdfuaid");
                xml.Append("<pdfaSchema:property>\n<rdf:Seq>\n<rdf:li rdf:parseType=\"Resource\">\n");
                Simple(xml, "pdfaProperty:name", "part");
                Simple(xml, "pdfaProperty:valueType", "Integer");
                Simple(xml, "pdfaProperty:category", "internal");
                Simple(xml, "pdfaProperty:description", "Indicates, which part of ISO 14289 standard is followed");
                xml.Append("</rdf:li>\n</rdf:Seq>\n</pdfaSchema:property>\n</rdf:li>\n");
            }

            foreach (var schema in schemas)
            {
                xml.Append("<rdf:li rdf:parseType=\"Resource\">\n");
                Simple(xml, "pdfaSchema:schema", schema.Description.Length > 0 ? schema.Description : schema.Namespace);
                Simple(xml, "pdfaSchema:namespaceURI", schema.Namespace);
                Simple(xml, "pdfaSchema:prefix", schema.Prefix);
                xml.Append("<pdfaSchema:property>\n<rdf:Seq>\n");

                foreach (var property in schema.Properties)
                {
                    xml.Append("<rdf:li rdf:parseType=\"Resource\">\n");
                    Simple(xml, "pdfaProperty:name", property.Name);
                    Simple(xml, "pdfaProperty:valueType", "Text");
                    Simple(xml, "pdfaProperty:category", "external");
                    Simple(xml, "pdfaProperty:description", string.IsNullOrWhiteSpace(property.Description) ? property.Name : property.Description);
                    xml.Append("</rdf:li>\n");
                }

                xml.Append("</rdf:Seq>\n</pdfaSchema:property>\n");
                xml.Append("</rdf:li>\n");
            }

            xml.Append("</rdf:Bag>\n</pdfaExtension:schemas>\n");
            EndDescription(xml);

            foreach (var schema in schemas)
            {
                BeginDescription(xml, schema.Prefix, schema.Namespace);
                foreach (var property in schema.Properties)
                    Simple(xml, schema.Prefix + ":" + property.Name, CleanText(property.Value) ?? string.Empty);
                EndDescription(xml);
            }
        }

        private static void BeginDescription(StringBuilder xml, string prefix, string namespaceUri)
        {
            Escape(xml.Append("<rdf:Description rdf:about=\"\" xmlns:").Append(prefix).Append("=\""), namespaceUri, attribute: true).Append("\">\n");
        }

        private static void EndDescription(StringBuilder xml) => xml.Append("</rdf:Description>\n");

        private static void Simple(StringBuilder xml, string name, string value)
        {
            Escape(xml.Append('<').Append(name).Append('>'), value).Append("</").Append(name).Append(">\n");
        }

        private static void LanguageAlternative(StringBuilder xml, string name, string value)
        {
            Escape(xml.Append('<').Append(name).Append("><rdf:Alt><rdf:li xml:lang=\"x-default\">"), value)
                .Append("</rdf:li></rdf:Alt></").Append(name).Append(">\n");
        }

        /// <summary>
        /// An XMP date (XMP Part 1, 8.2.1.1, after ISO 8601): <c>YYYY-MM-DDThh:mm:ss</c> and the offset as <c>+hh:mm</c>,
        /// the same instant and offset as the Info dictionary's <c>D:YYYYMMDDHHmmSS+HH'mm'</c>.
        /// </summary>
        internal static string FormatDate(DateTimeOffset value)
        {
            var offset = value.Offset;
            var sign = offset < TimeSpan.Zero ? '-' : '+';
            var absolute = offset.Duration();

            return string.Create(CultureInfo.InvariantCulture,
                $"{value:yyyy-MM-ddTHH:mm:ss}{sign}{absolute.Hours:00}:{absolute.Minutes:00}");
        }

        /// <summary>
        /// Metadata text without the characters XML 1.0 cannot hold (control characters other than tab, line feed and
        /// carriage return, unpaired surrogates, U+FFFE and U+FFFF), or null when nothing but whitespace is left. Used for
        /// the Info dictionary as well, so both stay equal.
        /// </summary>
        internal static string? CleanText(string? value)
        {
            if (string.IsNullOrEmpty(value))
                return null;

            StringBuilder? clean = null;

            for (var i = 0; i < value.Length; i++)
            {
                var c = value[i];
                var length = 1;
                bool valid;

                if (char.IsHighSurrogate(c) && i + 1 < value.Length && char.IsLowSurrogate(value[i + 1]))
                {
                    valid = true;
                    length = 2;
                }
                else
                {
                    valid = c is '\t' or '\n' or '\r' || (c >= 0x20 && !char.IsSurrogate(c) && c != '￾' && c != '￿');
                }

                if (!valid)
                    clean ??= new StringBuilder(value, 0, i, value.Length);
                else
                    clean?.Append(value, i, length);

                i += length - 1;
            }

            // a value of only whitespace says nothing: neither an empty dc:title nor an empty /Title entry is written
            var result = clean?.ToString() ?? value;
            return string.IsNullOrWhiteSpace(result) ? null : result;
        }

        /// <summary>Appends <paramref name="value"/> as XML character data (or an attribute value) and returns the builder.</summary>
        private static StringBuilder Escape(StringBuilder xml, string value, bool attribute = false)
        {
            foreach (var c in value)
            {
                switch (c)
                {
                    case '&': xml.Append("&amp;"); break;
                    case '<': xml.Append("&lt;"); break;
                    case '>': xml.Append("&gt;"); break;
                    case '"' when attribute: xml.Append("&quot;"); break;
                    // a parser turns a raw CR (and CR LF) into LF; the reference keeps the value equal to the Info entry
                    case '\r': xml.Append("&#xD;"); break;
                    default: xml.Append(c); break;
                }
            }

            return xml;
        }
    }
}
