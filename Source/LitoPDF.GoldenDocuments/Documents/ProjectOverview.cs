using System.Globalization;
using System.Text;
using LitoPDF.Drawing;
using LitoPDF.Fluent;
using LitoPDF.Helpers;
using LitoPDF.Infrastructure;

namespace LitoPDF.GoldenDocuments.Documents;

/// <summary>
/// A two-page business report of a fictional company (Alfaris s.r.o., project Meridian) that combines the features of the
/// batch: an SVG logo, KPI cards with rounded corners, gradient headers and soft shadows, an SVG bar chart, an SVG donut and
/// an SVG line chart with text labels, a table in a rounded clipped container, a semi-transparent overlay note (group
/// opacity), a "DRAFT" watermark rotated around the page centre, a two-column section (<c>MultiColumn</c>), different headers
/// and footers on odd and even pages and page numbers. Everything is vector graphics or text: the document never uses the
/// <c>Canvas</c> element and draws no image (only the blur of the shadows is a raster, inside their soft masks).
/// </summary>
public sealed class ProjectOverview : IDocument
{
    public const string Title = "Meridian – nový skladový systém";
    public const string BarChartTitle = "Náklady po měsících (tis. Kč)";
    public const string LineChartTitle = "Kumulované odpracované hodiny";
    public const string OverlayNote = "Prognóza k 26. 2. 2027";

    private const string Ink = "#1F2933";
    private const string Muted = "#616E7C";
    private const string Line = "#D9E2EC";
    private const string Navy = "#0B3954";
    private const string Blue = "#1E6FD9";
    private const string Teal = "#0F8B8D";
    private const string Amber = "#E08E0B";
    private const string Green = "#2E8B57";
    private const string Red = "#C2364B";
    private const string CardShadow = "#2E0B3954";

    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    public DocumentMetadata GetMetadata() => Fixed.Metadata("Přehled projektu Meridian – 4. čtvrtletí 2026");

    public void Compose(IDocumentContainer container) => container.Page(page =>
    {
        page.Size(PageSizes.A4);
        page.MarginHorizontal(40);
        page.MarginVertical(32);
        page.PageColor("#F5F7FA");
        page.DefaultTextStyle(x => x.FontSize(9).FontColor(Ink));

        page.Header().Column(header =>
        {
            header.Item().ShowOnOddPages().Element(OddHeader);
            header.Item().ShowOnEvenPages().Element(EvenHeader);
        });

        page.Foreground().RotateAroundCenter(-35).AlignCenter().AlignMiddle()
            .Text("DRAFT").FontSize(150).Bold().LetterSpacing(0.08f).FontColor("#149AA5B1");

        page.Content().PaddingVertical(10).Column(column =>
        {
            column.Spacing(14);
            FirstPage(column);
            column.Item().PageBreak();
            SecondPage(column);
        });

        page.Footer().Column(footer =>
        {
            footer.Item().ShowOnOddPages().Element(c => Footer(c, pageNumberRight: true));
            footer.Item().ShowOnEvenPages().Element(c => Footer(c, pageNumberRight: false));
        });
    });

    #region Page frame

    private static void OddHeader(IContainer container) =>
        container.PaddingBottom(10).BorderBottom(1).BorderColor(Line).Row(row =>
        {
            row.ConstantItem(150).AlternativeText("Logo Alfaris s.r.o.").Svg(Logo, ImageScaling.FitWidth);
            row.RelativeItem().AlignRight().AlignMiddle().Column(column =>
            {
                column.Item().AlignRight().Text("Přehled projektu · 4. čtvrtletí 2026").FontSize(11).SemiBold().FontColor(Navy);
                column.Item().AlignRight().Text("Stav k 10. 12. 2026 · MRD-Q4-2026").FontSize(8).FontColor(Muted);
            });
        });

    private static void EvenHeader(IContainer container) =>
        container.PaddingBottom(8).BorderBottom(1).BorderColor(Line).Row(row =>
        {
            row.RelativeItem().AlignMiddle().Text(text =>
            {
                text.Span("Meridian").SemiBold().FontColor(Navy);
                text.Span(" · přehled projektu, 4. čtvrtletí 2026").FontColor(Muted);
            });
            row.ConstantItem(112).AlternativeText("Logo Alfaris s.r.o.").Svg(Logo, ImageScaling.FitWidth);
        });

