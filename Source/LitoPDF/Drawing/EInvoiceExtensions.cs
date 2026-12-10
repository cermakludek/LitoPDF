using System;
using System.IO;
using System.Text;
using System.Xml;

namespace LitoPDF.Drawing
{
    /// <summary>The profile (conformance level) of a Factur-X / ZUGFeRD 2 invoice (Factur-X 1.0.07, section 6.3.1).</summary>
    public enum FacturXProfile
    {
        /// <summary>MINIMUM: the minimum invoice data (not a complete invoice in every country); relationship Data.</summary>
        Minimum,

        /// <summary>BASIC WL: document-level data without lines; relationship Data.</summary>
        BasicWl,

        /// <summary>BASIC: a subset of EN 16931 with lines.</summary>
        Basic,

        /// <summary>EN 16931 (COMFORT): the core invoice of the European standard.</summary>
        En16931,

        /// <summary>EXTENDED: EN 16931 extended for more complex invoices.</summary>
        Extended,

        /// <summary>XRECHNUNG: the German CIUS of EN 16931 as reference profile; embedded as <c>xrechnung.xml</c>, relationship Alternative.</summary>
        XRechnung,
    }

    /// <summary>
    /// Hybrid e-invoices: the structured invoice embedded in a PDF/A-3 document as an associated file.
    /// <list type="bullet">
    /// <item><b>Factur-X / ZUGFeRD 2</b> (<see cref="AttachFacturX"/>): the UN/CEFACT CII XML as <c>factur-x.xml</c>
    /// (<c>xrechnung.xml</c> for XRECHNUNG), <c>text/xml</c>, and the <c>fx:</c> XMP extension schema that identifies the
    /// document as a Factur-X invoice (Factur-X 1.0.07, chapter 6).</item>
    /// <item><b>ISDOC.PDF</b> (<see cref="AttachIsdoc"/>): the Czech ISDOC invoice as <c>invoice.isdoc</c>,
    /// <c>text/xml</c> (ISDOC 6.0.2, section 3.2).</item>
    /// </list>
    /// Both need <see cref="DocumentMetadata.PdfConformance"/> PDF/A-3 (<see cref="PdfConformance.PdfA3a"/>,
    /// <see cref="PdfConformance.PdfA3b"/> or <see cref="PdfConformance.PdfA3u"/>); the writer refuses the document otherwise. LitoPDF checks that the XML is
    /// well-formed and of the right kind, not that it is valid against its schema or business rules: validate the XML
    /// where it is created.
    /// </summary>
    public static class EInvoiceExtensions
    {
        /// <summary>The namespace of the Factur-X XMP extension schema (the trailing <c>#</c> is required).</summary>
        public const string FacturXNamespace = "urn:factur-x:pdfa:CrossIndustryDocument:invoice:1p0#";

        /// <summary>The namespace of a UN/CEFACT Cross Industry Invoice (the root element <c>rsm:CrossIndustryInvoice</c>).</summary>
        public const string CrossIndustryInvoiceNamespace = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";

        /// <summary>The namespace of ISDOC 6 documents (the root element <c>Invoice</c> or <c>CommonDocument</c>).</summary>
        public const string IsdocNamespace = "http://isdoc.cz/namespace/2013";

        /// <summary>The name of the embedded ISDOC invoice in an ISDOC.PDF document (ISDOC 6.0.2, section 3.2).</summary>
        public const string IsdocFileName = "invoice.isdoc";

        /// <summary>The name of the public administration metadata in an ISDOC.PDF document (ISDOC 6.0.2, section 3.2).</summary>
        public const string IsdocPublicAdministrationMetadataFileName = "metadata-invoice-nsessl.xml";

        private const string FacturXPrefix = "fx";
        private const string RamNamespace = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
        private const string XRechnungGuidelinePrefix = "urn:cen.eu:en16931:2017#compliant#urn:xeinkauf.de:kosit:xrechnung_";

