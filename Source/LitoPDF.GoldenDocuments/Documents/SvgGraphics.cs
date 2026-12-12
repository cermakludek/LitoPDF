using LitoPDF.Drawing;
using LitoPDF.Fluent;
using LitoPDF.Helpers;
using LitoPDF.Infrastructure;

namespace LitoPDF.GoldenDocuments.Documents;

/// <summary>
/// SVG drawn as vector graphics (docs/adr/0005-svg.md): a company logo with gradients and text, line icons in the style of
/// common icon sets (drawn for this document, stroked with <c>currentColor</c>), a bar and line chart with CSS classes,
/// dashed grid lines, labels and a translucent area, and panels with linear and radial gradients, clip paths, symbols
/// reused by <c>use</c>, transforms and opacity. Every SVG is a figure with an alternative text; the divider is decorative.
/// The SVG images are parsed once and shared by every generation, as an application would hold its logo.
/// </summary>
public sealed class SvgGraphics : IDocument
{
    public const string ChartTitle = "Tržby a marže 2026 (mil. Kč)";

    private static readonly SvgImage Logo = SvgImage.FromText("""
        <svg xmlns="http://www.w3.org/2000/svg" width="260" height="64" viewBox="0 0 260 64">
          <defs>
            <linearGradient id="stone" x1="0" y1="0" x2="1" y2="1">
              <stop offset="0" stop-color="#64b5f6"/><stop offset="1" stop-color="#0d47a1"/>
            </linearGradient>
            <radialGradient id="shine" cx="0.35" cy="0.3" r="0.6">
              <stop offset="0" stop-color="#ffffff" stop-opacity="0.75"/><stop offset="1" stop-color="#ffffff" stop-opacity="0"/>
            </radialGradient>
            <path id="pebble" d="M6 38 C6 18 20 5 35 5 C52 5 61 19 59 35 C57 52 45 60 31 59 C16 58 6 50 6 38 Z"/>
          </defs>
          <use href="#pebble" fill="url(#stone)"/>
          <use href="#pebble" fill="url(#shine)"/>
          <path d="M18 46 L29 22 L36 35 L41 28 L50 46 Z" fill="#ffffff" fill-opacity="0.92"/>
          <text x="72" y="33" font-family="Lato, Helvetica, sans-serif" font-size="25" font-weight="bold" fill="#0d47a1">Modrý Kámen</text>
          <text x="73" y="52" font-family="Lato" font-size="11" fill="#546e7a">SOFTWARE A SLUŽBY ŘEHOŘ</text>
        </svg>
        """);

    /// <summary>Line icons on a 24-unit grid, drawn for this document (not copied from an icon set).</summary>
    private static readonly (string Caption, SvgImage Icon)[] Icons =
    [
        ("Domů", Icon("#1e88e5", """<path d="M4 11 L12 4 L20 11"/><path d="M6 9.5 V20 H18 V9.5"/><rect x="10" y="14" width="4" height="6"/>""")),
        ("Uživatel", Icon("#388e3c", """<circle cx="12" cy="8" r="4"/><path d="M4 21 C4 16.5 7.5 14 12 14 C16.5 14 20 16.5 20 21"/>""")),
        ("Kalendář", Icon("#d81b60", """<rect x="3" y="5" width="18" height="16" rx="2"/><path d="M3 10 H21 M8 3 V7 M16 3 V7"/><circle cx="8" cy="15" r="1.2" fill="currentColor" stroke="none"/>""")),
        ("Pošta", Icon("#f57c00", """<rect x="3" y="5" width="18" height="14" rx="2"/><path d="M3.5 7 L12 13 L20.5 7"/>""")),
        ("Schváleno", Icon("#2e7d32", """<circle cx="12" cy="12" r="9"/><path d="M8 12.5 L11 15.5 L16.5 9"/>""")),
        ("Dokument", Icon("#5d4037", """<path d="M6 3 H14 L19 8 V21 H6 Z"/><path d="M14 3 V8 H19 M9 13 H16 M9 17 H14"/>""")),
        ("Přehled", Icon("#6a1b9a", """<path d="M4 20 H20"/><rect x="5.5" y="12" width="3" height="8"/><rect x="10.5" y="7" width="3" height="13"/><rect x="15.5" y="10" width="3" height="10"/>""")),
        ("Upozornění", Icon("#c62828", """<path d="M12 3.5 L21.5 20 H2.5 Z"/><path d="M12 10 V14"/><circle cx="12" cy="17" r="0.9" fill="currentColor" stroke="none"/>""")),
    ];