    private static void Footer(IContainer container, bool pageNumberRight) =>
        container.PaddingTop(6).BorderTop(1).BorderColor(Line).PaddingTop(5).Row(row =>
        {
            if (pageNumberRight)
            {
                row.RelativeItem().Text("Alfaris s.r.o. · interní dokument").FontSize(7.5f).FontColor(Muted);
                row.RelativeItem().AlignRight().Element(PageNumber);
            }
            else
            {
                row.RelativeItem().Element(PageNumber);
                row.RelativeItem().AlignRight().Text("Alfaris s.r.o. · interní dokument").FontSize(7.5f).FontColor(Muted);
            }
        });

    private static void PageNumber(IContainer container) =>
        container.Text(text =>
        {
            text.DefaultTextStyle(x => x.FontSize(7.5f).FontColor(Muted));
            text.Span("Strana ");
            text.CurrentPageNumber().SemiBold().FontColor(Ink);
            text.Span(" z ");
            text.TotalPages();
        });

    #endregion

    #region Page 1

    private static void FirstPage(ColumnDescriptor column)
    {
        column.Item().Row(row =>
        {
            row.Spacing(18);
            row.RelativeItem(3).Column(intro =>
            {
                intro.Spacing(3);
                intro.Item().Heading(1, Title).Text(Title).FontSize(17).Bold().FontColor(Navy);
                intro.Item().PaddingBottom(2).Text("Zavedení skladového systému ve dvou distribučních centrech Alfaris s.r.o.")
                    .FontColor(Muted);
                intro.Item().Element(c => Field(c, "Zadavatel", "Provozní úsek Alfaris s.r.o."));
                intro.Item().Element(c => Field(c, "Projektová manažerka", "Ing. Jana Veselá"));
                intro.Item().Element(c => Field(c, "Období", "1. 3. 2026 – 26. 2. 2027"));
                intro.Item().PaddingTop(3).Row(badges =>
                {
                    badges.Spacing(6);
                    badges.AutoItem().Element(c => Badge(c, "V realizaci", "#DCEBFB", Blue));
                    badges.AutoItem().Element(c => Badge(c, "Riziko: střední", "#FDF0D9", "#9A5B00"));
                    badges.AutoItem().Element(c => Badge(c, "Rozpočet v limitu", "#DDF1E5", Green));
                });
            });
            row.RelativeItem(2).CornerRadius(8).BorderLeft(4).BorderLeftColor(Teal).BorderAlignmentInside()
                .Background("#E6F4F4").Padding(10).PaddingLeft(14).Column(summary =>
                {
                    summary.Spacing(4);
                    summary.Item().Text("Shrnutí").SemiBold().FontColor(Teal);
                    summary.Item().Text("Sedm z devíti milníků je splněno. Náklady odpovídají plánu, odpracované hodiny jsou " +
                        "o 7 % pod plánem k datu. Pilotní provoz v centru Brno začal 1. 12. 2026.").LineHeight(1.3f);
                });
        });

        column.Item().Row(row =>
        {
            row.Spacing(12);
            row.RelativeItem().Element(c => Kpi(c, "Rozpočet", Navy, Blue, "4,80 mil. Kč", "schváleno 15. 2. 2026", null));
            row.RelativeItem().Element(c => Kpi(c, "Čerpání", "#0B6E70", Teal, "3,12 mil. Kč", "65 % rozpočtu", 0.65f));
            row.RelativeItem().Element(c => Kpi(c, "Odpracováno", "#B86E00", Amber, "2 486 h", "plán k datu 2 680 h", 0.64f));
            row.RelativeItem().Element(c => Kpi(c, "Milníky", "#236B43", Green, "7 / 9", "další: pilotní provoz", 0.78f));
        });

        column.Item().Row(row =>
        {
            row.Spacing(12);
            row.RelativeItem(7).Element(c => ChartCard(c, BarChartTitle, chart =>
            {
                chart.Item().AlternativeText("Sloupcový graf plánovaných a skutečných nákladů od července do prosince 2026")
                    .Svg(BarChart, ImageScaling.FitWidth);
            }));
            row.RelativeItem(5).Element(c => ChartCard(c, "Struktura nákladů", chart =>
            {
                chart.Item().PaddingTop(8).Row(donut =>
                {
                    donut.ConstantItem(104).AlternativeText("Prstencový graf struktury nákladů podle činností")
                        .Svg(DonutChart, ImageScaling.FitWidth);
                    donut.RelativeItem().PaddingLeft(10).AlignMiddle().Element(DonutLegend);
                });
            }));
        });

        column.Item().Element(c => SectionTitle(c, "Milníky"));
        column.Item().Element(Milestones);
    }

