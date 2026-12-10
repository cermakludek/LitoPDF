using System.Globalization;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using LitoPDF.Drawing;
using LitoPDF.Fluent;
using LitoPDF.Helpers;
using LitoPDF.Infrastructure;

namespace LitoPDF.GoldenDocuments.Documents;

/// <summary>The structured format embedded in an <see cref="EInvoice"/>.</summary>
public enum EInvoiceFormat
{
    /// <summary>ISDOC.PDF: ISDOC 6.0.2 as <c>invoice.isdoc</c>.</summary>
    Isdoc,

    /// <summary>Factur-X 1.0 / ZUGFeRD 2, profile EN 16931: UN/CEFACT CII as <c>factur-x.xml</c>.</summary>
    FacturX,
}

/// <summary>
/// A tax invoice (faktura – daňový doklad) between two fictitious Czech companies, as a hybrid e-invoice: the visible
/// PDF/A-3 document and the same data as structured XML embedded in it (WI-07357). The page and the XML come from one
/// model (<see cref="EInvoiceData"/>), so they always agree. The document is PDF/A-3 by nature: PDF/A-3a and PDF/UA-1
/// (tagged, as ISDOC.PDF asks) unless the export asks for PDF/A-3b or 3u; PDF/A-2 cannot carry it
/// (<see cref="GoldenDocument.PdfA3Only"/>).
/// </summary>
/// <remarks>
/// With the SkiaSharp writer (only used for the rendering parity check of scripts/render-compare.ps1) the document has
/// no attachment and no PDF/A level, which that writer cannot produce; the pages are identical.
/// </remarks>
public sealed class EInvoice(EInvoiceFormat format) : IDocument
{
    public EInvoiceFormat Format { get; } = format;

    /// <summary>The embedded XML (UTF-8).</summary>
    public byte[] Xml => Format == EInvoiceFormat.Isdoc ? EInvoiceData.Isdoc() : EInvoiceData.CrossIndustryInvoice();

    public DocumentMetadata GetMetadata()
    {
        var metadata = Fixed.Metadata($"Faktura {EInvoiceData.Number}");

        if (Settings.PdfWriter == PdfWriter.Skia)
        {
            metadata.PdfConformance = PdfConformance.None;
            return metadata;
        }

        // ISDOC.PDF asks for PDF/A-3a: tagged and declared PDF/UA-1 unless the export asks for PDF/A-3b or 3u
        metadata.PdfConformance = Fixed.Conformance is PdfConformance.PdfA3b or PdfConformance.PdfA3u ? Fixed.Conformance : PdfConformance.PdfA3a;
        if (metadata.PdfConformance == PdfConformance.PdfA3a)
            metadata.Accessibility = PdfAccessibility.PdfUA1;

        // the page is generated from the same model as the XML, independently of it: Alternative
        if (Format == EInvoiceFormat.Isdoc)
            metadata.AttachIsdoc(Xml, AttachmentRelationship.Alternative);
        else
            metadata.AttachFacturX(Xml, FacturXProfile.En16931);

        return metadata;
    }

