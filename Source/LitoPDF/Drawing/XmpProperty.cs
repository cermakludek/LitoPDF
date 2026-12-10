using System;
using System.Xml;

namespace LitoPDF.Drawing
{
    /// <summary>
    /// A caller-defined property written into the XMP metadata of the PDF (<see cref="DocumentMetadata.XmpProperties"/>),
    /// e.g. the number of an invoice or the identifier of a business document. The value is a simple text property
    /// (XMP value type <c>Text</c>).
    /// </summary>
    /// <remarks>
    /// <para>Properties of one namespace form one XMP schema; every property of a namespace must use the same prefix.
    /// The writer also describes each such schema in a PDF/A extension schema (<c>pdfaExtension:schemas</c>,
    /// ISO 19005-2 section 6.6.2.3.3), which PDF/A requires for every property outside the predefined XMP schemas.</para>
    /// <para>The predefined namespaces (Dublin Core, XMP basic, Adobe PDF, PDF/A identification and extension, RDF, …) are
    /// reserved: the writer fills them from <see cref="DocumentMetadata"/>.</para>
    /// </remarks>
    public sealed class XmpProperty
    {
        /// <param name="namespaceUri">The schema namespace URI, by XMP convention ending with <c>/</c> or <c>#</c>, e.g. <c>https://example.com/ns/invoice/1.0/</c>.</param>
        /// <param name="prefix">The namespace prefix (an XML NCName), e.g. <c>inv</c>.</param>
        /// <param name="name">The property name (an XML NCName), e.g. <c>InvoiceNumber</c>.</param>
        /// <param name="value">The text value.</param>
        public XmpProperty(string namespaceUri, string prefix, string name, string value)
        {
            if (string.IsNullOrWhiteSpace(namespaceUri))
                throw new ArgumentException("The XMP namespace URI must not be empty.", nameof(namespaceUri));

            if (!Uri.TryCreate(namespaceUri, UriKind.Absolute, out _))
                throw new ArgumentException($"The XMP namespace URI '{namespaceUri}' is not an absolute URI.", nameof(namespaceUri));

            if (!IsNcName(prefix))
                throw new ArgumentException($"The XMP prefix '{prefix}' is not a valid XML name without a colon.", nameof(prefix));

            if (!IsNcName(name))
                throw new ArgumentException($"The XMP property name '{name}' is not a valid XML name without a colon.", nameof(name));

            if (Pdf.Metadata.XmpPacket.IsReservedPrefix(prefix))
                throw new ArgumentException($"The XMP prefix '{prefix}' is reserved for the metadata LitoPDF writes itself.", nameof(prefix));

            if (Pdf.Metadata.XmpPacket.IsReservedNamespace(namespaceUri))
                throw new ArgumentException($"The XMP namespace '{namespaceUri}' is reserved for the metadata LitoPDF writes itself.", nameof(namespaceUri));

            NamespaceUri = namespaceUri;
            Prefix = prefix;
            Name = name;
            Value = value ?? throw new ArgumentNullException(nameof(value));
        }

        /// <summary>The schema namespace URI.</summary>
        public string NamespaceUri { get; }

        /// <summary>The namespace prefix.</summary>
        public string Prefix { get; }

        /// <summary>The property name.</summary>
        public string Name { get; }

        /// <summary>The text value. Characters XML cannot hold (most control characters) are left out when written.</summary>
        public string Value { get; }

        /// <summary>What the property means, for the PDF/A extension schema description. Default: the property name.</summary>
        public string? Description { get; init; }

        /// <summary>
        /// What the schema (the namespace) is, for the PDF/A extension schema description. The first non-empty value among
        /// the properties of a namespace is used. Default: the namespace URI.
        /// </summary>
        public string? SchemaDescription { get; init; }

        private static bool IsNcName(string? value)
        {
            if (string.IsNullOrEmpty(value) || value.Contains(':'))
                return false;

            try
            {
                XmlConvert.VerifyNCName(value);
                return true;
            }
            catch (XmlException)
            {
                return false;
            }
        }
    }
}