    private static void Field(IContainer container, string label, string value) =>
        container.Row(row =>
        {
            row.ConstantItem(118).Text(label).FontColor(Muted);
            row.RelativeItem().Text(value).SemiBold();
        });

    private static void Badge(IContainer container, string text, string background, string color) =>
        container.CornerRadius(9).Background(background).PaddingHorizontal(8).PaddingVertical(3)
            .Text(text).FontSize(7.5f).SemiBold().FontColor(color);

    /// <summary>A KPI card: white, rounded, a soft shadow, a gradient header with the same top corners, an optional progress bar.</summary>
    private static void Kpi(IContainer container, string label, string from, string to, string value, string note, float? progress) =>
        container.Shadow(CardShadow, 0, 3, 10).CornerRadius(10).Background(Colors.White).Column(card =>
        {
            card.Item().CornerRadius(10, 10, 0, 0).BackgroundLinearGradient(0, from, to).PaddingHorizontal(10).PaddingVertical(6)
                .Text(label.ToUpperInvariant()).FontSize(7.5f).SemiBold().LetterSpacing(0.06f).FontColor(Colors.White);

            card.Item().PaddingHorizontal(10).PaddingTop(6).PaddingBottom(8).Column(body =>
            {
                body.Spacing(3);
                body.Item().Text(value).FontSize(16).Bold().FontColor(Ink);
                body.Item().Text(note).FontSize(7.5f).FontColor(Muted);
                body.Item().PaddingTop(4).Height(5).CornerRadius(2.5f).Background("#E4E9F0").Row(bar =>
                {
                    if (progress is not { } share)
                        return;

                    bar.RelativeItem(share).Height(5).CornerRadius(2.5f).BackgroundLinearGradient(0, from, to);
                    bar.RelativeItem(1 - share);
                });
            });
        });

    private static void ChartCard(IContainer container, string title, Action<ColumnDescriptor> content) =>
        container.Shadow(CardShadow, 0, 2, 8).CornerRadius(10).Background(Colors.White).Padding(12).Column(card =>
        {
            card.Spacing(6);
            card.Item().Text(title).FontSize(10).SemiBold().FontColor(Navy);
            content(card);
        });

    private static void SectionTitle(IContainer container, string title) =>
        container.Heading(2, title).Text(title).FontSize(12).SemiBold().FontColor(Navy);

    private static readonly (string Label, int Percent, string Color)[] CostShares =
    [
        ("Vývoj", 46, Blue),
        ("Testování", 18, Teal),
        ("Analýza", 14, Amber),
        ("Infrastruktura", 12, "#7B61C4"),
        ("Řízení", 10, "#9AA5B1"),
    ];

    private static void DonutLegend(IContainer container) =>
        container.Column(legend =>
        {
            legend.Spacing(5);
            foreach (var (label, percent, color) in CostShares)
            {
                legend.Item().Row(row =>
                {
                    row.ConstantItem(13).AlignMiddle().Width(8).Height(8).CornerRadius(2).Background(color);
                    row.RelativeItem().Text(label).FontSize(8);
                });
            }
        });

    private static readonly (string Code, string Name, string Due, string State, float Done)[] MilestoneRows =
    [
        ("M1", "Analýza požadavků", "31. 3. 2026", "Splněno", 1),
        ("M2", "Návrh architektury", "30. 4. 2026", "Splněno", 1),
        ("M3", "Prototyp skladových operací", "12. 6. 2026", "Splněno", 1),
        ("M4", "Datový model a migrace dat", "31. 7. 2026", "Splněno", 1),
        ("M5", "Integrace s ekonomickým systémem", "30. 9. 2026", "Splněno", 1),
        ("M6", "Uživatelské rozhraní terminálů", "30. 10. 2026", "Splněno", 1),
        ("M7", "Výkonnostní testy", "27. 11. 2026", "Splněno", 1),
        ("M8", "Pilotní provoz Brno", "29. 1. 2027", "Probíhá", 0.4f),
        ("M9", "Předání do provozu", "26. 2. 2027", "Plánováno", 0),
    ];

    private const float HeaderHeight = 22;

    /// <summary>
    /// The milestones in a rounded container that clips the header band and the row stripes. The header band is one
    /// rectangle behind the header cells, so no renderer shows seams between the dark cell backgrounds.
    /// </summary>
    private static void Milestones(IContainer container) =>
        container.Shadow(CardShadow, 0, 2, 8).CornerRadius(10).Border(1).BorderColor(Line).BorderAlignmentInside()
            .Background(Colors.White).ClipContent().Layers(layers =>
            {
                layers.Layer().AlignTop().Height(HeaderHeight).Background(Navy);
                layers.PrimaryLayer().Element(MilestoneTable);
            });