    public void Compose(IDocumentContainer container) => container.Page(page =>
    {
        page.Size(PageSizes.A4);
        page.Margin(40);
        page.DefaultTextStyle(x => x.FontSize(9.5f));

        var formatNote = Format == EInvoiceFormat.Isdoc
            ? "Elektronická faktura ISDOC 6.0.2 (příloha invoice.isdoc)"
            : "Elektronická faktura Factur-X, profil EN 16931 (příloha factur-x.xml)";

        page.Header().Element(c => Parts.Header(c, "Faktura – daňový doklad", EInvoiceData.Number, formatNote));

        page.Content().PaddingVertical(12).Column(column =>
        {
            column.Spacing(12);

            column.Item().Row(row =>
            {
                row.Spacing(20);
                row.RelativeItem().Element(c => PartyBox(c, "Dodavatel", EInvoiceData.Seller));
                row.RelativeItem().Element(c => PartyBox(c, "Odběratel", EInvoiceData.Buyer));
            });

            column.Item().Column(fields =>
            {
                fields.Spacing(2);
                fields.Item().Element(c => Parts.Field(c, "Datum vystavení:", Date(EInvoiceData.IssueDate)));
                fields.Item().Element(c => Parts.Field(c, "Datum zdan. plnění:", Date(EInvoiceData.TaxPointDate)));
                fields.Item().Element(c => Parts.Field(c, "Datum splatnosti:", Date(EInvoiceData.DueDate)));
                fields.Item().Element(c => Parts.Field(c, "Objednávka odběratele:", EInvoiceData.OrderNumber));
                fields.Item().Element(c => Parts.Field(c, "Bankovní účet:", $"{EInvoiceData.BankAccount}, IBAN {EInvoiceData.Iban}"));
                fields.Item().Element(c => Parts.Field(c, "Variabilní symbol:", EInvoiceData.VariableSymbol));
                fields.Item().Element(c => Parts.Field(c, "Forma úhrady:", "převodem"));
            });

            column.Item().Table(table =>
            {
                table.ColumnsDefinition(columns =>
                {
                    columns.ConstantColumn(20);
                    columns.RelativeColumn(5);
                    columns.RelativeColumn(1.2f);
                    columns.RelativeColumn(0.8f);
                    columns.RelativeColumn(1.6f);
                    columns.RelativeColumn(0.8f);
                    columns.RelativeColumn(1.9f);
                });

                table.Header(header =>
                {
                    foreach (var title in new[] { "#", "Text položky", "Množství", "MJ", "Cena za MJ", "DPH", "Celkem bez DPH" })
                        header.Cell().Element(Parts.HeaderCell).Text(title).SemiBold();
                });

                foreach (var line in EInvoiceData.Lines)
                {
                    table.Cell().Element(Parts.BodyCell).Text(line.Id.ToString(CultureInfo.InvariantCulture));
                    table.Cell().Element(Parts.BodyCell).Text(line.Text);
                    table.Cell().Element(Parts.BodyCell).AlignRight().Text(Fixed.Number(line.Quantity, "0.##"));
                    table.Cell().Element(Parts.BodyCell).Text(line.Unit);
                    table.Cell().Element(Parts.BodyCell).AlignRight().Text(Fixed.Number(line.Price));
                    table.Cell().Element(Parts.BodyCell).AlignRight().Text($"{line.Vat} %");
                    table.Cell().Element(Parts.BodyCell).AlignRight().Text(Fixed.Number(line.Net));
                }
            });

            column.Item().AlignRight().Width(300).Table(table =>
            {
                table.ColumnsDefinition(columns =>
                {
                    columns.RelativeColumn();
                    columns.RelativeColumn(1.4f);
                    columns.RelativeColumn(1.2f);
                    columns.RelativeColumn(1.4f);
                });

                table.Header(header =>
                {
                    foreach (var title in new[] { "Sazba", "Základ", "DPH", "Celkem" })
                        header.Cell().Element(Parts.HeaderCell).AlignRight().Text(title).SemiBold();
                });

                foreach (var rate in EInvoiceData.Rates)
                {
                    table.Cell().Element(Parts.BodyCell).AlignRight().Text($"{rate.Vat} %");
                    table.Cell().Element(Parts.BodyCell).AlignRight().Text(Fixed.Number(rate.Basis));
                    table.Cell().Element(Parts.BodyCell).AlignRight().Text(Fixed.Number(rate.Tax));
                    table.Cell().Element(Parts.BodyCell).AlignRight().Text(Fixed.Number(rate.Basis + rate.Tax));
                }

                table.Cell().ColumnSpan(3).PaddingTop(4).AlignRight().Text("Celkem k úhradě").Bold();
                table.Cell().PaddingTop(4).AlignRight().Text(Parts.Money(EInvoiceData.Total)).Bold();
            });

            column.Item().Background(Colors.Grey.Lighten4).Padding(8).Column(note =>
            {
                note.Item().Text("Poznámka").SemiBold();
                note.Item().Text(EInvoiceData.Note);
            });
        });

        page.Footer().Element(Parts.PageFooter);
    });

    private static string Date(DateOnly date) => date.ToString("d. M. yyyy", Fixed.Culture);

    private static void PartyBox(IContainer container, string role, EInvoiceData.Party party) =>
        Parts.Party(container, role, party.Name, $"{party.Street} {party.BuildingNumber}", $"{party.PostalZone[..3]} {party.PostalZone[3..]} {party.City}",
            $"IČO {party.CompanyId}, DIČ {party.VatId}");
}

