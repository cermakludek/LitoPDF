#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;
using AwesomeAssertions;
using LitoPDF.Drawing;
using LitoPDF.Fluent;
using LitoPDF.Helpers;
using LitoPDF.Infrastructure;
using LitoPDF.Pdf.Metadata;
using NUnit.Framework;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Tokens;

namespace LitoPDF.UnitTests.Pdf
{
    /// <summary>
    /// Attachments of LitoPDF's own writer (WI-07357): embedded file streams, file specifications, the EmbeddedFiles name
    /// tree and the catalog's /AF, read back from the PDF; the conformance rules (PDF/A-2 refuses attachments, e-invoices
    /// need PDF/A-3); the Factur-X and ISDOC.PDF profiles. veraPDF and Mustang check the golden e-invoices in
    /// scripts/validate-pdfs.ps1.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public class AttachmentTests
    {
        private static readonly DateTime Created = new(2026, 12, 10, 9, 30, 0, DateTimeKind.Utc);
        private static readonly DateTime Modified = new(2026, 12, 10, 11, 45, 0, DateTimeKind.Utc);
        private static readonly XNamespace Rdf = XmpPacket.RdfNamespace;
        private static readonly XNamespace PdfASchema = XmpPacket.PdfASchemaNamespace;
        private static readonly XNamespace PdfAProperty = XmpPacket.PdfAPropertyNamespace;
        private static readonly XNamespace Fx = EInvoiceExtensions.FacturXNamespace;

        private static readonly byte[] Csv = Encoding.UTF8.GetBytes("kód;částka\nA-1;1250,50\nB-2;99,00\n");
        private static readonly byte[] Json = Encoding.UTF8.GetBytes("{\"invoice\":\"FV-2026-0042\"}");

        private static DocumentMetadata Metadata(PdfConformance conformance) => new()
        {
            Title = "Faktura FV-2026-0042",
            CreationDate = Created,
            ModifiedDate = Modified,
            Language = "cs-CZ",
            PdfConformance = conformance,
        };

        private static Document TextDocument(DocumentMetadata metadata) =>
            Document.Create(d => d.Page(p =>
            {
                p.Size(PageSizes.A5);
                p.Margin(20);
                p.Content().Text("Faktura s přílohami");
            })).WithMetadata(metadata);

        #region Structure

        [Test]
        public void Attachments_AreWrittenAndReadBack()
        {
            var metadata = Metadata(PdfConformance.PdfA3u)
                .Attach("zz-data.json", Json, "application/json", AttachmentRelationship.Data)
                .Attach("Příloha č. 1.csv", Csv, "text/csv", AttachmentRelationship.Supplement, "Rozpis položek",
                    creationDate: new DateTime(2026, 11, 30, 8, 0, 0, DateTimeKind.Utc), modifiedDate: new DateTime(2026, 12, 1, 16, 15, 0, DateTimeKind.Utc));

            var pdf = PdfWriterScope.GenerateWithLitoPdf(TextDocument(metadata));
            PdfWriterScope.Keep("attachments-pdfa3u", pdf);
            PdfFileChecks.CheckCrossReferenceTable(pdf);

            using var document = PdfDocument.Open(pdf);
            var catalog = document.Structure.Catalog.CatalogDictionary;

            // /AF: the file specifications in the caller's order
            var associated = ((ArrayToken)catalog.Data["AF"]).Data.Cast<IndirectReferenceToken>().ToList();
            associated.Should().HaveCount(2);
            var json = Dictionary(document, associated[0]);
            var csv = Dictionary(document, associated[1]);

            // the name tree: keys sorted by their text ("P" before "z"), not by the bytes of their encoding (a UTF-16BE key
            // starts with FE FF), as readers such as qpdf compare them
            var names = (DictionaryToken)catalog.Data["Names"];
            var tree = Dictionary(document, (IndirectReferenceToken)names.Data["EmbeddedFiles"]);
            var entries = ((ArrayToken)tree.Data["Names"]).Data;
            entries.Should().HaveCount(4);
            TextOf(entries[0]).Should().Be("Příloha č. 1.csv");
            ((IndirectReferenceToken)entries[1]).Data.Should().Be(associated[1].Data);
            TextOf(entries[2]).Should().Be("zz-data.json");
            ((IndirectReferenceToken)entries[3]).Data.Should().Be(associated[0].Data);

            // the file specification
            Name(csv, "Type").Should().Be("Filespec");
            Text(csv, "F").Should().Be("Příloha č. 1.csv");
            Text(csv, "UF").Should().Be("Příloha č. 1.csv");
            Text(csv, "Desc").Should().Be("Rozpis položek");
            Name(csv, "AFRelationship").Should().Be("Supplement");
            Name(json, "AFRelationship").Should().Be("Data");
            json.Data.Should().NotContainKey("Desc");

            // the embedded file stream: both EF entries point at it
            var ef = (DictionaryToken)csv.Data["EF"];
            ((IndirectReferenceToken)ef.Data["F"]).Data.Should().Be(((IndirectReferenceToken)ef.Data["UF"]).Data);
            var stream = (StreamToken)document.Structure.GetObject(((IndirectReferenceToken)ef.Data["F"]).Data).Data;
            Name(stream.StreamDictionary, "Type").Should().Be("EmbeddedFile");
            Name(stream.StreamDictionary, "Subtype").Should().Be("text/csv");
            Inflate(stream.Data.ToArray()).Should().Equal(Csv);

            var parameters = (DictionaryToken)stream.StreamDictionary.Data["Params"];
            ((NumericToken)parameters.Data["Size"]).Int.Should().Be(Csv.Length);
            ((HexToken)parameters.Data["CheckSum"]).Bytes.ToArray().Should().Equal(MD5.HashData(Csv));
            Text(parameters, "CreationDate").Should().Be("D:20261130080000+00'00'");
            Text(parameters, "ModDate").Should().Be("D:20261201161500+00'00'");

            // the raw media type name: "/" is escaped (ISO 32000-1 section 7.3.5)
            Encoding.Latin1.GetString(pdf).Should().Contain("/Subtype /text#2Fcsv").And.Contain("/Subtype /application#2Fjson");

            // what a reader sees
            document.Advanced.TryGetEmbeddedFiles(out var files).Should().BeTrue();
            files!.Select(x => x.Name).Should().Equal("Příloha č. 1.csv", "zz-data.json");
            files!.Single(x => x.Name == "Příloha č. 1.csv").Bytes.ToArray().Should().Equal(Csv);
            files!.Single(x => x.Name == "zz-data.json").Bytes.ToArray().Should().Equal(Json);
        }

        [Test]
        public void Attachment_DatesDefaultToTheDocumentDates()
        {
            var pdf = PdfWriterScope.GenerateWithLitoPdf(TextDocument(Metadata(PdfConformance.None).Attach("data.json", Json, "application/json")));

            using var document = PdfDocument.Open(pdf);
            var parameters = (DictionaryToken)EmbeddedFileStream(document, 0).StreamDictionary.Data["Params"];
            Text(parameters, "CreationDate").Should().Be("D:20261210093000+00'00'");
            Text(parameters, "ModDate").Should().Be("D:20261210114500+00'00'");
            Name(FileSpecification(document, 0), "AFRelationship").Should().Be("Unspecified");
        }

        [Test]
        public void Attachments_AreUncompressedWithCompressionNone_AndDeterministic()
        {
            DocumentMetadata Create()
            {
                var metadata = Metadata(PdfConformance.PdfA3b).Attach("data.csv", Csv, "text/csv", AttachmentRelationship.Source);
                metadata.Compression = PdfCompression.None;
                return metadata;
            }

            var first = PdfWriterScope.GenerateWithLitoPdf(TextDocument(Create()));
            var second = PdfWriterScope.GenerateWithLitoPdf(TextDocument(Create()));

            first.Should().Equal(second, "the same document with the same attachments gives the same bytes");

            using var document = PdfDocument.Open(first);
            var stream = EmbeddedFileStream(document, 0);
            stream.StreamDictionary.Data.Should().NotContainKey("Filter");
            stream.Data.ToArray().Should().Equal(Csv);
        }

        [Test]
        public void DocumentWithoutAttachments_HasNoAssociatedFiles()
        {
            var pdf = PdfWriterScope.GenerateWithLitoPdf(TextDocument(Metadata(PdfConformance.PdfA3u)));

            using var document = PdfDocument.Open(pdf);
            document.Structure.Catalog.CatalogDictionary.Data.Should().NotContainKey("AF").And.NotContainKey("Names");
        }

        #endregion

        #region Rules

        [TestCase(PdfConformance.PdfA2b)]
        [TestCase(PdfConformance.PdfA2u)]
        [TestCase(PdfConformance.PdfA2a)]
        public void PdfA2_WithAnAttachment_IsRefused(PdfConformance conformance)
        {
            var metadata = Metadata(conformance).Attach("data.csv", Csv, "text/csv");

            var act = () => PdfWriterScope.GenerateWithLitoPdf(TextDocument(metadata));

            act.Should().Throw<InvalidOperationException>().WithMessage("*PDF/A-2*PDF/A-3*");
        }

        [Test]
        public void PdfAFlag_MeansPdfA2b_AndRefusesAttachments()
        {
            var metadata = Metadata(PdfConformance.None).Attach("data.csv", Csv, "text/csv");
            metadata.PdfA = true;

            var act = () => PdfWriterScope.GenerateWithLitoPdf(TextDocument(metadata));

            act.Should().Throw<InvalidOperationException>().WithMessage("*PDF/A-2*");
        }

        [Test]
        public void DuplicateFileNames_AreRefused()
        {
            var metadata = Metadata(PdfConformance.PdfA3u)
                .Attach("data.csv", Csv, "text/csv")
                .Attach("data.csv", Json, "application/json");

            var act = () => PdfWriterScope.GenerateWithLitoPdf(TextDocument(metadata));

            act.Should().Throw<InvalidOperationException>().WithMessage("*'data.csv'*unique*");
        }

        [Test]
        public void SkiaWriter_RefusesAttachments()
        {
            var metadata = Metadata(PdfConformance.None).Attach("data.csv", Csv, "text/csv");
            using var _ = PdfWriterScope.Use(PdfWriter.Skia);

            var act = () => TextDocument(metadata).GeneratePdf();

            act.Should().Throw<NotSupportedException>().WithMessage("*attachments*");
        }

        [TestCase("")]
        [TestCase("folder/data.csv")]
        [TestCase("folder\\data.csv")]
        [TestCase("line\nbreak.csv")]
        public void InvalidFileName_IsRefused(string fileName)
        {
            var act = () => new DocumentAttachment(fileName, Csv, "text/csv");

            act.Should().Throw<ArgumentException>();
        }

        [TestCase("")]
        [TestCase("text")]
        [TestCase("text/")]
        [TestCase("text/csv; charset=utf-8")]
        public void InvalidMediaType_IsRefused(string mimeType)
        {
            var act = () => new DocumentAttachment("data.csv", Csv, mimeType);

            act.Should().Throw<ArgumentException>();
        }

        [Test]
        public void Content_IsCopied()
        {
            var bytes = (byte[])Csv.Clone();
            var attachment = new DocumentAttachment("data.csv", bytes, "text/csv");
            bytes[0] = (byte)'X';

            attachment.Content.ToArray().Should().Equal(Csv);
        }

        #endregion

        #region Factur-X

        internal static byte[] CrossIndustryInvoice(string guideline) => Encoding.UTF8.GetBytes(
            "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n" +
            "<rsm:CrossIndustryInvoice xmlns:rsm=\"urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100\" " +
            "xmlns:ram=\"urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100\">" +
            "<rsm:ExchangedDocumentContext><ram:GuidelineSpecifiedDocumentContextParameter><ram:ID>" + guideline +
            "</ram:ID></ram:GuidelineSpecifiedDocumentContextParameter></rsm:ExchangedDocumentContext>" +
            "</rsm:CrossIndustryInvoice>");

        [TestCase(FacturXProfile.Minimum, "urn:factur-x.eu:1p0:minimum", "MINIMUM", "Data")]
        [TestCase(FacturXProfile.BasicWl, "urn:factur-x.eu:1p0:basicwl", "BASIC WL", "Data")]
        [TestCase(FacturXProfile.Basic, "urn:cen.eu:en16931:2017#compliant#urn:factur-x.eu:1p0:basic", "BASIC", "Alternative")]
        [TestCase(FacturXProfile.En16931, "urn:cen.eu:en16931:2017", "EN 16931", "Alternative")]
        [TestCase(FacturXProfile.Extended, "urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended", "EXTENDED", "Alternative")]
        public void FacturX_EmbedsTheXmlAndDescribesItInXmp(FacturXProfile profile, string guideline, string level, string relationship)
        {
            var xml = CrossIndustryInvoice(guideline);
            var pdf = PdfWriterScope.GenerateWithLitoPdf(TextDocument(Metadata(PdfConformance.PdfA3u).AttachFacturX(xml, profile)));

            using var document = PdfDocument.Open(pdf);
            var specification = FileSpecification(document, 0);
            Text(specification, "F").Should().Be("factur-x.xml");
            Text(specification, "UF").Should().Be("factur-x.xml");
            Name(specification, "AFRelationship").Should().Be(relationship);
            Name(EmbeddedFileStream(document, 0).StreamDictionary, "Subtype").Should().Be("text/xml");
            document.Advanced.TryGetEmbeddedFiles(out var files).Should().BeTrue();
            files!.Single().Bytes.ToArray().Should().Equal(xml);

            var xmp = Xmp(document);
            xmp.Descendants(Fx + "DocumentType").Single().Value.Should().Be("INVOICE");
            xmp.Descendants(Fx + "DocumentFileName").Single().Value.Should().Be("factur-x.xml");
            xmp.Descendants(Fx + "Version").Single().Value.Should().Be("1.0");
            xmp.Descendants(Fx + "ConformanceLevel").Single().Value.Should().Be(level);

            // the PDF/A extension schema of the fx: namespace (Factur-X 1.0.07, section 6.3.1)
            var schema = xmp.Descendants(PdfASchema + "namespaceURI").Single(x => x.Value == EInvoiceExtensions.FacturXNamespace).Parent!;
            schema.Element(PdfASchema + "prefix")!.Value.Should().Be("fx");
            schema.Element(PdfASchema + "schema")!.Value.Should().Be("Factur-X PDFA Extension Schema");
            schema.Descendants(PdfAProperty + "name").Select(x => x.Value).Should().Equal("DocumentType", "DocumentFileName", "Version", "ConformanceLevel");
            schema.Descendants(PdfAProperty + "valueType").Select(x => x.Value).Should().AllBe("Text");
            schema.Descendants(PdfAProperty + "category").Select(x => x.Value).Should().AllBe("external");
        }

        [Test]
        public void FacturX_XRechnung_IsEmbeddedAsXrechnungXml_WithItsVersion()
        {
            var xml = CrossIndustryInvoice("urn:cen.eu:en16931:2017#compliant#urn:xeinkauf.de:kosit:xrechnung_3.0");
            var pdf = PdfWriterScope.GenerateWithLitoPdf(TextDocument(Metadata(PdfConformance.PdfA3b).AttachFacturX(xml, FacturXProfile.XRechnung)));

            using var document = PdfDocument.Open(pdf);
            Text(FileSpecification(document, 0), "F").Should().Be("xrechnung.xml");
            Name(FileSpecification(document, 0), "AFRelationship").Should().Be("Alternative");
            var xmp = Xmp(document);
            xmp.Descendants(Fx + "DocumentFileName").Single().Value.Should().Be("xrechnung.xml");
            xmp.Descendants(Fx + "Version").Single().Value.Should().Be("3p0");
            xmp.Descendants(Fx + "ConformanceLevel").Single().Value.Should().Be("XRECHNUNG");
        }

        [Test]
        public void FacturX_SourceRelationship_IsAllowedForEn16931()
        {
            var metadata = Metadata(PdfConformance.PdfA3u).AttachFacturX(CrossIndustryInvoice("urn:cen.eu:en16931:2017"), FacturXProfile.En16931, AttachmentRelationship.Source);

            metadata.Attachments.Single().Relationship.Should().Be(AttachmentRelationship.Source);
        }

        [TestCase(FacturXProfile.Minimum, "urn:factur-x.eu:1p0:minimum", AttachmentRelationship.Alternative)]
        [TestCase(FacturXProfile.BasicWl, "urn:factur-x.eu:1p0:basicwl", AttachmentRelationship.Source)]
        [TestCase(FacturXProfile.En16931, "urn:cen.eu:en16931:2017", AttachmentRelationship.Supplement)]
        [TestCase(FacturXProfile.XRechnung, "urn:cen.eu:en16931:2017#compliant#urn:xeinkauf.de:kosit:xrechnung_3.0", AttachmentRelationship.Data)]
        public void FacturX_RelationshipOutsideTheProfileTable_IsRefused(FacturXProfile profile, string guideline, AttachmentRelationship relationship)
        {
            var act = () => Metadata(PdfConformance.PdfA3u).AttachFacturX(CrossIndustryInvoice(guideline), profile, relationship);

            act.Should().Throw<ArgumentException>().WithMessage("*relationship*");
        }

        [Test]
        public void FacturX_GuidelineOfAnotherProfile_IsRefused()
        {
            var act = () => Metadata(PdfConformance.PdfA3u).AttachFacturX(CrossIndustryInvoice("urn:factur-x.eu:1p0:minimum"), FacturXProfile.En16931);

            act.Should().Throw<ArgumentException>().WithMessage("*guideline*urn:factur-x.eu:1p0:minimum*EN 16931*");
        }

        [TestCase("<Invoice xmlns=\"urn:oasis:names:specification:ubl:schema:xsd:Invoice-2\"/>")]
        [TestCase("<rsm:CrossIndustryInvoice xmlns:rsm=\"urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100\"/>")]
        [TestCase("not xml")]
        public void FacturX_XmlThatIsNotACrossIndustryInvoiceWithAGuideline_IsRefused(string xml)
        {
            var act = () => Metadata(PdfConformance.PdfA3u).AttachFacturX(Encoding.UTF8.GetBytes(xml), FacturXProfile.En16931);

            act.Should().Throw<ArgumentException>();
        }

        [TestCase(PdfConformance.None)]
        [TestCase(PdfConformance.PdfA2u)]
        public void FacturX_WithoutPdfA3_IsRefused(PdfConformance conformance)
        {
            var metadata = Metadata(conformance).AttachFacturX(CrossIndustryInvoice("urn:cen.eu:en16931:2017"), FacturXProfile.En16931);

            var act = () => PdfWriterScope.GenerateWithLitoPdf(TextDocument(metadata));

            act.Should().Throw<InvalidOperationException>().WithMessage("*PDF/A-*");
        }

        #endregion

        #region ISDOC.PDF

        internal static byte[] Isdoc(string version = "6.0.2", string root = "Invoice") => Encoding.UTF8.GetBytes(
            "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n" +
            $"<{root} xmlns=\"http://isdoc.cz/namespace/2013\" version=\"{version}\"><DocumentType>1</DocumentType><ID>FV-2026-0042</ID></{root}>");

        [TestCase(AttachmentRelationship.Alternative)]
        [TestCase(AttachmentRelationship.Source)]
        public void Isdoc_IsEmbeddedAsInvoiceIsdoc(AttachmentRelationship relationship)
        {
            var xml = Isdoc();
            var pdf = PdfWriterScope.GenerateWithLitoPdf(TextDocument(Metadata(PdfConformance.PdfA3u).AttachIsdoc(xml, relationship)));

            using var document = PdfDocument.Open(pdf);
            var specification = FileSpecification(document, 0);
            Text(specification, "F").Should().Be("invoice.isdoc");
            Text(specification, "UF").Should().Be("invoice.isdoc");
            Name(specification, "AFRelationship").Should().Be(relationship.ToString());
            Name(EmbeddedFileStream(document, 0).StreamDictionary, "Subtype").Should().Be("text/xml");
            document.Advanced.TryGetEmbeddedFiles(out var files).Should().BeTrue();
            files!.Single().Bytes.ToArray().Should().Equal(xml);
        }

        [Test]
        public void Isdoc_WithPublicAdministrationMetadataAndASupplement()
        {
            var metadata = Metadata(PdfConformance.PdfA3u)
                .AttachIsdoc(Isdoc())
                .AttachIsdocPublicAdministrationMetadata(Encoding.UTF8.GetBytes("<metadata/>"))
                .Attach("OBCHODNI_PODMINKY.PDF", Encoding.ASCII.GetBytes("%PDF-1.7"), "application/pdf", AttachmentRelationship.Supplement);

            var pdf = PdfWriterScope.GenerateWithLitoPdf(TextDocument(metadata));

            using var document = PdfDocument.Open(pdf);
            document.Advanced.TryGetEmbeddedFiles(out var files).Should().BeTrue();
            files!.Select(x => x.Name).Should().Equal(["OBCHODNI_PODMINKY.PDF", "invoice.isdoc", "metadata-invoice-nsessl.xml"], "the name tree is sorted by bytes");
            Name(FileSpecification(document, 1), "AFRelationship").Should().Be("Supplement");
        }

        [TestCase(AttachmentRelationship.Data)]
        [TestCase(AttachmentRelationship.Supplement)]
        [TestCase(AttachmentRelationship.Unspecified)]
        public void Isdoc_OtherRelationship_IsRefused(AttachmentRelationship relationship)
        {
            var act = () => Metadata(PdfConformance.PdfA3u).AttachIsdoc(Isdoc(), relationship);

            act.Should().Throw<ArgumentException>().WithMessage("*Source or Alternative*");
        }

        [Test]
        public void Isdoc_NotIsdoc_OldVersion_OrNotUtf8_IsRefused()
        {
            var metadata = Metadata(PdfConformance.PdfA3u);

            metadata.Invoking(x => x.AttachIsdoc(Encoding.UTF8.GetBytes("<Invoice xmlns=\"urn:other\" version=\"6.0.2\"/>")))
                .Should().Throw<ArgumentException>().WithMessage("*not an ISDOC document*");
            metadata.Invoking(x => x.AttachIsdoc(Isdoc(version: "5.2")))
                .Should().Throw<ArgumentException>().WithMessage("*version '5.2'*");
            metadata.Invoking(x => x.AttachIsdoc(Encoding.Latin1.GetBytes("<?xml version=\"1.0\" encoding=\"ISO-8859-1\"?><Invoice xmlns=\"http://isdoc.cz/namespace/2013\" version=\"6.0.2\"><Note>é</Note></Invoice>")))
                .Should().Throw<ArgumentException>().WithMessage("*UTF-8*");
            metadata.Attachments.Should().BeEmpty();
        }

        [Test]
        public void Isdoc_CommonDocument_IsAccepted()
        {
            Metadata(PdfConformance.PdfA3u).AttachIsdoc(Isdoc(root: "CommonDocument")).Attachments.Should().ContainSingle();
        }

        [TestCase(PdfConformance.None)]
        [TestCase(PdfConformance.PdfA2b)]
        public void Isdoc_WithoutPdfA3_IsRefused(PdfConformance conformance)
        {
            var metadata = Metadata(conformance).AttachIsdoc(Isdoc());

            var act = () => PdfWriterScope.GenerateWithLitoPdf(TextDocument(metadata));

            act.Should().Throw<InvalidOperationException>().WithMessage("*PDF/A-*");
        }

        #endregion

        #region Tagged PDF (WI-07356)

        [Test]
        public void PdfA3aAndPdfUa1_CarryEInvoices_AndDescribeEveryFile()
        {
            var metadata = Metadata(PdfConformance.PdfA3a)
                .AttachIsdoc(Isdoc())
                .Attach("data.csv", Csv, "text/csv", AttachmentRelationship.Supplement);
            metadata.Language = "cs-CZ";
            metadata.Accessibility = PdfAccessibility.PdfUA1;

            var pdf = PdfWriterScope.GenerateWithLitoPdf(TextDocument(metadata));
            PdfWriterScope.Keep("attachments-pdfa3a-ua1", pdf);

            using var document = PdfDocument.Open(pdf);
            document.Structure.Catalog.CatalogDictionary.Data.Should().ContainKey("StructTreeRoot");
            Text(FileSpecification(document, 0), "Desc").Should().Be("ISDOC invoice");
            // ISO 14289-1 7.11 recommends /Desc: a tagged document falls back to the file name
            Text(FileSpecification(document, 1), "Desc").Should().Be("data.csv");
            document.Advanced.TryGetEmbeddedFiles(out var files).Should().BeTrue();
            files!.Select(x => x.Name).Should().Equal("data.csv", "invoice.isdoc");
        }

        [Test]
        public void FacturX_IsAcceptedWithPdfA3a()
        {
            var metadata = Metadata(PdfConformance.PdfA3a).AttachFacturX(CrossIndustryInvoice("urn:cen.eu:en16931:2017"), FacturXProfile.En16931);
            metadata.Language = "cs-CZ";

            var pdf = PdfWriterScope.GenerateWithLitoPdf(TextDocument(metadata));

            using var document = PdfDocument.Open(pdf);
            Text(FileSpecification(document, 0), "F").Should().Be("factur-x.xml");
        }

        #endregion

        #region Encryption (WI-07357)

        [Test]
        public void EncryptedDocument_EncryptsTheEmbeddedFiles_AndOpensWithTheUserPassword()
        {
            var metadata = Metadata(PdfConformance.None)
                .Attach("Příloha č. 1.csv", Csv, "text/csv", AttachmentRelationship.Supplement, "Rozpis položek – tajné")
                .Attach("data.json", Json, "application/json", AttachmentRelationship.Data);
            metadata.Compression = PdfCompression.None;
            metadata.Encryption = new PdfEncryption { UserPassword = "user", OwnerPassword = "owner" };

            var pdf = PdfWriterScope.GenerateWithLitoPdf(TextDocument(metadata));
            PdfWriterScope.Keep("attachments-encrypted.password-user", pdf);

            // uncompressed, yet neither the file contents nor the file names or descriptions appear in plain text
            var raw = Encoding.Latin1.GetString(pdf);
            raw.Should().Contain("/Encrypt");
            raw.Should().NotContain("FV-2026-0042").And.NotContain("A-1;1250").And.NotContain("data.json");
            pdf.AsSpan().IndexOf(Encoding.BigEndianUnicode.GetBytes("Rozpis")).Should().Be(-1);

            using var document = PdfDocument.Open(pdf, new ParsingOptions { UseLenientParsing = false, Password = "user" });
            document.Advanced.TryGetEmbeddedFiles(out var files).Should().BeTrue();
            files!.Select(x => x.Name).Should().Equal("Příloha č. 1.csv", "data.json");
            files!.Single(x => x.Name == "data.json").Bytes.ToArray().Should().Equal(Json);
            files!.Single(x => x.Name == "Příloha č. 1.csv").Bytes.ToArray().Should().Equal(Csv);
            Text(FileSpecification(document, 0), "Desc").Should().Be("Rozpis položek – tajné");
            Text(FileSpecification(document, 0), "UF").Should().Be("Příloha č. 1.csv");
        }

        #endregion

        #region Helpers

        private static DictionaryToken Dictionary(PdfDocument document, IndirectReferenceToken reference) =>
            (DictionaryToken)document.Structure.GetObject(reference.Data).Data;

        private static DictionaryToken FileSpecification(PdfDocument document, int index)
        {
            var associated = (ArrayToken)document.Structure.Catalog.CatalogDictionary.Data["AF"];
            return Dictionary(document, (IndirectReferenceToken)associated.Data[index]);
        }

        private static StreamToken EmbeddedFileStream(PdfDocument document, int index)
        {
            var ef = (DictionaryToken)FileSpecification(document, index).Data["EF"];
            return (StreamToken)document.Structure.GetObject(((IndirectReferenceToken)ef.Data["F"]).Data).Data;
        }

        private static string Name(DictionaryToken dictionary, string key) => ((NameToken)dictionary.Data[key]).Data;

        /// <summary>A text string: PDFDocEncoding/ASCII or UTF-16BE with the byte order mark.</summary>
        private static string Text(DictionaryToken dictionary, string key) => TextOf(dictionary.Data[key]);

        private static string TextOf(IToken token) => token switch
        {
            StringToken text => text.Data,
            HexToken hex when hex.Bytes.Length >= 2 && hex.Bytes[0] == 0xFE && hex.Bytes[1] == 0xFF =>
                Encoding.BigEndianUnicode.GetString(hex.Bytes[2..]),
            HexToken hex => Encoding.Latin1.GetString(hex.Bytes),
            var other => throw new InvalidOperationException($"{other} is not a string.")
        };

        private static XDocument Xmp(PdfDocument document)
        {
            var catalog = document.Structure.Catalog.CatalogDictionary;
            var stream = (StreamToken)document.Structure.GetObject(((IndirectReferenceToken)catalog.Data["Metadata"]).Data).Data;
            return XDocument.Parse(Encoding.UTF8.GetString(stream.Data.ToArray()).TrimStart('﻿'));
        }

        private static byte[] Inflate(byte[] data)
        {
            using var zlib = new ZLibStream(new MemoryStream(data), CompressionMode.Decompress);
            using var output = new MemoryStream();
            zlib.CopyTo(output);
            return output.ToArray();
        }

        #endregion
    }
}