    private static void MilestoneTable(IContainer container) =>
        container.Table(table =>
            {
                table.ColumnsDefinition(columns =>
                {
                    columns.ConstantColumn(42);
                    columns.RelativeColumn();
                    columns.ConstantColumn(82);
                    columns.ConstantColumn(84);
                    columns.ConstantColumn(118);
                });

                table.Header(header =>
                {
                    foreach (var (text, right) in new[] { ("Kód", false), ("Milník", false), ("Termín", true), ("Stav", false), ("Plnění", false) })
                    {
                        var cell = header.Cell().Height(HeaderHeight).PaddingHorizontal(8).AlignMiddle();
                        (right ? cell.AlignRight() : cell).Text(text).FontSize(8).SemiBold().FontColor(Colors.White);
                    }
                });

                for (var i = 0; i < MilestoneRows.Length; i++)
                {
                    var (code, name, due, state, done) = MilestoneRows[i];
                    var stripe = i % 2 == 0 ? Colors.White : "#F3F6FA";

                    table.Cell().Element(c => Cell(c, stripe)).Text(code).SemiBold().FontColor(Muted);
                    table.Cell().Element(c => Cell(c, stripe)).Text(name);
                    table.Cell().Element(c => Cell(c, stripe)).AlignRight().Text(due);
                    table.Cell().Element(c => Cell(c, stripe)).AlignLeft().Element(c => State(c, state));
                    table.Cell().Element(c => Cell(c, stripe)).Element(c => Progress(c, done));
                }
            });

    private static IContainer Cell(IContainer container, string background) =>
        container.Background(background).BorderTop(0.5f).BorderColor("#E4E9F0").PaddingVertical(3.5f).PaddingHorizontal(8).AlignMiddle().DefaultTextStyle(x => x.FontSize(8.5f));

    private static void State(IContainer container, string state)
    {
        var (background, color) = state switch
        {
            "Splněno" => ("#DDF1E5", Green),
            "Probíhá" => ("#DCEBFB", Blue),
            _ => ("#EEF1F5", Muted),
        };

        container.ShrinkHorizontal().CornerRadius(7).Background(background).PaddingHorizontal(7).PaddingVertical(1.5f)
            .Text(state).FontSize(7.5f).SemiBold().FontColor(color);
    }

    private static void Progress(IContainer container, float done) =>
        container.Row(row =>
        {
            row.Spacing(6);
            row.RelativeItem().AlignMiddle().Height(5).CornerRadius(2.5f).Background("#E4E9F0").Row(bar =>
            {
                if (done > 0)
                    bar.RelativeItem(done).Height(5).CornerRadius(2.5f).Background(done >= 1 ? Green : Blue);
                if (done < 1)
                    bar.RelativeItem(1 - done);
            });
            row.ConstantItem(30).AlignRight().Text($"{done * 100:0} %").FontSize(7.5f).FontColor(Muted);
        });

    #endregion

    #region Page 2