        /// <summary>
        /// Embeds a Factur-X / ZUGFeRD 2 invoice: <paramref name="crossIndustryInvoice"/> (UN/CEFACT CII XML) as
        /// <c>factur-x.xml</c> (<c>xrechnung.xml</c> for <see cref="FacturXProfile.XRechnung"/>) with the media type
        /// <c>text/xml</c>, associated with the document, and the XMP properties <c>fx:DocumentType</c> (INVOICE),
        /// <c>fx:DocumentFileName</c>, <c>fx:Version</c> and <c>fx:ConformanceLevel</c> with their PDF/A extension schema.
        /// </summary>
        /// <param name="metadata">The document metadata; its <see cref="DocumentMetadata.PdfConformance"/> must be PDF/A-3.</param>
        /// <param name="crossIndustryInvoice">The XML (UTF-8). Its guideline (<c>GuidelineSpecifiedDocumentContextParameter</c>) must belong to <paramref name="profile"/>.</param>
        /// <param name="profile">The Factur-X profile of the XML.</param>
        /// <param name="relationship">
        /// The relationship (Factur-X 1.0.07, section 6.2.2): MINIMUM and BASIC WL only <see cref="AttachmentRelationship.Data"/>,
        /// XRECHNUNG only <see cref="AttachmentRelationship.Alternative"/>, the others Alternative (required in Germany), Source
        /// or Data. Default: Data for MINIMUM and BASIC WL, Alternative otherwise.
        /// </param>
        /// <param name="modifiedDate">When the XML was last modified; default the modification date of the document.</param>
        /// <returns>The metadata, for chaining.</returns>
        public static DocumentMetadata AttachFacturX(this DocumentMetadata metadata, byte[] crossIndustryInvoice, FacturXProfile profile,
            AttachmentRelationship? relationship = null, DateTime? modifiedDate = null)
        {
            ArgumentNullException.ThrowIfNull(metadata);
            ArgumentNullException.ThrowIfNull(crossIndustryInvoice);

            if (!Enum.IsDefined(profile))
                throw new ArgumentOutOfRangeException(nameof(profile), profile, "Unknown Factur-X profile.");

            var withoutLines = profile is FacturXProfile.Minimum or FacturXProfile.BasicWl;
            var chosen = relationship ?? (withoutLines ? AttachmentRelationship.Data : AttachmentRelationship.Alternative);

            var allowed = profile switch
            {
                FacturXProfile.Minimum or FacturXProfile.BasicWl => chosen == AttachmentRelationship.Data,
                FacturXProfile.XRechnung => chosen == AttachmentRelationship.Alternative,
                _ => chosen is AttachmentRelationship.Alternative or AttachmentRelationship.Source or AttachmentRelationship.Data
            };

            if (!allowed)
                throw new ArgumentException($"Factur-X profile {ConformanceLevel(profile)} does not allow the relationship {chosen} (Factur-X 1.0.07, section 6.2.2).", nameof(relationship));

            var guideline = ReadCrossIndustryInvoiceGuideline(crossIndustryInvoice);
            var version = "1.0";

            if (profile == FacturXProfile.XRechnung)
            {
                // XRECHNUNG states the version of the XRechnung specification, e.g. "3p0" for xrechnung_3.0
                if (!guideline.StartsWith(XRechnungGuidelinePrefix, StringComparison.Ordinal))
                    throw new ArgumentException($"The guideline '{guideline}' of the XML is not an XRechnung guideline ({XRechnungGuidelinePrefix}…).", nameof(crossIndustryInvoice));

                var xrechnungVersion = guideline[XRechnungGuidelinePrefix.Length..].Split('#')[0];
                var parts = xrechnungVersion.Split('.');
                version = parts.Length >= 2 ? parts[0] + "p" + parts[1] : xrechnungVersion;
            }
            else if (guideline != Guideline(profile))
            {
                throw new ArgumentException($"The guideline '{guideline}' of the XML does not match the Factur-X profile {ConformanceLevel(profile)} ('{Guideline(profile)}').", nameof(crossIndustryInvoice));
            }

            var fileName = profile == FacturXProfile.XRechnung ? "xrechnung.xml" : "factur-x.xml";

            metadata.Attachments.Add(new DocumentAttachment(fileName, crossIndustryInvoice, "text/xml")
            {
                Relationship = chosen,
                Description = profile == FacturXProfile.XRechnung ? "XRechnung invoice" : "Factur-X invoice",
                ModifiedDate = modifiedDate,
                RequiredByProfile = "Factur-X",
            });

            const string schema = "Factur-X PDFA Extension Schema";
            metadata.XmpProperties.Add(FacturXProperty("DocumentType", "INVOICE", "The type of the hybrid document in capital letters, e.g. INVOICE or ORDER", schema));
            metadata.XmpProperties.Add(FacturXProperty("DocumentFileName", fileName, "The name of the embedded XML document", schema));
            metadata.XmpProperties.Add(FacturXProperty("Version", version, "The version of the standard applying to the embedded XML document", schema));
            metadata.XmpProperties.Add(FacturXProperty("ConformanceLevel", ConformanceLevel(profile), "The conformance level of the embedded XML document", schema));

            return metadata;
        }