/// <summary>
/// The fictitious invoice of <see cref="EInvoice"/>: parties, lines, VAT recapitulation, payment, and its two XML forms
/// (ISDOC 6.0.2 and the UN/CEFACT Cross Industry Invoice of Factur-X EN 16931).
/// </summary>
public static class EInvoiceData
{
    public sealed record Party(string Name, string Street, string BuildingNumber, string City, string PostalZone, string CompanyId, string VatId, string Email);

    public sealed record Line(int Id, string Text, decimal Quantity, string Unit, string UnitCode, decimal Price, int Vat)
    {
        public decimal Net => Math.Round(Quantity * Price, 2, MidpointRounding.AwayFromZero);
        public decimal Tax => Math.Round(Net * Vat / 100m, 2, MidpointRounding.AwayFromZero);
    }

    public sealed record Rate(int Vat, decimal Basis, decimal Tax);

    public const string Number = "FV-2026-0042";
    public const string Uuid = "6F2D1C84-3B5A-4E07-9C1D-0A8B7E5F4C21";
    public const string OrderNumber = "OBJ-2026-0815";
    public const string VariableSymbol = "2026042";
    public const string BankAccount = "1920001453/0800";
    public const string BankCode = "0800";
    public const string AccountNumber = "1920001453";
    public const string Iban = "CZ6508000000192000145399";
    public const string Bic = "GIBACZPX";
    public const string Note = "Fakturujeme Vám dodávku podle objednávky OBJ-2026-0815. Děkujeme za spolupráci.";

    public static readonly DateOnly IssueDate = new(2026, 12, 10);
    public static readonly DateOnly TaxPointDate = new(2026, 11, 30);
    public static readonly DateOnly DueDate = new(2026, 12, 24);

    public static readonly Party Seller = new("Modrý Kámen software s.r.o.", "Údolní", "1234/5", "Brno", "60200",
        "12345678", "CZ12345678", "fakturace@modrykamen.example");

    public static readonly Party Buyer = new("Zelená Louka a.s.", "Na Příkopě", "988/31", "Praha", "11000",
        "87654321", "CZ87654321", "faktury@zelenalouka.example");

    public static readonly IReadOnlyList<Line> Lines =
    [
        new(1, "Vývoj modulu Cestovní příkazy – listopad 2026", 86.5m, "hod", "HUR", 1_450m, 21),
        new(2, "Konzultace k evidenci dovolených", 12, "hod", "HUR", 1_300m, 21),
        new(3, "Licence – roční podpora 2027", 1, "ks", "C62", 48_000m, 21),
        new(4, "Odborná literatura pro tým zákazníka", 3, "ks", "C62", 640m, 12),
    ];

    /// <summary>VAT recapitulation, the higher rate first; the tax is computed from the basis of the rate.</summary>
    public static IReadOnlyList<Rate> Rates { get; } = Lines
        .GroupBy(x => x.Vat)
        .OrderByDescending(x => x.Key)
        .Select(x =>
        {
            var basis = x.Sum(l => l.Net);
            return new Rate(x.Key, basis, Math.Round(basis * x.Key / 100m, 2, MidpointRounding.AwayFromZero));
        })
        .ToList();

    public static decimal NetTotal => Rates.Sum(x => x.Basis);
    public static decimal TaxTotal => Rates.Sum(x => x.Tax);
    public static decimal Total => NetTotal + TaxTotal;

    private static string Amount(decimal value) => value.ToString("0.00", CultureInfo.InvariantCulture);
    private static string Quantity(decimal value) => value.ToString("0.####", CultureInfo.InvariantCulture);
    private static string IsoDate(DateOnly value) => value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    private static string CiiDate(DateOnly value) => value.ToString("yyyyMMdd", CultureInfo.InvariantCulture);