    private static void SecondPage(ColumnDescriptor column)
    {
        column.Item().Element(c => SectionTitle(c, "Odpracované hodiny a prognóza"));
        column.Item().Shadow(CardShadow, 0, 2, 8).CornerRadius(10).Background(Colors.White).Padding(12).Layers(layers =>
        {
            layers.PrimaryLayer().Column(card =>
            {
                card.Spacing(6);
                card.Item().AlignRight().Text(LineChartTitle).FontSize(10).SemiBold().FontColor(Navy);
                card.Item().AlternativeText("Spojnicový graf plánovaných, skutečných a očekávaných kumulovaných hodin od března 2026 do února 2027")
                    .Svg(LineChart, ImageScaling.FitWidth);
            });

            // a semi-transparent note over the empty upper left part of the plot: the grid shows through it
            layers.Layer().PaddingTop(24).PaddingLeft(46).Width(218).AlignTop().Opacity(0.88f).Shadow("#260B3954", 0, 2, 6).CornerRadius(8)
                .Background(Colors.White).Border(1).BorderColor("#BFD4EE").BorderAlignmentInside().PaddingVertical(7).PaddingHorizontal(9)
                .Column(note =>
                {
                    note.Spacing(1);
                    note.Item().Text(OverlayNote).FontSize(8.5f).SemiBold().FontColor(Blue);
                    note.Item().Text("Očekáváno 4 050 h, o 150 h (3,8 %) nad plánem; navýšení kryje rezerva rozpočtu.")
                        .FontSize(7.5f).LineHeight(1.2f).FontColor(Ink);
                });
        });

        column.Item().Element(c => SectionTitle(c, "Komentář projektové manažerky"));
        column.Item().MultiColumn(multi =>
        {
            multi.Columns(2);
            multi.Spacing(22);
            multi.Divider(0.75f, Line);
            multi.Balanced();
            multi.Content().Column(text =>
            {
                text.Spacing(7);
                foreach (var paragraph in Commentary)
                    text.Item().Text(paragraph).LineHeight(1.35f);
            });
        });

        column.Item().Element(c => SectionTitle(c, "Rizika a opatření"));
        column.Item().Row(row =>
        {
            row.Spacing(12);
            row.RelativeItem().Element(c => Risk(c, "Vysoké", Red, "Dostupnost terminálů",
                "Dodávka 40 ručních terminálů se posunula na 8. 1. 2027.", "Zapůjčení 15 kusů od dodavatele na pilotní provoz."));
            row.RelativeItem().Element(c => Risk(c, "Střední", Amber, "Kvalita kmenových dat",
                "U 6 % položek chybí rozměry a hmotnosti pro plánování zakládání.", "Doplnění dat při inventuře v lednu 2027."));
            row.RelativeItem().Element(c => Risk(c, "Nízké", Green, "Zaškolení směn",
                "Noční směna absolvovala zatím polovinu školení.", "Dvě doplňková školení v prosinci 2026."));
        });

        column.Item().Element(c => SectionTitle(c, "Další kroky"));
        column.Item().Row(row =>
        {
            row.Spacing(12);
            row.RelativeItem().Element(c => Step(c, "1", "Vyhodnotit pilotní provoz", "do 29. 1. 2027"));
            row.RelativeItem().Element(c => Step(c, "2", "Schválit druhé centrum", "do 5. 2. 2027"));
            row.RelativeItem().Element(c => Step(c, "3", "Předat systém do provozu", "do 26. 2. 2027"));
        });

        column.Item().Row(row =>
        {
            row.Spacing(24);
            row.RelativeItem().Element(c => Signature(c, "Zpracovala", "Ing. Jana Veselá, projektová manažerka"));
            row.RelativeItem().Element(c => Signature(c, "Schválil", "Mgr. Tomáš Kubát, ředitel provozu"));
        });
    }

    private static readonly string[] Commentary =
    [
        "Projekt Meridian ve čtvrtém čtvrtletí dokončil výkonnostní testy a zahájil pilotní provoz v distribučním centru Brno. " +
        "Systém zpracoval za první týden 18 400 skladových pohybů bez odstávky; průměrná doba potvrzení pohybu je 0,4 s.",
        "Náklady za červenec až listopad jsou o 1,2 % nad plánem, hlavně kvůli rozšíření integrace s ekonomickým systémem " +
        "o reklamace. Prosincové náklady odhadujeme na 655 tis. Kč, takže celkové čerpání zůstane v rámci schváleného rozpočtu.",
        "Odpracované hodiny zaostávají za plánem o 194 h, protože se část testování přesunula do pilotního provozu. Do konce " +
        "projektu počítáme s navýšením o 150 h; rezerva rozpočtu je 280 tis. Kč a navýšení pokryje.",

        "Pro druhé centrum v Ostravě doporučujeme stejný postup nasazení s dvoutýdenním souběhem starého a nového systému. " +
        "O termínu rozhodne řídicí výbor 5. 2. 2027 podle výsledků pilotního provozu.",
    ];

    private static void Risk(IContainer container, string level, string color, string title, string description, string measure) =>
        container.Shadow(CardShadow, 0, 2, 6).CornerRadius(8).BorderLeft(4).BorderLeftColor(color).BorderAlignmentInside()
            .Background(Colors.White).Padding(10).PaddingLeft(13).Column(card =>
            {
                card.Spacing(3);
                card.Item().Row(head =>
                {
                    head.RelativeItem().Text(title).SemiBold();
                    head.AutoItem().Text(level).FontSize(7.5f).SemiBold().FontColor(color);
                });
                card.Item().Text(description).FontSize(8).LineHeight(1.25f).FontColor(Muted);
                card.Item().Text(text =>
                {
                    text.DefaultTextStyle(x => x.FontSize(8).LineHeight(1.25f));
                    text.Span("Opatření: ").SemiBold();
                    text.Span(measure);
                });
            });

