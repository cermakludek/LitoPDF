#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using LitoPDF.Fluent;
using LitoPDF.Helpers;
using LitoPDF.Infrastructure;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Tokens;

namespace LitoPDF.UnitTests.Pdf
{
    /// <summary>
    /// The client acceptance form of Intercom (Intelis, WI-07087) as the compatibility harness of LitoPDF's native form fields
    /// (WI-07357): the field names, a protocol laid out like Intercom's <c>ClientAcceptancePdfRenderer</c> but with native
    /// fields instead of hyperlink placeholders, and <b>faithful copies</b> of Intercom's reader of the signed PDF and of the
    /// form filler of its tests. Copied from the Intercom repository at commit 4921c274c (2026-12-10), Intelis code:
    /// <list type="bullet">
    /// <item><see cref="Fields"/>: <c>src/Modules/ProjectsAndServices/…/ClientAcceptanceFormFields.cs</c>, unchanged.</item>
    /// <item><see cref="Reader"/>: <c>…/ClientAcceptanceSignedFormReader.cs</c>, method <c>Read</c> and its helpers, unchanged
    /// except that the logger is left out (a PDF it cannot read gives the empty values, as in Intercom).</item>
    /// <item><see cref="Filler"/>: <c>tests/Intercom.Tests/Acceptances/ClientAcceptanceFormTests.cs</c>, class
    /// <c>PdfFormFiller</c>, unchanged: it fills the form as a viewer saves it, in one incremental update.</item>
    /// </list>
    /// If Intercom changes its reader, update the copy; the migration note is <c>docs/intercom-migration-forms.md</c>.
    /// </summary>
    internal static class IntercomAcceptanceForm
    {
        /// <summary>The field names (Intercom's <c>ClientAcceptanceFormFields</c>).</summary>
        public static class Fields
        {
            public const string Reservations = "reservations";
            public const string AcceptedWithout = "acceptedWithout";
            public const string AcceptedWith = "acceptedWith";
            public const string ReservationsText = "reservationsText";
            public const string CustomerName = "customerName";
            public const string CustomerDate = "customerDate";
            public const string CustomerSignature = "customerSignature";
            public const string SupplierName = "supplierName";
            public const string SupplierDate = "supplierDate";
            public const string SupplierSignature = "supplierSignature";
        }

        /// <summary>The tooltips of Intercom's Czech protocol.</summary>
        public static readonly IReadOnlyDictionary<string, string> Tooltips = new Dictionary<string, string>
        {
            [Fields.Reservations] = "Výhrady",
            [Fields.ReservationsText] = "Akceptováno s výhradami",
            [Fields.CustomerDate] = "Za objednatele – Datum",
            [Fields.CustomerSignature] = "Za objednatele – Podpis",
            [Fields.SupplierDate] = "Za dodavatele – Datum",
            [Fields.SupplierSignature] = "Za dodavatele – Podpis",
        };

