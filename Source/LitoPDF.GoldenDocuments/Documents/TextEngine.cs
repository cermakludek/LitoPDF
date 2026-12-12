using LitoPDF.Drawing;
using LitoPDF.Fluent;
using LitoPDF.Helpers;
using LitoPDF.Infrastructure;

namespace LitoPDF.GoldenDocuments.Documents;

/// <summary>
/// The text engine's features together: a heading with standard ligatures, a justified Czech paragraph whose long words
/// break at soft hyphens (no Czech hyphenation patterns are shipped) next to a justified Polish paragraph hyphenated
/// automatically (<c>Hyphenate("pl")</c>), a justified Czech paragraph with Hebrew and Arabic phrases (bidi runs widened in
/// visual order), a justified right-to-left Hebrew paragraph with Latin names and numbers and a first-line indent at the
/// right edge, an Arabic text clamped to two lines with the ellipsis at its logical end (the left), and a line in small
/// capitals (Source Sans 3). Hebrew and Arabic come from the test fonts (<see cref="TestFonts"/>) through the automatic
/// font fallback. CJK is not in the document (no small OFL CJK font is in the repository); ideographic line breaking is
/// covered by the UAX #14 conformance tests.
/// </summary>
public sealed class TextEngine : IDocument
{
    public const string Title = "Textový engine";

    public const string Heading = "Efektivní sazba: office, offline, affix a fluffy";

    public const string Czech =
        "Nový textový modul zalamuje řádky podle úplného algoritmu Unicode, takže data jako 12. 3. 2026, kódy ABC-123 " +
        "a částky 1 250,50 Kč zůstávají pohromadě. Dlouhá slova jako nej­prav­dě­po­dob­něj­ší " +
        "nebo za­měst­na­va­tel­ský se dělí jen v místech měkkého spojovníku, protože vzory dělení " +
        "pro češtinu knihovna nedodává.";

    public const string Polish =
        "Rzeczpospolita Polska jest demokratycznym państwem prawnym, urzeczywistniającym zasady sprawiedliwości " +
        "społecznej. Regulamin przedsiębiorstwa określa odpowiedzialność wszystkich pracowników za bezpieczeństwo informacji.";

    public const string Mixed =
        "Zákazník z Haify připsal do poznámky שלום עולם, תודה רבה a arabský partner doplnil مرحبا بالعالم، شكرا جزيلا; obě " +
        "zprávy potvrdily objednávku č. 2026/118 ze dne 15. 12. 2026 na částku 3 400 Kč, kterou účtárna " +
        "zpracovala ještě týž den.";

    public const string Hebrew =
        "החשבונית מספר INV-2026-0042 נשלחה לחברת Modrý Kámen s.r.o. ביום שני בבוקר, והתשלום בסך 1,250.50 ₪ התקבל אחרי שבוע " +
        "ימים בלבד, כפי שסוכם בחוזה החדש עם Alfaris שנחתם בחודש שעבר בין הצדדים.";

    public const string Arabic =
        "تم استلام الطلب رقم ١١٨ من شركة Alfaris s.r.o. بتاريخ 15/12/2026، والمبلغ 3400 CZK، وسيتم شحن البضاعة خلال أسبوع " +
        "واحد بعد تأكيد الدفع من قسم المحاسبة في المكتب الرئيسي للشركة.";

    public const string SmallCaps = "Shrnutí – kapitálky z malých písmen, verzálky zůstávají";

    public DocumentMetadata GetMetadata()
    {
        var metadata = Fixed.Metadata(Title);
        metadata.Settings = new DocumentSettings
        {
            Fonts = [TestFonts.NotoSansArabic, TestFonts.NotoSansHebrew, ParagraphFeatures.SmallCapsFont]
        };
        return metadata;
    }

    public void Compose(IDocumentContainer container) => container.Page(page =>
    {
        page.Size(PageSizes.A4);
        page.Margin(40);
        page.DefaultTextStyle(x => x.FontSize(10.5f));

        page.Header().Element(c => Parts.Header(c, Title, "TYP-00002", "Zalamování, dělení slov, obousměrný text a funkce OpenType dohromady"));

        page.Content().PaddingVertical(12).Column(column =>
        {
            column.Spacing(10);

            // standard ligatures on: "ff", "ffi" and "fl" are one glyph each and copy as their letters
            column.Item().Heading(1).Text(Heading).FontSize(20).SemiBold().Ligatures().FontColor(Colors.Blue.Darken3);

            column.Item().Row(row =>
            {
                row.Spacing(20);

                row.RelativeItem().Column(left =>
                {
                    left.Spacing(4);
                    left.Item().Text("Čeština – do bloku, měkké spojovníky").FontSize(12).SemiBold();
                    left.Item().Text(text =>
                    {
                        text.AlignJustify();
                        text.FirstLineIndent(12);
                        text.Span(Czech);
                    });
                });

                row.RelativeItem().Column(right =>
                {
                    right.Spacing(4);
                    right.Item().Text("Polski – wyjustowany, dzielenie wyrazów").FontSize(12).SemiBold();
                    right.Item().Text(text =>
                    {
                        text.AlignJustify();
                        text.FirstLineIndent(12);
                        text.Span(Polish).Hyphenate("pl");
                    });
                });
            });

            column.Item().Text("Do bloku s hebrejskými a arabskými výrazy").FontSize(12).SemiBold();
            column.Item().Text(text =>
            {
                text.AlignJustify();
                text.Span(Mixed);
            });

            column.Item().Text("Zprava doleva do bloku, latinka a čísla, odsazení u pravého okraje").FontSize(12).SemiBold();
            column.Item().ContentFromRightToLeft().Text(text =>
            {
                text.AlignJustify();
                text.FirstLineIndent(18);
                text.Span(Hebrew);
            });

            column.Item().Text("Arabský text zkrácený na dva řádky (výpustka na logickém konci, vlevo)").FontSize(12).SemiBold();
            column.Item().AlignRight().Width(300).Background(Colors.Grey.Lighten4).Padding(6).ContentFromRightToLeft().Text(text =>
            {
                text.ClampLines(2);
                text.Span(Arabic);
            });

            column.Item().Text("Kapitálky (Source Sans 3, funkce smcp)").FontSize(12).SemiBold();
            column.Item().Text(SmallCaps).FontFamily(ParagraphFeatures.SmallCapsFamily).FontSize(13).SmallCaps();
        });

        page.Footer().Element(Parts.PageFooter);
    });
}