    private static void Step(IContainer container, string number, string title, string due) =>
        container.CornerRadius(8).Background("#EAF1FB").Padding(9).Row(row =>
        {
            row.ConstantItem(22).AlignMiddle().Width(22).Height(22).CornerRadius(11).BackgroundLinearGradient(45, Navy, Blue)
                .AlignCenter().AlignMiddle().Text(number).FontSize(10).Bold().FontColor(Colors.White);
            row.RelativeItem().PaddingLeft(8).Column(text =>
            {
                text.Item().Text(title).SemiBold();
                text.Item().Text(due).FontSize(8).FontColor(Muted);
            });
        });

    private static void Signature(IContainer container, string role, string name) =>
        container.Column(column =>
        {
            column.Item().Height(26);
            column.Item().BorderTop(0.75f).BorderColor(Muted).PaddingTop(3).Text(role).FontSize(7.5f).FontColor(Muted);
            column.Item().Text(name).FontSize(8.5f);
        });

    #endregion

    #region SVG graphics

    private static string N(double value) => value.ToString("0.##", Invariant);

    /// <summary>The company logo: a rounded mark with a gradient, a stylised "A" with a horizon, and the word mark as SVG text.</summary>
    private static readonly SvgImage Logo = SvgImage.FromText($$"""
        <svg xmlns="http://www.w3.org/2000/svg" width="240" height="64" viewBox="0 0 240 64">
          <defs>
            <linearGradient id="mark" x1="0" y1="0" x2="1" y2="1">
              <stop offset="0" stop-color="{{Blue}}"/><stop offset="1" stop-color="{{Navy}}"/>
            </linearGradient>
            <linearGradient id="horizon" x1="0" y1="0" x2="1" y2="0">
              <stop offset="0" stop-color="#5FD3D5"/><stop offset="1" stop-color="#FFFFFF"/>
            </linearGradient>
          </defs>
          <rect x="2" y="4" width="56" height="56" rx="14" fill="url(#mark)"/>
          <path d="M15 47 L30 15 L45 47" fill="none" stroke="#FFFFFF" stroke-width="5.5" stroke-linecap="round" stroke-linejoin="round"/>
          <path d="M11 38 C22 31 38 31 49 38" fill="none" stroke="url(#horizon)" stroke-width="3.5" stroke-linecap="round"/>
          <text x="70" y="36" font-family="Lato" font-size="27" font-weight="700" fill="{{Navy}}" letter-spacing="1">ALFARIS</text>
          <text x="71" y="53" font-family="Lato" font-size="11" fill="{{Muted}}">s.r.o. · logistické systémy</text>
        </svg>
        """);

    private static readonly string[] HalfYear = ["Čvc", "Srp", "Zář", "Říj", "Lis", "Pro"];
    private static readonly int[] PlannedCosts = [480, 520, 560, 610, 590, 640];
    private static readonly int[] ActualCosts = [455, 548, 571, 596, 622, 655];

    /// <summary>Planned and actual costs per month as grouped bars; December's actual is a forecast (translucent, dashed).</summary>
    private static readonly SvgImage BarChart = SvgImage.FromText(CreateBarChart());

    private static string CreateBarChart()
    {
        const double left = 52, right = 450, top = 14, bottom = 180, max = 700;
        double Y(double value) => bottom - value / max * (bottom - top);

        var svg = new StringBuilder();
        svg.Append("""
            <svg xmlns="http://www.w3.org/2000/svg" width="460" height="222" viewBox="0 0 460 222" font-family="Lato">
              <defs>
                <linearGradient id="actual" x1="0" y1="0" x2="0" y2="1">
            """);
        svg.Append($"""<stop offset="0" stop-color="#4C8FE6"/><stop offset="1" stop-color="{Blue}"/></linearGradient></defs>""");
        svg.Append("<g font-size=\"13\" fill=\"" + Muted + "\" text-anchor=\"end\">");

        for (var v = 0; v <= max; v += 100)
        {
            var y = Y(v);
            svg.Append($"""<path d="M{N(left)} {N(y)} H{N(right)}" stroke="{(v == 0 ? "#9AA5B1" : "#E4E9F0")}" stroke-width="1"/>""");
            svg.Append($"""<text x="{N(left - 8)}" y="{N(y + 4.5)}">{v}</text>""");
        }

        svg.Append("</g>");

        var group = (right - left) / HalfYear.Length;
        for (var i = 0; i < HalfYear.Length; i++)
        {
            var x = left + group * i + group / 2;
            var planY = Y(PlannedCosts[i]);
            var actualY = Y(ActualCosts[i]);
            var forecast = i == HalfYear.Length - 1;

            svg.Append($"""<rect x="{N(x - 24)}" y="{N(planY)}" width="22" height="{N(bottom - planY)}" rx="3" fill="#C9D8EC"/>""");
            svg.Append(forecast
                ? $"""<rect x="{N(x + 2)}" y="{N(actualY)}" width="22" height="{N(bottom - actualY)}" rx="3" fill="{Blue}" fill-opacity="0.3" stroke="{Blue}" stroke-width="1.2" stroke-dasharray="4 3"/>"""
                : $"""<rect x="{N(x + 2)}" y="{N(actualY)}" width="22" height="{N(bottom - actualY)}" rx="3" fill="url(#actual)"/>""");
            svg.Append($"""<text x="{N(x + 13)}" y="{N(actualY - 5)}" font-size="12" font-weight="700" fill="{Ink}" text-anchor="middle">{ActualCosts[i]}</text>""");
            svg.Append($"""<text x="{N(x)}" y="{N(bottom + 17)}" font-size="13" fill="{Ink}" text-anchor="middle">{HalfYear[i]}</text>""");
        }

        svg.Append($"""
            <g font-size="13" fill="{Ink}">
              <rect x="96" y="205" width="12" height="12" rx="2" fill="#C9D8EC"/><text x="114" y="215">Plán</text>
              <rect x="170" y="205" width="12" height="12" rx="2" fill="url(#actual)"/><text x="188" y="215">Skutečnost</text>
              <rect x="286" y="205" width="12" height="12" rx="2" fill="{Blue}" fill-opacity="0.3" stroke="{Blue}" stroke-width="1" stroke-dasharray="3 2"/><text x="304" y="215">Odhad prosince</text>
            </g>
            </svg>
            """);
        return svg.ToString();
    }