        /// <summary>
        /// A protocol laid out like Intercom's: the statement as a radio group, the reservations box, and for both parties the
        /// printed name, an empty date line and a signature line, each empty line a native field.
        /// </summary>
        public static IDocument Protocol(LitoPDF.Drawing.DocumentMetadata metadata) => Document.Create(document => document.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(40);
            page.DefaultTextStyle(x => x.FontSize(10));

            page.Content().Column(column =>
            {
                column.Spacing(10);
                column.Item().Text("Akceptační protokol ACP-00042").FontSize(16).Bold();
                column.Item().Text("Výhrady").Bold();

                column.Item().PaddingTop(6).Row(row =>
                {
                    row.AutoItem().AlignMiddle().Width(10).Height(10).Border(1)
                        .RadioButton(Fields.Reservations, Fields.AcceptedWithout, tooltip: Tooltips[Fields.Reservations]);
                    row.ConstantItem(6);
                    row.AutoItem().Text("Akceptováno bez výhrad");
                    row.ConstantItem(30);
                    row.AutoItem().AlignMiddle().Width(10).Height(10).Border(1)
                        .RadioButton(Fields.Reservations, Fields.AcceptedWith, tooltip: Tooltips[Fields.Reservations]);
                    row.ConstantItem(6);
                    row.AutoItem().Text("Akceptováno s výhradami");
                });

                column.Item().PaddingTop(4).Height(60).Border(0.5f).BorderColor(Colors.Grey.Darken1)
                    .TextField(Fields.ReservationsText, new TextFieldOptions { Multiline = true, Tooltip = Tooltips[Fields.ReservationsText] });

                column.Item().PaddingTop(20).Row(row =>
                {
                    row.RelativeItem().Element(c => Signatory(c, "Za objednatele", "Ing. Jana Nováková", Fields.CustomerDate, Fields.CustomerSignature));
                    row.ConstantItem(30);
                    row.RelativeItem().Element(c => Signatory(c, "Za dodavatele", "Petr Svoboda", Fields.SupplierDate, Fields.SupplierSignature));
                });
            });
        })).WithMetadata(metadata);

        private static void Signatory(IContainer container, string label, string name, string dateField, string signatureField) =>
            container.Column(column =>
            {
                column.Item().Text(label).Bold();
                column.Item().Element(c => Line(c, "Jméno", name, 20, null));
                column.Item().Element(c => Line(c, "Datum", null, 20, x => x.TextField(dateField, new TextFieldOptions { Tooltip = Tooltips[dateField] })));
                column.Item().Element(c => Line(c, "Podpis", null, 40, x => x.SignatureField(signatureField, Tooltips[signatureField])));
            });

        /// <summary>"Label: value" on a line to sign on; an empty line is a form field (Intercom's <c>SignatureField</c> helper).</summary>
        private static void Line(IContainer container, string label, string? value, float height, Func<IContainer, IContainer>? field) =>
            container.Height(height).Row(row =>
            {
                row.ConstantItem(82).AlignBottom().PaddingBottom(2).Text($"{label}:").FontSize(9).FontColor(Colors.Grey.Darken2);
                var line = row.RelativeItem().BorderBottom(0.5f).BorderColor(Colors.Grey.Darken1);
                if (value is null && field != null)
                    line = field(line);
                line.AlignBottom().PaddingBottom(2).Text(value ?? string.Empty);
            });

        /// <summary>The values Intercom reads (its <c>ClientAcceptanceSignedFormValues</c>).</summary>
        public sealed record Values(bool? HasReservations, string? ReservationsText, DateTime? SignedOn)
        {
            public static Values Empty { get; } = new(null, null, null);
        }

        /// <summary>Faithful copy of Intercom's <c>ClientAcceptanceSignedFormReader.Read</c> (see the class remarks).</summary>
        public static class Reader
        {
            private static readonly CultureInfo[] DateCultures =
                new[] { "cs-CZ", "sk-SK", "pl-PL", "en-GB", "de-DE" }.Select(CultureInfo.GetCultureInfo).ToArray();

            private static readonly string[] DateFormats =
                ["d. M. yyyy", "d.M.yyyy", "d. M.yyyy", "d.M. yyyy", "dd.MM.yyyy", "d/M/yyyy", "dd/MM/yyyy", "yyyy-MM-dd", "d. M. yy", "d.M.yy"];

            public static Values Read(byte[] pdf)
            {
                ArgumentNullException.ThrowIfNull(pdf);

                try
                {
                    using var document = PdfDocument.Open(pdf);
                    if (!document.TryGetForm(out var form))
                        return Values.Empty;

                    var values = new Dictionary<string, IToken>(StringComparer.Ordinal);
                    foreach (var field in form.Fields)
                    {
                        var name = field.Information.PartialName;
                        if (name is null || !field.Dictionary.TryGet(NameToken.V, out var value))
                            continue;

                        values[name] = value is IndirectReferenceToken reference
                            ? document.Structure.GetObject(reference.Data).Data
                            : value;
                    }

                    bool? hasReservations = values.GetValueOrDefault(Fields.Reservations) switch
                    {
                        NameToken { Data: Fields.AcceptedWithout } => false,
                        NameToken { Data: Fields.AcceptedWith } => true,
                        _ => null,
                    };

                    var reservationsText = Text(values.GetValueOrDefault(Fields.ReservationsText));
                    if (hasReservations is null && reservationsText is not null)
                        hasReservations = true;

                    var signedOn = SignatureDate(values.GetValueOrDefault(Fields.CustomerSignature))
                        ?? TypedDate(Text(values.GetValueOrDefault(Fields.CustomerDate)));

                    return new Values(hasReservations, reservationsText, signedOn);
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    return Values.Empty;
                }
            }

            private static string? Text(IToken? token)
            {
                var text = token switch
                {
                    StringToken s => s.Data,
                    HexToken h => h.Data,
                    _ => null,
                };

                return string.IsNullOrWhiteSpace(text) ? null : text.Trim();
            }

            private static DateTime? SignatureDate(IToken? token)
            {
                if (token is not DictionaryToken signature || !signature.TryGet(NameToken.M, out var m) || Text(m) is not { } value)
                    return null;

                var digits = value.StartsWith("D:", StringComparison.Ordinal) ? value[2..] : value;
                return digits.Length >= 8
                    && DateTime.TryParseExact(digits[..8], "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
                    ? date
                    : null;
            }

            private static DateTime? TypedDate(string? value)
            {
                if (value is null)
                    return null;

                foreach (var culture in DateCultures)
                {
                    if (DateTime.TryParseExact(value, DateFormats, culture, DateTimeStyles.AllowWhiteSpaces, out var date)
                        || DateTime.TryParse(value, culture, DateTimeStyles.AllowWhiteSpaces, out date))
                        return date.Date;
                }

                return null;
            }
        }

        /// <summary>Faithful copy of the <c>PdfFormFiller</c> of Intercom's form tests (see the class remarks).</summary>
        public static class Filler
        {
            public static string Text(string value) => "<FEFF" + Convert.ToHexString(Encoding.BigEndianUnicode.GetBytes(value)) + ">";

            public static byte[] Fill(byte[] pdf, IReadOnlyDictionary<string, string> values, string? signatureTime = null)
            {
                var objects = new SortedDictionary<long, string>();
                long size;
                IndirectReference root;

                using (var document = PdfDocument.Open(pdf))
                {
                    var trailer = document.Structure.Trailer;
                    size = trailer.Size;
                    root = trailer.Root;
                    var catalog = document.Structure.Catalog.CatalogDictionary;
                    var acroForm = (DictionaryToken)document.Structure.GetObject(((IndirectReferenceToken)catalog.Data["AcroForm"]).Data).Data;

                    foreach (var reference in ((ArrayToken)acroForm.Data["Fields"]).Data.Cast<IndirectReferenceToken>())
                    {
                        var field = (DictionaryToken)document.Structure.GetObject(reference.Data).Data;
                        var name = ((StringToken)field.Data["T"]).Data;
                        var raw = RawObject(pdf, document, reference.Data);

                        if (values.TryGetValue(name, out var value))
                        {
                            raw = raw.Replace("/V ()", $"/V {value}").Replace("/V /Off", $"/V {value}");
                            objects[reference.Data.ObjectNumber] = raw;
                        }
                        else if (signatureTime is not null && name == Fields.CustomerSignature)
                        {
                            var signature = size++;
                            objects[signature] = $"<< /Type /Sig /Filter /Adobe.PPKLite /SubFilter /adbe.pkcs7.detached /M ({signatureTime}) >>";
                            objects[reference.Data.ObjectNumber] = raw[..raw.LastIndexOf(">>", StringComparison.Ordinal)] + $" /V {signature} 0 R >>";
                        }
                    }
                }

                using var output = new MemoryStream();
                output.Write(pdf);
                var offsets = new Dictionary<long, long>();
                foreach (var (number, body) in objects)
                {
                    offsets[number] = output.Position;
                    output.Write(Encoding.Latin1.GetBytes($"{number} 0 obj\n{body}\nendobj\n"));
                }

                var xref = output.Position;
                var builder = new StringBuilder("xref\n");
                foreach (var (number, offset) in offsets.OrderBy(o => o.Key))
                    builder.Append(CultureInfo.InvariantCulture, $"{number} 1\n{offset:D10} 00000 n\r\n");
                var tail = Encoding.Latin1.GetString(pdf, pdf.Length - 64, 64);
                var previous = tail[(tail.LastIndexOf("startxref", StringComparison.Ordinal) + 9)..].Trim().Split('\n')[0].Trim();
                builder.Append(CultureInfo.InvariantCulture,
                    $"trailer\n<< /Size {size} /Root {root.ObjectNumber} 0 R /Prev {previous} >>\nstartxref\n{xref}\n%%EOF\n");
                output.Write(Encoding.Latin1.GetBytes(builder.ToString()));
                return output.ToArray();
            }

            private static string RawObject(byte[] pdf, PdfDocument document, IndirectReference reference)
            {
                var start = (int)document.Structure.CrossReferenceTable.ObjectOffsets[reference].Value1;
                var text = Encoding.Latin1.GetString(pdf, start, Math.Min(4096, pdf.Length - start));
                var open = text.IndexOf("<<", StringComparison.Ordinal);
                var end = text.IndexOf("endobj", StringComparison.Ordinal);
                return text[open..text.LastIndexOf(">>", end, StringComparison.Ordinal)] + ">>";
            }
        }
    }
}