        /// <summary>
        /// Embeds an ISDOC document (the Czech national e-invoice standard) for an ISDOC.PDF document (ISDOC 6.0.2,
        /// section 3.2): <paramref name="isdoc"/> as <c>invoice.isdoc</c> with the media type <c>text/xml</c>, associated
        /// with the document.
        /// </summary>
        /// <param name="metadata">The document metadata; its <see cref="DocumentMetadata.PdfConformance"/> must be PDF/A-3.</param>
        /// <param name="isdoc">The ISDOC XML, UTF-8 (section 3.1), with the root element <c>Invoice</c> or <c>CommonDocument</c> of version 6.</param>
        /// <param name="relationship">
        /// <see cref="AttachmentRelationship.Source"/> when the PDF was generated from the ISDOC document,
        /// <see cref="AttachmentRelationship.Alternative"/> (the default) when both were generated independently, e.g. from
        /// a database (section 3.2.1, table 1).
        /// </param>
        /// <param name="modifiedDate">When the ISDOC document was last modified; default the modification date of the document.</param>
        /// <returns>The metadata, for chaining.</returns>
        /// <remarks>
        /// ISDOC 6.0.2 asks for PDF/A-3a: set <see cref="DocumentMetadata.PdfConformance"/> to <see cref="PdfConformance.PdfA3a"/>
        /// (a tagged PDF; with <see cref="PdfAccessibility.PdfUA1"/> it is accessible as well).
        /// Further files the ISDOC document refers to (<c>Supplement</c>, <c>#ef=name</c>) are attached with
        /// <see cref="DocumentMetadata.Attach"/> and <see cref="AttachmentRelationship.Supplement"/>.
        /// </remarks>
        public static DocumentMetadata AttachIsdoc(this DocumentMetadata metadata, byte[] isdoc,
            AttachmentRelationship relationship = AttachmentRelationship.Alternative, DateTime? modifiedDate = null)
        {
            ArgumentNullException.ThrowIfNull(metadata);
            ArgumentNullException.ThrowIfNull(isdoc);

            if (relationship is not (AttachmentRelationship.Source or AttachmentRelationship.Alternative))
                throw new ArgumentException($"An ISDOC document is attached with the relationship Source or Alternative, not {relationship} (ISDOC 6.0.2, section 3.2.1).", nameof(relationship));

            var root = ReadRoot(isdoc, "ISDOC", requireUtf8: true);

            if (root.Namespace != IsdocNamespace || root.LocalName is not ("Invoice" or "CommonDocument"))
                throw new ArgumentException($"The XML is not an ISDOC document: its root element is '{{{root.Namespace}}}{root.LocalName}', not Invoice or CommonDocument in '{IsdocNamespace}'.", nameof(isdoc));

            if (root.Version == null || !root.Version.StartsWith("6.", StringComparison.Ordinal))
                throw new ArgumentException($"The ISDOC document has the version '{root.Version}'; ISDOC.PDF needs version 6.0.2 or a later 6.x.", nameof(isdoc));

            metadata.Attachments.Add(new DocumentAttachment(IsdocFileName, isdoc, "text/xml")
            {
                Relationship = relationship,
                Description = "ISDOC invoice",
                ModifiedDate = modifiedDate,
                RequiredByProfile = "ISDOC.PDF",
            });

            return metadata;
        }

        /// <summary>
        /// Embeds the metadata for the electronic records management of a public administration recipient
        /// (<c>metadata-invoice-nsessl.xml</c>, <c>text/xml</c>, relationship Supplement; ISDOC 6.0.2, section 3.2).
        /// </summary>
        /// <param name="metadata">The document metadata.</param>
        /// <param name="xml">The metadata XML as the national standard for records management requires it.</param>
        /// <param name="modifiedDate">When the XML was last modified; default the modification date of the document.</param>
        /// <returns>The metadata, for chaining.</returns>
        public static DocumentMetadata AttachIsdocPublicAdministrationMetadata(this DocumentMetadata metadata, byte[] xml, DateTime? modifiedDate = null)
        {
            ArgumentNullException.ThrowIfNull(metadata);
            ArgumentNullException.ThrowIfNull(xml);
            ReadRoot(xml, "public administration metadata", requireUtf8: false);

            metadata.Attachments.Add(new DocumentAttachment(IsdocPublicAdministrationMetadataFileName, xml, "text/xml")
            {
                Relationship = AttachmentRelationship.Supplement,
                Description = "Metadata for the records management of the public administration",
                ModifiedDate = modifiedDate,
                RequiredByProfile = "ISDOC.PDF",
            });

            return metadata;
        }