    /// <summary>The cost structure as a ring of annular sectors with white gaps, the total in the middle, shares as labels.</summary>
    private static readonly SvgImage DonutChart = SvgImage.FromText(CreateDonutChart());

    private static string CreateDonutChart()
    {
        const double cx = 110, cy = 110, outer = 102, inner = 56;

        var svg = new StringBuilder();
        svg.Append("""<svg xmlns="http://www.w3.org/2000/svg" width="220" height="220" viewBox="0 0 220 220" font-family="Lato">""");

        var start = -90.0;
        foreach (var (_, percent, color) in CostShares)
        {
            var sweep = percent * 3.6;
            var end = start + sweep;
            var large = sweep > 180 ? 1 : 0;

            (double X, double Y) Point(double radius, double angle) =>
                (cx + radius * Math.Cos(angle * Math.PI / 180), cy + radius * Math.Sin(angle * Math.PI / 180));

            var (x1, y1) = Point(outer, start);
            var (x2, y2) = Point(outer, end);
            var (x3, y3) = Point(inner, end);
            var (x4, y4) = Point(inner, start);

            svg.Append($"""<path d="M{N(x1)} {N(y1)} A{N(outer)} {N(outer)} 0 {large} 1 {N(x2)} {N(y2)} L{N(x3)} {N(y3)} A{N(inner)} {N(inner)} 0 {large} 0 {N(x4)} {N(y4)} Z" fill="{color}" stroke="#FFFFFF" stroke-width="2.5" stroke-linejoin="round"/>""");

            var (lx, ly) = Point((outer + inner) / 2, start + sweep / 2);
            svg.Append($"""<text x="{N(lx)}" y="{N(ly + 5.5)}" font-size="15" font-weight="700" fill="#FFFFFF" text-anchor="middle">{percent} %</text>""");
            start = end;
        }

        svg.Append($"""
            <text x="{N(cx)}" y="{N(cy + 1)}" font-size="28" font-weight="700" fill="{Navy}" text-anchor="middle">3,12</text>
            <text x="{N(cx)}" y="{N(cy + 21)}" font-size="15" fill="{Muted}" text-anchor="middle">mil. Kč</text>
            </svg>
            """);
        return svg.ToString();
    }

    private static readonly string[] ProjectMonths = ["Bře", "Dub", "Kvě", "Čvn", "Čvc", "Srp", "Zář", "Říj", "Lis", "Pro", "Led", "Úno"];
    private static readonly int[] PlannedHours = [250, 520, 820, 1110, 1400, 1700, 2010, 2340, 2680, 3060, 3480, 3900];
    private static readonly int[] ActualHours = [240, 500, 790, 1070, 1350, 1640, 1930, 2230, 2486];
    private static readonly int[] ForecastHours = [2486, 2980, 3520, 4050];

    /// <summary>
    /// Cumulative hours: the plan (dashed), the actual hours with a translucent gradient area and markers, the forecast
    /// (dotted) to the end of the project, axis labels and value labels.
    /// </summary>
    private static readonly SvgImage LineChart = SvgImage.FromText(CreateLineChart());