    /// <summary>The invoice as an ISDOC 6.0.2 document (<c>isdoc-invoice-6.0.2.xsd</c>), UTF-8.</summary>
    public static byte[] Isdoc()
    {
        XNamespace ns = "http://isdoc.cz/namespace/2013";

        XElement PartyElement(Party party) => new(ns + "Party",
            new XElement(ns + "PartyIdentification", new XElement(ns + "ID", party.CompanyId)),
            new XElement(ns + "PartyName", new XElement(ns + "Name", party.Name)),
            new XElement(ns + "PostalAddress",
                new XElement(ns + "StreetName", party.Street),
                new XElement(ns + "BuildingNumber", party.BuildingNumber),
                new XElement(ns + "CityName", party.City),
                new XElement(ns + "PostalZone", party.PostalZone),
                new XElement(ns + "Country",
                    new XElement(ns + "IdentificationCode", "CZ"),
                    new XElement(ns + "Name", "Česká republika"))),
            new XElement(ns + "PartyTaxScheme",
                new XElement(ns + "CompanyID", party.VatId),
                new XElement(ns + "TaxScheme", "VAT")),
            new XElement(ns + "Contact",
                new XElement(ns + "ElectronicMail", party.Email)));

        XElement Line(Line line) => new(ns + "InvoiceLine",
            new XElement(ns + "ID", line.Id.ToString(CultureInfo.InvariantCulture)),
            new XElement(ns + "InvoicedQuantity", new XAttribute("unitCode", line.Unit), Quantity(line.Quantity)),
            new XElement(ns + "LineExtensionAmount", Amount(line.Net)),
            new XElement(ns + "LineExtensionAmountTaxInclusive", Amount(line.Net + line.Tax)),
            new XElement(ns + "LineExtensionTaxAmount", Amount(line.Tax)),
            new XElement(ns + "UnitPrice", Amount(line.Price)),
            new XElement(ns + "UnitPriceTaxInclusive", Amount(Math.Round(line.Price * (100 + line.Vat) / 100m, 2, MidpointRounding.AwayFromZero))),
            new XElement(ns + "ClassifiedTaxCategory",
                new XElement(ns + "Percent", line.Vat.ToString(CultureInfo.InvariantCulture)),
                new XElement(ns + "VATCalculationMethod", "0")),
            new XElement(ns + "Item", new XElement(ns + "Description", line.Text)));

        XElement SubTotal(Rate rate) => new(ns + "TaxSubTotal",
            new XElement(ns + "TaxableAmount", Amount(rate.Basis)),
            new XElement(ns + "TaxAmount", Amount(rate.Tax)),
            new XElement(ns + "TaxInclusiveAmount", Amount(rate.Basis + rate.Tax)),
            new XElement(ns + "AlreadyClaimedTaxableAmount", Amount(0)),
            new XElement(ns + "AlreadyClaimedTaxAmount", Amount(0)),
            new XElement(ns + "AlreadyClaimedTaxInclusiveAmount", Amount(0)),
            new XElement(ns + "DifferenceTaxableAmount", Amount(rate.Basis)),
            new XElement(ns + "DifferenceTaxAmount", Amount(rate.Tax)),
            new XElement(ns + "DifferenceTaxInclusiveAmount", Amount(rate.Basis + rate.Tax)),
            new XElement(ns + "TaxCategory", new XElement(ns + "Percent", rate.Vat.ToString(CultureInfo.InvariantCulture))));

        var invoice = new XElement(ns + "Invoice", new XAttribute("version", "6.0.2"),
            new XElement(ns + "DocumentType", "1"),
            new XElement(ns + "ID", Number),
            new XElement(ns + "UUID", Uuid),
            new XElement(ns + "IssuingSystem", "LitoPDF golden documents"),
            new XElement(ns + "IssueDate", IsoDate(IssueDate)),
            new XElement(ns + "TaxPointDate", IsoDate(TaxPointDate)),
            new XElement(ns + "VATApplicable", "true"),
            new XElement(ns + "ElectronicPossibilityAgreementReference", "Rámcová smlouva o elektronické fakturaci ze dne 3. 2. 2026"),
            new XElement(ns + "Note", Note),
            new XElement(ns + "LocalCurrencyCode", "CZK"),
            new XElement(ns + "CurrRate", "1"),
            new XElement(ns + "RefCurrRate", "1"),
            new XElement(ns + "AccountingSupplierParty", PartyElement(Seller)),
            new XElement(ns + "AccountingCustomerParty", PartyElement(Buyer)),
            new XElement(ns + "OrderReferences",
                new XElement(ns + "OrderReference", new XAttribute("id", "order-1"),
                    new XElement(ns + "SalesOrderID", OrderNumber),
                    new XElement(ns + "IssueDate", "2026-02-03"))),
            new XElement(ns + "InvoiceLines", Lines.Select(Line)),
            new XElement(ns + "TaxTotal",
                Rates.Select(SubTotal),
                new XElement(ns + "TaxAmount", Amount(TaxTotal))),
            new XElement(ns + "LegalMonetaryTotal",
                new XElement(ns + "TaxExclusiveAmount", Amount(NetTotal)),
                new XElement(ns + "TaxInclusiveAmount", Amount(Total)),
                new XElement(ns + "AlreadyClaimedTaxExclusiveAmount", Amount(0)),
                new XElement(ns + "AlreadyClaimedTaxInclusiveAmount", Amount(0)),
                new XElement(ns + "DifferenceTaxExclusiveAmount", Amount(NetTotal)),
                new XElement(ns + "DifferenceTaxInclusiveAmount", Amount(Total)),
                new XElement(ns + "PayableRoundingAmount", Amount(0)),
                new XElement(ns + "PaidDepositsAmount", Amount(0)),
                new XElement(ns + "PayableAmount", Amount(Total))),
            new XElement(ns + "PaymentMeans",
                new XElement(ns + "Payment",
                    new XElement(ns + "PaidAmount", Amount(Total)),
                    new XElement(ns + "PaymentMeansCode", "42"),
                    new XElement(ns + "Details",
                        new XElement(ns + "PaymentDueDate", IsoDate(DueDate)),
                        new XElement(ns + "ID", AccountNumber),
                        new XElement(ns + "BankCode", BankCode),
                        new XElement(ns + "Name", "Česká spořitelna, a.s."),
                        new XElement(ns + "IBAN", Iban),
                        new XElement(ns + "BIC", Bic),
                        new XElement(ns + "VariableSymbol", VariableSymbol)))));

        return Serialize(invoice);
    }