        /// <summary>The value of <c>fx:ConformanceLevel</c> (Factur-X 1.0.07, section 6.3.1).</summary>
        internal static string ConformanceLevel(FacturXProfile profile) => profile switch
        {
            FacturXProfile.Minimum => "MINIMUM",
            FacturXProfile.BasicWl => "BASIC WL",
            FacturXProfile.Basic => "BASIC",
            FacturXProfile.En16931 => "EN 16931",
            FacturXProfile.Extended => "EXTENDED",
            FacturXProfile.XRechnung => "XRECHNUNG",
            _ => throw new ArgumentOutOfRangeException(nameof(profile), profile, null)
        };

        /// <summary>The specification identifier (BT-24) of a Factur-X profile (Factur-X 1.0.07, chapter 7).</summary>
        internal static string Guideline(FacturXProfile profile) => profile switch
        {
            FacturXProfile.Minimum => "urn:factur-x.eu:1p0:minimum",
            FacturXProfile.BasicWl => "urn:factur-x.eu:1p0:basicwl",
            FacturXProfile.Basic => "urn:cen.eu:en16931:2017#compliant#urn:factur-x.eu:1p0:basic",
            FacturXProfile.En16931 => "urn:cen.eu:en16931:2017",
            FacturXProfile.Extended => "urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended",
            _ => throw new ArgumentOutOfRangeException(nameof(profile), profile, null)
        };

        private static XmpProperty FacturXProperty(string name, string value, string description, string schema) =>
            new(FacturXNamespace, FacturXPrefix, name, value) { Description = description, SchemaDescription = schema };

        /// <summary>
        /// The guideline of a Cross Industry Invoice:
        /// <c>rsm:ExchangedDocumentContext/ram:GuidelineSpecifiedDocumentContextParameter/ram:ID</c>.
        /// </summary>
        private static string ReadCrossIndustryInvoiceGuideline(byte[] xml)
        {
            var document = Load(xml, "Factur-X");
            var root = document.DocumentElement!;

            if (root.NamespaceURI != CrossIndustryInvoiceNamespace || root.LocalName != "CrossIndustryInvoice")
                throw new ArgumentException($"The XML is not a Cross Industry Invoice: its root element is '{{{root.NamespaceURI}}}{root.LocalName}', not CrossIndustryInvoice in '{CrossIndustryInvoiceNamespace}'.", nameof(xml));

            var namespaces = new XmlNamespaceManager(document.NameTable);
            namespaces.AddNamespace("rsm", CrossIndustryInvoiceNamespace);
            namespaces.AddNamespace("ram", RamNamespace);

            var guideline = root.SelectSingleNode("rsm:ExchangedDocumentContext/ram:GuidelineSpecifiedDocumentContextParameter/ram:ID", namespaces)?.InnerText.Trim();

            return string.IsNullOrEmpty(guideline)
                ? throw new ArgumentException("The Cross Industry Invoice has no guideline (ExchangedDocumentContext/GuidelineSpecifiedDocumentContextParameter/ID).", nameof(xml))
                : guideline;
        }

        private static (string Namespace, string LocalName, string? Version) ReadRoot(byte[] xml, string kind, bool requireUtf8)
        {
            if (requireUtf8)
            {
                try
                {
                    _ = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true).GetString(xml);
                }
                catch (DecoderFallbackException exception)
                {
                    throw new ArgumentException($"The {kind} XML is not UTF-8.", nameof(xml), exception);
                }
            }

            var document = Load(xml, kind);

            if (requireUtf8 && document.FirstChild is XmlDeclaration { Encoding: { Length: > 0 } encoding } &&
                !encoding.Equals("UTF-8", StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException($"The {kind} XML declares the encoding '{encoding}'; it must be UTF-8.", nameof(xml));
            }

            var root = document.DocumentElement!;
            return (root.NamespaceURI, root.LocalName, root.HasAttribute("version") ? root.GetAttribute("version") : null);
        }

        private static XmlDocument Load(byte[] xml, string kind)
        {
            // no DTD, no external resources: the XML comes from the caller and is only inspected
            var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null };
            var document = new XmlDocument { XmlResolver = null };

            try
            {
                using var stream = new MemoryStream(xml, writable: false);
                using var reader = XmlReader.Create(stream, settings);
                document.Load(reader);
            }
            catch (XmlException exception)
            {
                throw new ArgumentException($"The {kind} XML is not well-formed: {exception.Message}", nameof(xml), exception);
            }

            return document;
        }
    }
}