    private static string CreateLineChart()
    {
        const double left = 64, right = 950, top = 12, bottom = 226, max = 4500;
        var step = (right - left) / (ProjectMonths.Length - 1);
        double X(int index) => left + step * index;
        double Y(double value) => bottom - value / max * (bottom - top);
        string Points(int[] values, int offset) => string.Join(" ", values.Select((v, i) => $"{N(X(i + offset))},{N(Y(v))}"));

        var svg = new StringBuilder();
        svg.Append($"""
            <svg xmlns="http://www.w3.org/2000/svg" width="980" height="270" viewBox="0 0 980 270" font-family="Lato">
              <defs>
                <linearGradient id="area" x1="0" y1="0" x2="0" y2="1">
                  <stop offset="0" stop-color="{Blue}" stop-opacity="0.35"/><stop offset="1" stop-color="{Blue}" stop-opacity="0.02"/>
                </linearGradient>
              </defs>
            """);

        svg.Append($"""<g font-size="15" fill="{Muted}" text-anchor="end">""");
        for (var v = 0; v <= max; v += 1000)
        {
            var y = Y(v);
            svg.Append($"""<path d="M{N(left)} {N(y)} H{N(right)}" stroke="{(v == 0 ? "#9AA5B1" : "#E4E9F0")}" stroke-width="1.2"/>""");
            svg.Append($"""<text x="{N(left - 10)}" y="{N(y + 5)}">{Fixed.Number(v, "N0")}</text>""");
        }

        svg.Append("</g>");

        svg.Append($"""<g font-size="15" fill="{Ink}" text-anchor="middle">""");
        for (var i = 0; i < ProjectMonths.Length; i++)
            svg.Append($"""<text x="{N(X(i))}" y="{N(bottom + 22)}">{ProjectMonths[i]}</text>""");
        svg.Append("</g>");

        var lastActual = ActualHours.Length - 1;
        svg.Append($"""<path d="M{N(X(0))} {N(bottom)} L{Points(ActualHours, 0).Replace(" ", " L")} L{N(X(lastActual))} {N(bottom)} Z" fill="url(#area)"/>""");
        svg.Append($"""<polyline points="{Points(PlannedHours, 0)}" fill="none" stroke="#9AA5B1" stroke-width="2.5" stroke-dasharray="9 6"/>""");
        svg.Append($"""<polyline points="{Points(ForecastHours, lastActual)}" fill="none" stroke="{Amber}" stroke-width="3" stroke-dasharray="2 6" stroke-linecap="round"/>""");
        svg.Append($"""<polyline points="{Points(ActualHours, 0)}" fill="none" stroke="{Blue}" stroke-width="3.5" stroke-linejoin="round"/>""");

        for (var i = 0; i < ActualHours.Length; i++)
            svg.Append($"""<circle cx="{N(X(i))}" cy="{N(Y(ActualHours[i]))}" r="4.5" fill="#FFFFFF" stroke="{Blue}" stroke-width="2.5"/>""");

        var forecastEnd = ForecastHours.Length - 1 + lastActual;
        svg.Append($"""<circle cx="{N(X(forecastEnd))}" cy="{N(Y(ForecastHours[^1]))}" r="5" fill="{Amber}"/>""");
        svg.Append($"""<text x="{N(X(lastActual) + 12)}" y="{N(Y(ActualHours[^1]) + 22)}" font-size="16" font-weight="700" fill="{Blue}">{Fixed.Number(ActualHours[^1], "N0")} h</text>""");
        svg.Append($"""<text x="{N(X(forecastEnd) - 10)}" y="{N(Y(ForecastHours[^1]) - 4)}" font-size="16" font-weight="700" fill="{Amber}" text-anchor="end">{Fixed.Number(ForecastHours[^1], "N0")} h</text>""");


        svg.Append($"""
            <g font-size="15" fill="{Ink}">
              <path d="M640 262 H668" stroke="#9AA5B1" stroke-width="2.5" stroke-dasharray="7 4"/><text x="676" y="267">Plán</text>
              <path d="M730 262 H758" stroke="{Blue}" stroke-width="3.5"/><text x="766" y="267">Skutečnost</text>
              <path d="M862 262 H890" stroke="{Amber}" stroke-width="3" stroke-dasharray="2 6" stroke-linecap="round"/><text x="898" y="267">Prognóza</text>
            </g>
            </svg>
            """);
        return svg.ToString();
    }

    #endregion
}