    /// <summary>
    /// The invoice as a UN/CEFACT Cross Industry Invoice of the Factur-X 1.0 profile EN 16931
    /// (guideline <c>urn:cen.eu:en16931:2017</c>), UTF-8.
    /// </summary>
    public static byte[] CrossIndustryInvoice()
    {
        XNamespace rsm = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
        XNamespace ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
        XNamespace udt = "urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100";
        XNamespace qdt = "urn:un:unece:uncefact:data:standard:QualifiedDataType:100";

        XElement Date(XName name, DateOnly value) =>
            new(name, new XElement(udt + "DateTimeString", new XAttribute("format", "102"), CiiDate(value)));

        XElement PartyElement(XName name, Party party) => new(name,
            new XElement(ram + "Name", party.Name),
            new XElement(ram + "SpecifiedLegalOrganization", new XElement(ram + "ID", party.CompanyId)),
            new XElement(ram + "PostalTradeAddress",
                new XElement(ram + "PostcodeCode", party.PostalZone),
                new XElement(ram + "LineOne", $"{party.Street} {party.BuildingNumber}"),
                new XElement(ram + "CityName", party.City),
                new XElement(ram + "CountryID", "CZ")),
            new XElement(ram + "URIUniversalCommunication", new XElement(ram + "URIID", new XAttribute("schemeID", "EM"), party.Email)),
            new XElement(ram + "SpecifiedTaxRegistration", new XElement(ram + "ID", new XAttribute("schemeID", "VA"), party.VatId)));

        XElement LineItem(Line line) => new(ram + "IncludedSupplyChainTradeLineItem",
            new XElement(ram + "AssociatedDocumentLineDocument", new XElement(ram + "LineID", line.Id.ToString(CultureInfo.InvariantCulture))),
            new XElement(ram + "SpecifiedTradeProduct", new XElement(ram + "Name", line.Text)),
            new XElement(ram + "SpecifiedLineTradeAgreement",
                new XElement(ram + "NetPriceProductTradePrice", new XElement(ram + "ChargeAmount", Amount(line.Price)))),
            new XElement(ram + "SpecifiedLineTradeDelivery",
                new XElement(ram + "BilledQuantity", new XAttribute("unitCode", line.UnitCode), Quantity(line.Quantity))),
            new XElement(ram + "SpecifiedLineTradeSettlement",
                new XElement(ram + "ApplicableTradeTax",
                    new XElement(ram + "TypeCode", "VAT"),
                    new XElement(ram + "CategoryCode", "S"),
                    new XElement(ram + "RateApplicablePercent", line.Vat.ToString(CultureInfo.InvariantCulture))),
                new XElement(ram + "SpecifiedTradeSettlementLineMonetarySummation",
                    new XElement(ram + "LineTotalAmount", Amount(line.Net)))));

        XElement HeaderTax(Rate rate) => new(ram + "ApplicableTradeTax",
            new XElement(ram + "CalculatedAmount", Amount(rate.Tax)),
            new XElement(ram + "TypeCode", "VAT"),
            new XElement(ram + "BasisAmount", Amount(rate.Basis)),
            new XElement(ram + "CategoryCode", "S"),
            new XElement(ram + "RateApplicablePercent", rate.Vat.ToString(CultureInfo.InvariantCulture)));

        var invoice = new XElement(rsm + "CrossIndustryInvoice",
            new XAttribute(XNamespace.Xmlns + "rsm", rsm.NamespaceName),
            new XAttribute(XNamespace.Xmlns + "qdt", qdt.NamespaceName),
            new XAttribute(XNamespace.Xmlns + "ram", ram.NamespaceName),
            new XAttribute(XNamespace.Xmlns + "udt", udt.NamespaceName),
            new XElement(rsm + "ExchangedDocumentContext",
                new XElement(ram + "GuidelineSpecifiedDocumentContextParameter", new XElement(ram + "ID", "urn:cen.eu:en16931:2017"))),
            new XElement(rsm + "ExchangedDocument",
                new XElement(ram + "ID", Number),
                new XElement(ram + "TypeCode", "380"),
                Date(ram + "IssueDateTime", IssueDate),
                new XElement(ram + "IncludedNote", new XElement(ram + "Content", Note))),
            new XElement(rsm + "SupplyChainTradeTransaction",
                Lines.Select(LineItem),
                new XElement(ram + "ApplicableHeaderTradeAgreement",
                    PartyElement(ram + "SellerTradeParty", Seller),
                    PartyElement(ram + "BuyerTradeParty", Buyer),
                    new XElement(ram + "BuyerOrderReferencedDocument", new XElement(ram + "IssuerAssignedID", OrderNumber))),
                new XElement(ram + "ApplicableHeaderTradeDelivery",
                    new XElement(ram + "ActualDeliverySupplyChainEvent", Date(ram + "OccurrenceDateTime", TaxPointDate))),
                new XElement(ram + "ApplicableHeaderTradeSettlement",
                    new XElement(ram + "PaymentReference", VariableSymbol),
                    new XElement(ram + "InvoiceCurrencyCode", "CZK"),
                    new XElement(ram + "SpecifiedTradeSettlementPaymentMeans",
                        new XElement(ram + "TypeCode", "30"),
                        new XElement(ram + "PayeePartyCreditorFinancialAccount", new XElement(ram + "IBANID", Iban))),
                    Rates.Select(HeaderTax),
                    new XElement(ram + "SpecifiedTradePaymentTerms", Date(ram + "DueDateDateTime", DueDate)),
                    new XElement(ram + "SpecifiedTradeSettlementHeaderMonetarySummation",
                        new XElement(ram + "LineTotalAmount", Amount(Lines.Sum(x => x.Net))),
                        new XElement(ram + "TaxBasisTotalAmount", Amount(NetTotal)),
                        new XElement(ram + "TaxTotalAmount", new XAttribute("currencyID", "CZK"), Amount(TaxTotal)),
                        new XElement(ram + "GrandTotalAmount", Amount(Total)),
                        new XElement(ram + "DuePayableAmount", Amount(Total))))));

        return Serialize(invoice);
    }

    /// <summary>UTF-8 without a byte order mark, with the XML declaration, indented, LF line ends: the same bytes on every platform.</summary>
    private static byte[] Serialize(XElement root)
    {
        var settings = new XmlWriterSettings
        {
            Encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            Indent = true,
            IndentChars = "  ",
            NewLineChars = "\n",
            NewLineHandling = NewLineHandling.Replace,
        };

        using var stream = new MemoryStream();
        using (var writer = XmlWriter.Create(stream, settings))
            new XDocument(new XDeclaration("1.0", "UTF-8", null), root).Save(writer);

        return stream.ToArray();
    }
}