    private static readonly SvgImage Chart = SvgImage.FromText($$"""
        <svg xmlns="http://www.w3.org/2000/svg" width="520" height="240" viewBox="0 0 520 240" font-family="Lato, Arial, sans-serif">
          <style>
            .grid { stroke: #cfd8dc; stroke-width: 1; stroke-dasharray: 4 3 }
            .axis { stroke: #455a64; stroke-width: 1.5; fill: none }
            .bar { fill: url(#barFill) }
            .label { font-size: 11px; fill: #455a64 }
            .value { font-size: 10px; fill: #0d47a1; font-weight: bold }
            #margin { fill: none; stroke: #d81b60; stroke-width: 2.5; stroke-linejoin: round }
          </style>
          <defs>
            <linearGradient id="barFill" x1="0" y1="0" x2="0" y2="1">
              <stop offset="0" stop-color="#42a5f5"/><stop offset="1" stop-color="#1565c0"/>
            </linearGradient>
            <linearGradient id="area" x1="0" y1="0" x2="0" y2="1">
              <stop offset="0" stop-color="#d81b60" stop-opacity="0.35"/><stop offset="1" stop-color="#d81b60" stop-opacity="0"/>
            </linearGradient>
            <circle id="dot" r="4" fill="#ffffff" stroke="#d81b60" stroke-width="2"/>
          </defs>
          <text x="260" y="18" text-anchor="middle" font-size="14" font-weight="bold" fill="#263238">{{ChartTitle}}</text>
          <g class="grid">
            <line x1="50" y1="40" x2="500" y2="40"/><line x1="50" y1="80" x2="500" y2="80"/>
            <line x1="50" y1="120" x2="500" y2="120"/><line x1="50" y1="160" x2="500" y2="160"/>
          </g>
          <g class="label" text-anchor="end" dominant-baseline="middle">
            <text x="44" y="40">40</text><text x="44" y="80">30</text><text x="44" y="120">20</text>
            <text x="44" y="160">10</text><text x="44" y="200">0</text>
          </g>
          <g>
            <rect class="bar" x="70" y="128" width="40" height="72" rx="3"/>
            <rect class="bar" x="145" y="104" width="40" height="96" rx="3"/>
            <rect class="bar" x="220" y="116" width="40" height="84" rx="3"/>
            <rect class="bar" x="295" y="84" width="40" height="116" rx="3"/>
            <rect class="bar" x="370" y="68" width="40" height="132" rx="3"/>
            <rect class="bar" x="445" y="52" width="40" height="148" rx="3"/>
          </g>
          <g class="value" text-anchor="middle">
            <text x="90" y="122">18</text><text x="165" y="98">24</text><text x="240" y="110">21</text>
            <text x="315" y="78">29</text><text x="390" y="62">33</text><text x="465" y="46">37</text>
          </g>
          <path d="M90 170 L165 150 L240 158 L315 132 L390 140 L465 112 L465 200 L90 200 Z" fill="url(#area)"/>
          <path id="margin" d="M90 170 L165 150 L240 158 L315 132 L390 140 L465 112"/>
          <use href="#dot" x="90" y="170"/><use href="#dot" x="165" y="150"/><use href="#dot" x="240" y="158"/>
          <use href="#dot" x="315" y="132"/><use href="#dot" x="390" y="140"/><use href="#dot" x="465" y="112"/>
          <path class="axis" d="M50 34 V200 H500"/>
          <g class="label" text-anchor="middle">
            <text x="90" y="216">Červen</text><text x="165" y="216">Červenec</text><text x="240" y="216">Srpen</text>
            <text x="315" y="216">Září</text><text x="390" y="216">Říjen</text><text x="465" y="216">Listopad</text>
          </g>
          <g class="label">
            <rect x="160" y="226" width="12" height="10" fill="url(#barFill)"/><text x="177" y="235">Tržby</text>
            <path d="M260 231 H284" stroke="#d81b60" stroke-width="2.5"/><circle cx="272" cy="231" r="3" fill="#fff" stroke="#d81b60" stroke-width="2"/>
            <text x="290" y="235">Marže (relativně)</text>
          </g>
        </svg>
        """);

