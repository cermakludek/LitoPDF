using LitoPDF.GoldenDocuments;
using LitoPDF.GoldenDocuments.Documents;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Annotations;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Outline;
using UglyToad.PdfPig.Tokens;

namespace LitoPDF.RegressionTests.Infrastructure;

/// <summary>
/// What the structural tests expect of each golden document. A document without an entry still gets the generic checks
/// (text on every page, fonts embedded, text inside the page, determinism).
/// </summary>
internal sealed record Expectation(
    int Pages,
    (double Width, double Height) Size,
    string[] Texts,
    bool PageXOfY = true,
    string[]? Links = null,
    Action<PdfDocument>? Extra = null)
{
    public static readonly (double, double) A4 = (595.28, 841.89);
    public static readonly (double, double) A4Landscape = (841.89, 595.28);
    public static readonly (double, double) A5 = (419.53, 595.28);

    public static IReadOnlyDictionary<string, Expectation> ByName { get; } = new Dictionary<string, Expectation>
    {
        [GoldenCatalog.GridExport5000.Name] = new(Pages: 358, A4Landscape,
            ["Přehled výkazů – export", "Filtr: období 1. 1. 2026 – 31. 12. 2026, všichni pracovníci",
             "Delší popis položky 1 s", "diakritikou žluťoučký kůň"]),

        [GoldenCatalog.AcceptanceProtocol.Name] = new(Pages: 1, A4,
            ["Akceptační protokol", "Odběratel potvrzuje převzetí těchto plnění:", "Úprava tiskových sestav – čeština, polština, slovenština"],
            Extra: FormFieldsAre(
                (AcceptanceProtocol.RemarksField, "Tx", 1 << 12),
                (AcceptanceProtocol.SupplierSignatureField, "Sig", null),
                (AcceptanceProtocol.ClientSignatureField, "Sig", null))),

        [GoldenCatalog.Small.Name] = new(Pages: 1, A4,
            ["Oznámení o změně termínu", "Vážený zákazníku, oznamujeme Vám, že termín předání díla se posouvá na 15. 1. 2027."],
            PageXOfY: false),

        [GoldenCatalog.InvoiceRequest.Name] = new(Pages: 1, A4,
            ["Požadavek na fakturaci", "Celkem k úhradě", "Poznámka pro účtárnu", "Vývoj modulu Cestovní příkazy – listopad 2026"]),

        [GoldenCatalog.Timesheet.Name] = new(Pages: 2, A4,
            ["Výkaz práce", "Petra Svobodová · listopad 2026", "Souhrn podle projektů", "Celkem odpracováno", "Schválil: Ing. Tomáš Dvořák"]),

        [GoldenCatalog.PurchaseOrder.Name] = new(Pages: 1, A4,
            ["Objednávka", "Výpočetní technika Řehoř s.r.o.", "Celkem s DPH", "Klávesnice s českým rozložením, drátová"]),

        [GoldenCatalog.LeaveRequest.Name] = new(Pages: 1, A4,
            ["Žádost o dovolenou", "Zůstatek po schválení", "Řádná dovolená"],
            Extra: pdf => RotatedTextIs(pdf, "NÁVRH")),

        [GoldenCatalog.TravelOrder.Name] = new(Pages: 1, A4,
            ["Cestovní příkaz", "ul. Świętego Wawrzyńca 22, 31-060 Kraków", "Łódzkie Zakłady Mięsne Sp. z o.o."],
            Extra: pdf => RotatedTextIs(pdf, "KOPIE")),

        [GoldenCatalog.Multilingual.Name] = new(Pages: 1, A4,
            MultilingualDocument.Languages
                .SelectMany(x => new[] { x.Language, x.Lower, x.Upper, x.Pangram })
                .Concat(["Żądanie wystawienia faktury", "Požiadavka na fakturáciu"])
                .ToArray()),

        [GoldenCatalog.ReportWithOutline.Name] = new(Pages: 6, A4,
            ["1 Úvod", "2.1.1 Mzdové náklady", "Riziko: závislost na klíčových lidech", "Příloha A – Seznam projektů"],
            Extra: OutlineIs(ReportWithOutline.Outline)),
        [GoldenCatalog.StructureFeatures.Name] = new(Pages: 5, A4,
            [.. StructureFeatures.Headings, "26. Školení bezpečnosti absolvovalo",
             "Služba 36", "5 449,90 Kč", "Priorita", "POZ-0048", "Požadavek 48: Zákaznická linka přijala",
             "Konec zpravodaje"],
            Extra: StructureFeaturesLayout),

        [GoldenCatalog.Images.Name] = new(Pages: 2, A4,
            ["Obrázky a kreslení", "Logo s průhledností na barevném podkladu", "JPEG s orientací EXIF 6 (otočeno o 90° doprava)",
             "Graf nakreslený na plátno (Canvas)"]),

        [GoldenCatalog.IsdocInvoice.Name] = new(Pages: 1, A4,
            ["Faktura – daňový doklad", "Modrý Kámen software s.r.o.", "Celkem k úhradě", "230 870,65 Kč", "Elektronická faktura ISDOC 6.0.2 (příloha invoice.isdoc)"],
            Extra: AttachmentIs("invoice.isdoc", new EInvoice(EInvoiceFormat.Isdoc).Xml)),

        [GoldenCatalog.FacturXInvoice.Name] = new(Pages: 1, A4,
            ["Faktura – daňový doklad", "Zelená Louka a.s.", "Celkem k úhradě", "230 870,65 Kč", "Elektronická faktura Factur-X, profil EN 16931 (příloha factur-x.xml)"],
            Extra: AttachmentIs("factur-x.xml", new EInvoice(EInvoiceFormat.FacturX).Xml)),

        [GoldenCatalog.LongWordNarrowColumn.Name] = new(Pages: 2, A4,
            ["Dlouhé slovo v úzkém sloupci", LongWordNarrowColumn.CzechWord]),

        [GoldenCatalog.RightToLeft.Name] = new(Pages: 1, A4,
            ["Rozvržení zprava doleva", "První položka řádku je vpravo, poslední vlevo:"],
            // the spans of the footer are ordered right to left as well ("1 z 1Strana"); a bidi run over spans is not implemented yet
            PageXOfY: false,
            Extra: RightToLeftRowIsMirrored),

        [GoldenCatalog.BidiText.Name] = new(Pages: 1, A4,
            ["Obousměrný text", "Český odstavec s hebrejskými a arabskými výrazy", "Polski akapit", "Smlouvu o podpoře",
             "Tabulka: směr buňky podle jejího textu", "Platba přijata"],
            Extra: BidiTextExtractsInLogicalOrder),

        [GoldenCatalog.EmptyTable.Name] = new(Pages: 1, A4Landscape,
            ["Žádné záznamy neodpovídají filtru.", "Celkem: 0 záznamů, 0,00 h", "Datum Pracovník Projekt Úkol Popis Hodiny Stav"]),

        [GoldenCatalog.VectorPrimitives.Name] = new(Pages: 2, A4,
            ["Vektorová grafika", "Cesty: přímky, křivky, oblouky a pravidla výplně", "Průhlednost tvarů a obrázku",
             "Opakované a zrcadlené přechody"],
            Extra: GradientsAreVectorGraphics),

        [GoldenCatalog.BoxAppearance.Name] = new(Pages: 1, A4,
            ["Vzhled boxů", "Modernizace skladu", "Zarovnání okraje: uvnitř, na hraně a vně boxu (tečkovaně hrana boxu)",
             "Čárkovaně", "Přesah −4", "Text pod překryvem zůstává čitelný", "Skupina 50 %", "Překryv 85 %"],
            Extra: OpacityIsATransparencyGroup),

        [GoldenCatalog.SvgGraphics.Name] = new(Pages: 1, A4,
            ["SVG grafika", "Modrý Kámen", "SOFTWARE A SLUŽBY ŘEHOŘ", SvgGraphics.ChartTitle, "Červenec", "Marže (relativně)",
             "Ikony nakreslené jako SVG (barva přes currentColor)"],
            Extra: SvgIsVectorGraphics),

        [GoldenCatalog.ThousandPages.Name] = new(Pages: ThousandPages.PageCount, A5,
            ["Sborník záznamů – zkušební dokument", "Oddíl 1"]),

        [GoldenCatalog.PagingFeatures.Name] = new(Pages: 5, A4,
            [PagingFeatures.Title, "Lichá strana – vnější okraj vpravo", "Sudá strana – vnější okraj vlevo",
             "Měřicí bod 64: vůle 0,03 mm, teplota ložiska 41 °C – v toleranci.", "Generální oprava linky L2",
             "Konec knihy záznamů – další záznamy pokračují v novém svazku."],
            Extra: PagingFeaturesArePlaced),

        [GoldenCatalog.ProjectOverview.Name] = new(Pages: 2, A4,
            [ProjectOverview.Title, ProjectOverview.BarChartTitle, ProjectOverview.LineChartTitle, ProjectOverview.OverlayNote,
             "ALFARIS", "Odhad prosince", "mil. Kč", "Struktura nákladů", "Integrace s ekonomickým systémem", "Probíhá",
             "Komentář projektové manažerky", "Kvalita kmenových dat", "Mgr. Tomáš Kubát, ředitel provozu"],
            PageXOfY: false,
            Extra: ProjectOverviewHasOddAndEvenPagesAndNoImages),

        [GoldenCatalog.ParagraphFeatures.Name] = new(Pages: 1, A4,
            [ParagraphFeatures.Title, "Výroční zpráva o činnosti za rok 2026",
             "Společnost v roce 2026 dokončila převod všech provozních agend do jednotného informačního systému.",
             "takže průměrná doba vyřízení klesla z pěti pracovních dnů na necelé dva.",
             "są przechowywane w jednym miejscu.", "Audit přístupů.", "2 460 950,50 Kč", ParagraphFeatures.Ligatures,
             "Tabulkové číslice: 1 111 111,11 Kč · 8 888 888,88 Kč"],
            Extra: ParagraphFeaturesAreLaidOut),

        [GoldenCatalog.TextEngine.Name] = new(Pages: 1, A4,
            [TextEngine.Title, TextEngine.Heading, "Čeština – do bloku, měkké spojovníky", "Polski – wyjustowany, dzielenie wyrazów",
             "Do bloku s hebrejskými a arabskými výrazy", "Kapitálky (Source Sans 3, funkce smcp)", "kterou účtárna zpracovala"],
            Extra: TextEngineIsLaidOut),
    };

    /// <summary>
    /// The first line of the justified, hyphenated Polish column ends at the right margin; the hyphenated runs and the
    /// right-to-left runs carry their text as /ActualText (no break hyphen in it); the clamped Arabic text ends with an
    /// ellipsis at the left of its last line; the ligature glyphs of the heading extract as letters.
    /// </summary>
    private static void TextEngineIsLaidOut(PdfDocument pdf)
    {
        var page = pdf.GetPage(1);
        var words = page.GetWords().ToList();
        var problems = new List<string>();

        var first = words.First(x => x.Text == "Rzeczpospolita");
        var lineEnd = words.Where(x => Math.Abs(x.BoundingBox.Bottom - first.BoundingBox.Bottom) < 1).Max(x => x.BoundingBox.Right);
        if (Math.Abs(lineEnd - (page.Width - 40)) > 1.5)
            problems.Add($"the justified first Polish line ends at x = {lineEnd:F1}, not at the right margin");

        if (!page.Letters.Any(x => x.Value.Length > 1))
            problems.Add("no ligature glyph (several letters in one glyph) was drawn");

        // the own writer (PDF 1.7) writes /ActualText for right-to-left runs and for lines that end with a break hyphen
        if (pdf.Version >= 1.7)
        {
            var actualTexts = new List<string>();
            Collect(page.GetMarkedContents());

            void Collect(IEnumerable<MarkedContentElement> elements)
            {
                foreach (var element in elements)
                {
                    if (element.ActualText is { } text)
                        actualTexts.Add(text);

                    Collect(element.Children);
                }
            }

            if (!actualTexts.Any(x => x.EndsWith("pań", StringComparison.Ordinal)))
                problems.Add($"the hyphenated Polish line has no /ActualText without its hyphen (found: {string.Join(" | ", actualTexts)})");
            if (actualTexts.Any(x => x.EndsWith('-')))
                problems.Add("an /ActualText ends with the break hyphen");
            if (!actualTexts.Any(x => x.Contains("החשבונית", StringComparison.Ordinal)))
                problems.Add("the Hebrew run has no /ActualText");
        }

        // the ellipsis ends the clamped Arabic text: three full stops (Noto Sans Arabic has no U+2026) at the left end
        var arabicLines = page.Letters.Where(x => x.Value.Length > 0 && x.Value[0] is >= '؀' and <= 'ۿ')
            .GroupBy(x => Math.Round(x.StartBaseLine.Y)).ToList();
        var lastArabicLine = arabicLines.OrderBy(x => x.Key).First().Key;
        var dots = page.Letters.Where(x => x.Value == "." && Math.Abs(x.StartBaseLine.Y - lastArabicLine) < 1).ToList();
        var leftmost = page.Letters.Where(x => Math.Abs(x.StartBaseLine.Y - lastArabicLine) < 1 && x.Value != " ").MinBy(x => x.StartBaseLine.X);
        if (dots.Count < 3 || leftmost?.Value != ".")
            problems.Add("the clamped Arabic text does not end with an ellipsis at the left of its last line");

        if (problems.Count > 0)
            throw new InvalidOperationException(string.Join("; ", problems));
    }

    /// <summary>
    /// The first line of the justified Czech paragraph starts at the indent and ends at the right margin; the long
    /// descriptions end with an ellipsis after two lines and their rest is not drawn; the ligature glyphs extract as letters.
    /// </summary>
    private static void ParagraphFeaturesAreLaidOut(PdfDocument pdf)
    {
        var page = pdf.GetPage(1);
        var words = page.GetWords().ToList();
        var problems = new List<string>();

        var first = words.First(x => x.Text == "Společnost");
        var last = words.First(x => x.Text == "systému.");
        if (Math.Abs(first.BoundingBox.Left - (40 + 18)) > 1.5)
            problems.Add($"the first line starts at x = {first.BoundingBox.Left:F1}, not at the 18 pt indent");
        if (Math.Abs(last.BoundingBox.Right - (page.Width - 40)) > 1.5)
            problems.Add($"the justified first line ends at x = {last.BoundingBox.Right:F1}, not at the right margin");

        var ellipses = words.Count(x => x.Text.EndsWith('…'));
        if (ellipses != 2)
            problems.Add($"{ellipses} descriptions end with an ellipsis, expected 2");
        if (words.Any(x => x.Text is "obsluhy" or "účet."))
            problems.Add("the clamped descriptions draw text after their second line");

        if (!page.Letters.Any(x => x.Value.Length > 1))
            problems.Add("no ligature glyph (several letters in one glyph) was drawn");

        // the own writer (PDF 1.7) gives the all-small-capitals line its text as /ActualText (one glyph for "K" and "k")
        var actualTexts = new List<string>();
        CollectActualTexts(page.GetMarkedContents());

        void CollectActualTexts(IEnumerable<MarkedContentElement> elements)
        {
            foreach (var element in elements)
            {
                if (element.ActualText is { } text)
                    actualTexts.Add(text);

                CollectActualTexts(element.Children);
            }
        }
        if (pdf.Version >= 1.7 && !actualTexts.Contains(ParagraphFeatures.AllSmallCaps))
            problems.Add($"the all-small-capitals line has no /ActualText with its text (found: {string.Join(" | ", actualTexts)})");

        if (problems.Count > 0)
            throw new InvalidOperationException(string.Join("; ", problems));
    }
    /// <summary>
    /// Odd pages have the odd header, even pages the even one; the note of the last page is only there; record card 6
    /// moved whole to page 2; the cell of the first job spans a page break (its notes continue on page 4).
    /// </summary>
    private static void PagingFeaturesArePlaced(PdfDocument pdf)
    {
        var pages = pdf.GetPages().Select(x => string.Join(" ", x.GetWords().Select(w => w.Text))).ToList();
        var problems = new List<string>();

        for (var i = 0; i < pages.Count; i++)
        {
            var odd = (i + 1) % 2 == 1;
            if (pages[i].Contains("Lichá strana") != odd || pages[i].Contains("Sudá strana") == odd)
                problems.Add($"page {i + 1} has the header of the wrong page parity");

            if (pages[i].Contains("Konec knihy") != (i == pages.Count - 1))
                problems.Add($"page {i + 1}: the last-page note is {(i == pages.Count - 1 ? "missing" : "shown")}");
        }

        if (!pages[1].Contains("Záznam č. 6") || pages[0].Contains("Záznam č. 6") || pages[0].Contains("Svářečka"))
            problems.Add("record card 6 should move whole to page 2");

        if (!pages[2].Contains("ZAK-2611") || !pages[3].Contains("Práce v sobotu jen po dohodě") ||
            pages[2].Contains("Práce v sobotu jen po dohodě"))
            problems.Add("the cell of job ZAK-2611 should continue from page 3 to page 4");

        if (problems.Count > 0)
            throw new InvalidOperationException(string.Join("; ", problems));
    }

    /// <summary>
    /// The watermark is real text drawn rotated by 45 degrees: PdfPig gives its letters an "other" orientation and does
    /// not join them into one word, so the rotated letters are read in content order.
    /// </summary>
    private static void RotatedTextIs(PdfDocument pdf, string expected)
    {
        var rotated = string.Concat(pdf.GetPage(1).Letters
            .Where(x => x.TextOrientation == TextOrientation.Other)
            .Select(x => x.Value));

        if (rotated != expected)
            throw new InvalidOperationException($"The rotated watermark text is '{rotated}', expected '{expected}'.");
    }

    /// <summary>
    /// The structure elements laid out as intended: paragraph 10 starts the second of two columns on page 1, the price
    /// list repeats its header in each of its six columns, and the stateless dynamic note differs on the last page.
    /// </summary>
    private static void StructureFeaturesLayout(PdfDocument pdf)
    {
        var tenth = pdf.GetPage(1).GetWords().First(x => x.Text == "10.");
        if (tenth.BoundingBox.Left < pdf.GetPage(1).Width / 2)
            throw new InvalidOperationException($"Paragraph 10 is at x = {tenth.BoundingBox.Left:F1}, not in the second column.");

        var headers = pdf.GetPages().Sum(page => page.GetWords().Count(x => x.Text == "Cena"));
        if (headers != 6)
            throw new InvalidOperationException($"The price list header is drawn {headers} times, expected once in each of 6 columns.");

        var last = pdf.NumberOfPages;
        foreach (var page in pdf.GetPages())
        {
            var expected = page.Number == last ? "Konec zpravodaje" : "Pokračování na další straně";
            if (!string.Join(" ", page.GetWords().Select(x => x.Text)).Contains(expected, StringComparison.Ordinal))
                throw new InvalidOperationException($"Page {page.Number} lacks the dynamic note '{expected}'.");
        }
    }

    /// <summary>The document carries exactly one attachment, with this name and these bytes (the e-invoice XML).</summary>
    private static Action<PdfDocument> AttachmentIs(string name, byte[] content) => pdf =>
    {
        if (!pdf.Advanced.TryGetEmbeddedFiles(out var files) || files.Count != 1)
            throw new InvalidOperationException($"The document should carry one attachment, '{name}'.");

        if (files[0].Name != name || !files[0].Bytes.SequenceEqual(content))
            throw new InvalidOperationException($"The attachment is '{files[0].Name}' ({files[0].Bytes.Length} B), expected '{name}' ({content.Length} B).");
    };

    /// <summary>In a right-to-left row the first item ("1. pevná") is on the right of the last one ("3. pevná").</summary>
    /// <summary>The gradients of page 2 are vector graphics (shading patterns), not images.</summary>
    private static void GradientsAreVectorGraphics(PdfDocument pdf)
    {
        if (pdf.GetPage(2).GetImages().Any())
            throw new InvalidOperationException("The gradients of page 2 must be shadings, not images.");
    }

    /// <summary>
    /// The own writer paints group opacity as transparency group form XObjects on page 1, and the text drawn inside them is
    /// still text (it is extracted above); the Skia writer's PDF has its own groups, so only the presence of forms is checked.
    /// </summary>
    private static void OpacityIsATransparencyGroup(PdfDocument pdf)
    {
        var resources = pdf.GetPage(1).Dictionary.Get<DictionaryToken>(NameToken.Resources, pdf.Structure.TokenScanner);
        if (!resources.TryGet(NameToken.Xobject, pdf.Structure.TokenScanner, out DictionaryToken? xObjects) ||
            !xObjects.Data.Values.Any(x => x is IndirectReferenceToken reference &&
                pdf.Structure.GetObject(reference.Data).Data is StreamToken stream &&
                stream.StreamDictionary.Data.TryGetValue(NameToken.Subtype.Data, out var subtype) && Equals(subtype, NameToken.Form)))
        {
            throw new InvalidOperationException("The page should paint its opacity groups as form XObjects.");
        }
    }

    private static void SvgIsVectorGraphics(PdfDocument pdf)
    {
        if (pdf.GetPage(1).GetImages().Any())
            throw new InvalidOperationException("The SVG images must be drawn as vector graphics, not as images.");
    }

    /// <summary>
    /// The odd page has the full header with the logo and its page number on the right, the even page the compact header and
    /// its page number on the left; the overlay note and the watermark are transparency groups; no page draws an image
    /// (the logo and the charts are SVG vector graphics, the document has no <c>Canvas</c> element).
    /// </summary>
    private static void ProjectOverviewHasOddAndEvenPagesAndNoImages(PdfDocument pdf)
    {
        var first = string.Join(" ", pdf.GetPage(1).GetWords().Select(x => x.Text));
        var second = string.Join(" ", pdf.GetPage(2).GetWords().Select(x => x.Text));

        if (!first.Contains("Přehled projektu · 4. čtvrtletí 2026", StringComparison.Ordinal) || first.Contains("· přehled projektu,", StringComparison.Ordinal))
            throw new InvalidOperationException("Page 1 (odd) should have the full header only.");
        if (!second.Contains("· přehled projektu, 4. čtvrtletí 2026", StringComparison.Ordinal) || second.Contains("Přehled projektu · 4.", StringComparison.Ordinal))
            throw new InvalidOperationException("Page 2 (even) should have the compact header only.");
        if (!first.Contains("Strana 1 z 2", StringComparison.Ordinal) || !second.Contains("Strana 2 z 2", StringComparison.Ordinal))
            throw new InvalidOperationException("Both pages should have their page numbers.");

        foreach (var page in pdf.GetPages())
        {
            if (page.GetImages().Any())
                throw new InvalidOperationException($"Page {page.Number} should draw no image: the logo and the charts are vector graphics.");
        }
    }
    private static void RightToLeftRowIsMirrored(PdfDocument pdf)
    {
        var words = pdf.GetPage(1).GetWords().ToList();
        var first = words.Single(x => x.Text == "1.");
        var last = words.Single(x => x.Text == "3.");

        if (first.BoundingBox.Left <= last.BoundingBox.Left)
            throw new InvalidOperationException(
                $"The first row item is at x = {first.BoundingBox.Left:F1}, left of the last one at x = {last.BoundingBox.Left:F1}: the row is not mirrored.");
    }

    /// <summary>
    /// The text of the bidi document read in content order with the <c>/ActualText</c> of right-to-left runs (what an
    /// extractor that honours ActualText reads) contains every sentence in logical order. Spaces are ignored (a space at
    /// the end of a line is not drawn), and so are the bidi controls of the isolate (they draw nothing).
    /// </summary>
    private static void BidiTextExtractsInLogicalOrder(PdfDocument pdf)
    {
        var text = Normalize(LogicalText(pdf.GetPage(1)));
        var sentences = new[]
            {
                BidiText.CzechSentence, BidiText.PolishSentence, BidiText.HebrewParagraph, BidiText.ArabicParagraph,
                BidiText.HebrewBrackets, BidiText.CzechBrackets, BidiText.Isolated, BidiText.NotIsolated
            }
            .Concat(BidiText.Rows.SelectMany(x => new[] { x.Text, x.Amount }));

        var missing = sentences.Where(x => !text.Contains(Normalize(x), StringComparison.Ordinal)).ToList();

        if (missing.Count > 0)
            throw new InvalidOperationException($"Not extracted in logical order: {string.Join(" | ", missing)}{Environment.NewLine}Extracted: {text}");

        static string Normalize(string value) => new(value.Where(c => c is not (' ' or '\u00A0') && c is not ('\u2066' or '\u2067' or '\u2068' or '\u2069')).ToArray());
    }

    /// <summary>The letters of a page in content order, those of a marked-content sequence with ActualText replaced by it.</summary>
    internal static string LogicalText(Page page)
    {
        var replaced = new Dictionary<(string, double, double), int>();
        var actualTexts = new List<string>();

        foreach (var element in page.GetMarkedContents())
            Collect(element);

        var builder = new System.Text.StringBuilder();
        var emitted = new HashSet<int>();

        foreach (var letter in page.Letters)
        {
            if (replaced.TryGetValue(Key(letter), out var index))
            {
                if (emitted.Add(index))
                    builder.Append(actualTexts[index]);

                continue;
            }

            builder.Append(letter.Value);
        }

        return builder.ToString();

        void Collect(MarkedContentElement element)
        {
            if (element.ActualText != null)
            {
                actualTexts.Add(element.ActualText);

                foreach (var letter in AllLetters(element))
                    replaced[Key(letter)] = actualTexts.Count - 1;

                return;
            }

            foreach (var child in element.Children)
                Collect(child);
        }

        static IEnumerable<Letter> AllLetters(MarkedContentElement element) => element.Letters.Concat(element.Children.SelectMany(AllLetters));

        static (string, double, double) Key(Letter letter) =>
            (letter.Value, Math.Round(letter.StartBaseLine.X, 3), Math.Round(letter.StartBaseLine.Y, 3));
    }

    /// <summary>
    /// The AcroForm read back by PdfPig: the fields in order with their type (<c>/FT</c>) and flags (<c>/Ff</c>), each with one
    /// printable widget on page 1 that has a normal appearance stream.
    /// </summary>
    private static Action<PdfDocument> FormFieldsAre(params (string Name, string Type, int? Flags)[] expected) => pdf =>
    {
        if (!pdf.TryGetForm(out var form))
            throw new InvalidOperationException("The document has no AcroForm.");

        var scanner = pdf.Structure.TokenScanner;
        var actual = form.Fields.Select(field => (
            Name: field.Information.PartialName ?? "?",
            Type: field.Dictionary.Get<NameToken>(NameToken.Ft, scanner).Data,
            Flags: field.Dictionary.TryGet(NameToken.Create("Ff"), scanner, out NumericToken? flags) ? flags?.Int : null)).ToList();

        if (!actual.SequenceEqual(expected))
            throw new InvalidOperationException($"The form fields are {string.Join(", ", actual)}, expected {string.Join(", ", expected)}.");

        var widgets = pdf.GetPage(1).GetAnnotations().Where(x => x.Type == AnnotationType.Widget).ToList();
        if (widgets.Count != expected.Length || widgets.Any(x => !x.AnnotationDictionary.ContainsKey(NameToken.Ap) || x.Flags != AnnotationFlags.Print))
            throw new InvalidOperationException("Every field has one printable widget with an appearance on page 1.");
    };

    /// <summary>The document outline read back by PdfPig: titles, nesting and the page of every item, in order.</summary>
    private static Action<PdfDocument> OutlineIs(IReadOnlyList<ReportWithOutline.OutlineItem> expected) => pdf =>
    {
        if (!pdf.TryGetBookmarks(out var bookmarks))
            throw new InvalidOperationException("The document has no outline.");

        var actual = Describe(bookmarks.Roots.Select(ToItem).ToList());
        var wanted = Describe(expected);

        if (actual != wanted)
            throw new InvalidOperationException($"The outline differs.\nExpected:\n{wanted}\nActual:\n{actual}");

        static ReportWithOutline.OutlineItem ToItem(BookmarkNode node) => new(
            node.Title,
            (node as DocumentBookmarkNode)?.PageNumber ?? -1,
            node.Children.Count == 0 ? null : node.Children.Select(ToItem).ToArray());

        static string Describe(IEnumerable<ReportWithOutline.OutlineItem> items, int depth = 0) => string.Concat(items.Select(x =>
            $"{new string(' ', depth * 2)}{x.Title} (page {x.Page})\n" + Describe(x.Children ?? [], depth + 1)));
    };
}