    private static readonly SvgImage Gradients = SvgImage.FromText("""
        <svg xmlns="http://www.w3.org/2000/svg" width="160" height="120" viewBox="0 0 160 120">
          <defs>
            <linearGradient id="sunset" x1="0" y1="0" x2="1" y2="1">
              <stop offset="0" stop-color="#ffd54f"/><stop offset="0.5" stop-color="#f57c00"/><stop offset="1" stop-color="#6a1b9a"/>
            </linearGradient>
            <radialGradient id="sphere" cx="0.5" cy="0.5" r="0.5" fx="0.32" fy="0.3">
              <stop offset="0" stop-color="#e3f2fd"/><stop offset="0.6" stop-color="#1e88e5"/><stop offset="1" stop-color="#0d47a1"/>
            </radialGradient>
            <linearGradient id="ring" gradientUnits="userSpaceOnUse" x1="10" y1="0" x2="150" y2="0" gradientTransform="rotate(10 80 60)">
              <stop offset="0" stop-color="#388e3c"/><stop offset="1" stop-color="#d81b60"/>
            </linearGradient>
          </defs>
          <rect x="6" y="6" width="70" height="70" rx="10" fill="url(#sunset)"/>
          <circle cx="116" cy="42" r="34" fill="url(#sphere)"/>
          <rect x="10" y="88" width="140" height="24" rx="12" fill="none" stroke="url(#ring)" stroke-width="6"/>
        </svg>
        """);

    private static readonly SvgImage Clipping = SvgImage.FromText("""
        <svg xmlns="http://www.w3.org/2000/svg" width="160" height="120" viewBox="0 0 160 120">
          <defs>
            <clipPath id="star">
              <path d="M50 6 L61 40 L96 40 L68 61 L79 95 L50 74 L21 95 L32 61 L4 40 L39 40 Z"/>
            </clipPath>
            <clipPath id="lens" clipPathUnits="objectBoundingBox">
              <ellipse cx="0.5" cy="0.5" rx="0.5" ry="0.32"/>
            </clipPath>
            <linearGradient id="sky" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#81d4fa"/><stop offset="1" stop-color="#01579b"/></linearGradient>
          </defs>
          <g clip-path="url(#star)">
            <rect x="0" y="0" width="100" height="100" fill="#fff8e1"/>
            <g stroke="#f57c00" stroke-width="5">
              <line x1="-10" y1="10" x2="110" y2="10"/><line x1="-10" y1="30" x2="110" y2="30"/>
              <line x1="-10" y1="50" x2="110" y2="50"/><line x1="-10" y1="70" x2="110" y2="70"/>
              <line x1="-10" y1="90" x2="110" y2="90"/>
            </g>
          </g>
          <g clip-path="url(#lens)">
            <rect x="100" y="20" width="56" height="80" fill="url(#sky)"/>
            <circle cx="128" cy="78" r="18" fill="#2e7d32"/>
          </g>
          <path d="M50 6 L61 40 L96 40 L68 61 L79 95 L50 74 L21 95 L32 61 L4 40 L39 40 Z" fill="none" stroke="#5d4037" stroke-width="1.5"/>
        </svg>
        """);

    private static readonly SvgImage Reuse = SvgImage.FromText("""
        <svg xmlns="http://www.w3.org/2000/svg" xmlns:xlink="http://www.w3.org/1999/xlink" width="160" height="120" viewBox="0 0 160 120">
          <defs>
            <symbol id="pin" viewBox="0 0 20 28">
              <path d="M10 27 C10 27 1 16 1 10 A9 9 0 0 1 19 10 C19 16 10 27 10 27 Z" stroke="#263238" stroke-width="1"/>
              <circle cx="10" cy="10" r="3.5" fill="#ffffff"/>
            </symbol>
          </defs>
          <rect x="4" y="4" width="152" height="112" rx="6" fill="#eceff1"/>
          <path d="M14 96 C40 60 70 100 96 64 S140 40 150 24" fill="none" stroke="#90a4ae" stroke-width="3" stroke-dasharray="6 4" stroke-linecap="round"/>
          <use href="#pin" x="4" y="66" width="20" height="28" fill="#1e88e5"/>
          <use xlink:href="#pin" x="82" y="38" width="28" height="40" fill="#d81b60"/>
          <use href="#pin" x="138" y="0" width="20" height="28" fill="#388e3c" transform="rotate(8 148 14)"/>
          <g opacity="0.55"><circle cx="44" cy="38" r="16" fill="#f57c00"/></g>
          <ellipse cx="120" cy="96" rx="22" ry="9" fill="#6a1b9a" fill-opacity="0.4" stroke="#6a1b9a" stroke-width="1.5" transform="skewX(-15)"/>
        </svg>
        """);

    private static readonly SvgImage Divider = SvgImage.FromText("""
        <svg xmlns="http://www.w3.org/2000/svg" width="515" height="16" viewBox="0 0 515 16" preserveAspectRatio="none">
          <defs><linearGradient id="fade"><stop offset="0" stop-color="#1e88e5" stop-opacity="0"/><stop offset="0.5" stop-color="#1e88e5"/><stop offset="1" stop-color="#1e88e5" stop-opacity="0"/></linearGradient></defs>
          <path d="M0 8 Q 32 0 64 8 T 128 8 T 192 8 T 256 8 T 320 8 T 384 8 T 448 8 T 512 8" fill="none" stroke="url(#fade)" stroke-width="2"/>
        </svg>
        """);

    private static SvgImage Icon(string color, string content) => SvgImage.FromText(
        $"""<svg xmlns="http://www.w3.org/2000/svg" width="24" height="24" viewBox="0 0 24 24" color="{color}" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round">{content}</svg>""");

    public DocumentMetadata GetMetadata() => Fixed.Metadata("SVG grafika SVG-00001");

    public void Compose(IDocumentContainer container) => container.Page(page =>
    {
        page.Size(PageSizes.A4);
        page.Margin(40);
        page.DefaultTextStyle(x => x.FontSize(10));

        page.Header().Element(c => Parts.Header(c, "SVG grafika", "SVG-00001", "Logo, ikony, graf, přechody a ořez jako vektory"));

        page.Content().PaddingVertical(12).Column(column =>
        {
            column.Spacing(12);

            column.Item().Row(row =>
            {
                row.Spacing(16);
                row.ConstantItem(220).AlternativeText("Logo společnosti Modrý Kámen").Svg(Logo);
                row.RelativeItem().AlignMiddle().Text("Logo je SVG s přechody, opakovaným tvarem (use) a textem, který zůstává textem: dá se vyhledat a zkopírovat.")
                    .FontColor(Colors.Grey.Darken2);
            });

            column.Item().Text("Ikony nakreslené jako SVG (barva přes currentColor)").SemiBold();
            column.Item().Row(row =>
            {
                row.Spacing(8);
                foreach (var (caption, icon) in Icons)
                {
                    row.RelativeItem().Column(item =>
                    {
                        item.Spacing(3);
                        item.Item().AlignCenter().Width(26).Height(26).AlternativeText($"Ikona {caption}").Svg(icon, ImageScaling.FitArea);
                        item.Item().AlignCenter().Text(caption).FontSize(8).FontColor(Colors.Grey.Darken2);
                    });
                }
            });

            column.Item().Height(14).Decorative().Svg(Divider, ImageScaling.Resize);

            column.Item().Text("Graf ze SVG: styly CSS, přerušovaná mřížka, popisky a průsvitná plocha").SemiBold();
            column.Item().AlternativeText($"Sloupcový graf {ChartTitle}: červen 18, červenec 24, srpen 21, září 29, říjen 33, listopad 37; čára marže.")
                .Svg(Chart);

            column.Item().Text("Přechody, ořez cestou a opakované použití symbolů").SemiBold();
            column.Item().Row(row =>
            {
                row.Spacing(12);
                row.RelativeItem().Element(c => Panel(c, "Lineární, kruhový s ohniskem, tah přechodem", Gradients));
                row.RelativeItem().Element(c => Panel(c, "Ořez hvězdou a elipsou (objectBoundingBox)", Clipping));
                row.RelativeItem().Element(c => Panel(c, "Symbol a use, transformace, průhlednost", Reuse));
            });
        });

        page.Footer().Element(Parts.PageFooter);
    });

    private static void Panel(IContainer container, string caption, SvgImage image) =>
        container.Border(1).BorderColor(Colors.Grey.Lighten1).Padding(6).Column(column =>
        {
            column.Spacing(4);
            column.Item().AlternativeText(caption).Svg(image);
            column.Item().Text(caption).FontSize(8).FontColor(Colors.Grey.Darken2);
        });
}
