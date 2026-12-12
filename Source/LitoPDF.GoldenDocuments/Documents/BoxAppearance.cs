using LitoPDF.Drawing;
using LitoPDF.Fluent;
using LitoPDF.Helpers;
using LitoPDF.Infrastructure;
using SkiaSharp;

namespace LitoPDF.GoldenDocuments.Documents;

/// <summary>
/// The box appearance of the public fluent API (docs/adr/0006-box-appearance.md): cards with rounded corners, gradient
/// headers and soft shadows, an image clipped to rounded corners, borders inside, centred on and outside the box edge, per
/// side widths and colours, dashed and dotted borders, a gradient border, linear and radial background gradients with
/// translucent stops, shadows of every kind and group opacity (a semi-transparent overlay over text, overlapping shapes as one
/// layer). One page; the image has an alternative text, everything else is text or decoration.
/// </summary>
public sealed class BoxAppearance : IDocument
{
    private const string Ink = "#212121";
    private const string Muted = "#616161";
    private const string Blue = "#1E88E5";
    private const string DarkBlue = "#0D47A1";
    private const string Teal = "#00897B";
    private const string Red = "#D81B60";
    private const string Orange = "#F57C00";
    private const string Shadow = "#40000000";

    public DocumentMetadata GetMetadata() => Fixed.Metadata("Vzhled boxů BOX-00001");

    public void Compose(IDocumentContainer container) => container.Page(page =>
    {
        page.Size(PageSizes.A4);
        page.Margin(40);
        page.DefaultTextStyle(x => x.FontSize(9).FontColor(Ink));
        page.PageColor(Colors.Grey.Lighten5);

        page.Header().Element(c => Parts.Header(c, "Vzhled boxů", "BOX-00001", "Zaoblené rohy, okraje, přechody, stíny a průhlednost"));

        page.Content().PaddingVertical(10).Column(column =>
        {
            column.Spacing(16);

            column.Item().Row(row =>
            {
                row.Spacing(16);
                row.RelativeItem().Element(ProjectCard);
                row.RelativeItem().Element(GradientCard);
                row.RelativeItem().Element(PhotoCard);
            });

            column.Item().Element(c => Section(c, "Zarovnání okraje: uvnitř, na hraně a vně boxu (tečkovaně hrana boxu)"));
            column.Item().Row(row =>
            {
                row.Spacing(24);
                row.RelativeItem().Element(c => Alignment(c, "Uvnitř", x => x.BorderAlignmentInside()));
                row.RelativeItem().Element(c => Alignment(c, "Na hraně (výchozí)", x => x.BorderAlignmentCenter()));
                row.RelativeItem().Element(c => Alignment(c, "Vně", x => x.BorderAlignmentOutside()));
            });

            column.Item().Element(c => Section(c, "Okraje: strany různě široké a barevné, čárkovaně, tečkovaně, přechodem"));
            column.Item().Row(row =>
            {
                row.Spacing(12);
                row.RelativeItem().Height(58).BorderTop(2).BorderRight(6).BorderBottom(10).BorderLeft(4)
                    .BorderTopColor(Red).BorderRightColor(Orange).BorderBottomColor(Teal).BorderLeftColor(DarkBlue)
                    .CornerRadius(10).BorderAlignmentInside().Background(Colors.White).AlignCenter().AlignMiddle().Text("Strany");
                row.RelativeItem().Height(58).Border(2).BorderColor(DarkBlue).BorderDashed().CornerRadius(8)
                    .Background(Colors.White).AlignCenter().AlignMiddle().Text("Čárkovaně");
                row.RelativeItem().Height(58).Border(3).BorderColor(Red).BorderDotted().BorderAlignmentInside()
                    .Background(Colors.White).AlignCenter().AlignMiddle().Text("Tečkovaně");
                row.RelativeItem().Height(58).Border(5).BorderLinearGradient(0, Blue, Teal, Orange).BorderAlignmentInside()
                    .CornerRadius(29).Background(Colors.White).AlignCenter().AlignMiddle().Text("Přechodem");
            });

            column.Item().Element(c => Section(c, "Stíny: ostrý, rozmazaný, s přesahem, záporný přesah, barevný, dvojitý"));
            column.Item().PaddingHorizontal(6).Row(row =>
            {
                row.Spacing(18);
                ShadowBox(row.RelativeItem(), "Ostrý", x => x.Shadow("#55000000", 4, 4));
                ShadowBox(row.RelativeItem(), "Rozmazaný", x => x.Shadow(Shadow, 0, 4, 12));
                ShadowBox(row.RelativeItem(), "Přesah 4", x => x.Shadow("#30000000", 0, 0, 6, 4));
                ShadowBox(row.RelativeItem(), "Přesah −4", x => x.Shadow("#60000000", 0, 10, 8, -4));
                ShadowBox(row.RelativeItem(), "Barevný", x => x.Shadow("#A01E88E5", 0, 0, 10));
                ShadowBox(row.RelativeItem(), "Dvojitý", x => x.Shadow("#30000000", 0, 1, 3).Shadow("#28000000", 0, 8, 16));
            });

            column.Item().Element(c => Section(c, "Průhlednost: překryv nad textem, skupina jako jedna vrstva, přechody s průhledností"));
            column.Item().Row(row =>
            {
                row.Spacing(16);
                row.RelativeItem().Element(Overlay);
                row.RelativeItem().Element(GroupOpacity);
                row.RelativeItem().Element(TranslucentGradients);
            });
        });

        page.Footer().Element(Parts.PageFooter);
    });

    private static void Section(IContainer container, string title) =>
        container.PaddingTop(2).Text(title).FontSize(10).SemiBold().FontColor(Muted);

    /// <summary>A card: white, rounded, a soft shadow, a gradient header with the same top corners.</summary>
    private static void ProjectCard(IContainer container) =>
        container.Shadow(Shadow, 0, 4, 12).CornerRadius(10).Background(Colors.White).Column(column =>
        {
            column.Item().CornerRadius(10, 10, 0, 0).BackgroundLinearGradient(0, DarkBlue, Blue).Padding(10).Column(header =>
            {
                header.Item().Text("PRJ-00042").FontSize(8).FontColor("#C0FFFFFF");
                header.Item().Text("Modernizace skladu").FontSize(13).SemiBold().FontColor(Colors.White);
            });

            column.Item().Padding(10).Column(body =>
            {
                body.Spacing(3);
                body.Item().Text("Rozpočet 1 250 000 Kč");
                body.Item().Text("Čerpáno 68 %").FontColor(Muted);
                body.Item().PaddingTop(4).Height(6).CornerRadius(3).Background(Colors.Grey.Lighten3).Row(bar =>
                {
                    bar.RelativeItem(68).Height(6).CornerRadius(3).BackgroundLinearGradient(0, Teal, Blue);
                    bar.RelativeItem(32);
                });
            });
        });

    /// <summary>A card with a radial gradient background, a gradient border and large radii.</summary>
    private static void GradientCard(IContainer container) =>
        container.Shadow("#30000000", 0, 2, 6).CornerRadius(18).Border(2).BorderLinearGradient(45, "#80FFFFFF", "#FFFFFFFF")
            .BorderAlignmentInside()
            .BackgroundRadialGradient(0.2f, 0.2f, new ColorStop(0, "#FFD54F"), new ColorStop(0.55f, Orange), new ColorStop(1, Red))
            .Padding(14).Column(column =>
            {
                column.Item().Text("Kruhový přechod").FontSize(13).SemiBold().FontColor(Colors.White);
                column.Item().PaddingTop(4).Text("Střed vlevo nahoře, okraj přechodem s průhledností, zaoblení 18 pt.")
                    .FontColor(Colors.White);
            });

    /// <summary>An image clipped to the rounded corners of its card.</summary>
    private static void PhotoCard(IContainer container) =>
        container.Shadow(Shadow, 0, 4, 12).CornerRadius(10).Background(Colors.White).ClipContent().Column(column =>
        {
            column.Item().AlternativeText("Ilustrační obrázek: obloha se sluncem a červenou šipkou")
                .Image(Picture, ImageScaling.FitWidth);
            column.Item().Padding(8).Text("Obrázek oříznutý zaoblenými rohy karty").FontColor(Muted);
        });

    private static void Alignment(IContainer container, string label, Func<IContainer, IContainer> alignment) =>
        container.Height(56).Layers(layers =>
        {
            // the edge of the box, so the alignment of the border is visible
            layers.Layer().Border(0.5f).BorderColor(Ink).BorderDotted();
            layers.PrimaryLayer().Element(c => alignment(c.Border(8).BorderColor("#A01E88E5").CornerRadius(12)))
                .AlignCenter().AlignMiddle().Text(label);
        });

    private static void ShadowBox(IContainer container, string label, Func<IContainer, IContainer> shadow) =>
        shadow(container.Height(44)).CornerRadius(8).Background(Colors.White).AlignCenter().AlignMiddle().Text(label).FontSize(8);

    /// <summary>A semi-transparent overlay over text: the overlay's own text stays text, inside a transparency group.</summary>
    private static void Overlay(IContainer container) =>
        container.Height(84).CornerRadius(8).Background(Colors.White).ClipContent().Layers(layers =>
        {
            layers.PrimaryLayer().Padding(8).Text("Text pod překryvem zůstává čitelný: překryv je poloprůhledná vrstva nad ním, " +
                "nikoli obrázek. Žluťoučký kůň úpěl ďábelské ódy.").FontColor(Muted);
            layers.Layer().AlignBottom().Height(40).Opacity(0.85f).BackgroundLinearGradient(90, "#00FFFFFF", DarkBlue)
                .AlignBottom().Padding(8).Text("Překryv 85 %").SemiBold().FontColor(Colors.White);
        });

    /// <summary>Overlapping shapes as one layer (left) and the same shapes with translucent colours (right).</summary>
    private static void GroupOpacity(IContainer container) =>
        container.Height(84).Row(row =>
        {
            row.Spacing(8);
            row.RelativeItem().Opacity(0.5f).Element(c => Overlapping(c, Red, Blue, "Skupina 50 %"));
            row.RelativeItem().Element(c => Overlapping(c, "#80D81B60", "#801E88E5", "Barvy 50 %"));
        });

    private static void Overlapping(IContainer container, string first, string second, string label) =>
        container.Height(84).Layers(layers =>
        {
            layers.PrimaryLayer().AlignBottom().AlignCenter().Text(label).FontSize(8);
            layers.Layer().PaddingTop(4).PaddingLeft(4).Width(44).Height(44).CornerRadius(22).Background(first);
            layers.Layer().PaddingTop(20).PaddingLeft(26).Width(44).Height(44).CornerRadius(6).Background(second);
        });

    /// <summary>Gradients with translucent stops over a checkerboard.</summary>
    private static void TranslucentGradients(IContainer container) =>
        container.Height(84).CornerRadius(8).ClipContent().Layers(layers =>
        {
            layers.PrimaryLayer().Column(rows =>
            {
                for (var r = 0; r < 6; r++)
                {
                    rows.Item().Height(14).Row(cells =>
                    {
                        for (var c = 0; c < 12; c++)
                            cells.RelativeItem().Height(14).Background((r + c) % 2 == 0 ? Colors.Grey.Lighten2 : Colors.White);
                    });
                }
            });
            layers.Layer().Padding(8).Column(bars =>
            {
                bars.Spacing(8);
                bars.Item().Height(28).CornerRadius(14).BackgroundLinearGradient(0, "#00D81B60", Red, "#00D81B60");
                bars.Item().Height(28).CornerRadius(6)
                    .BackgroundRadialGradient(new ColorStop(0, Teal), new ColorStop(0.7f, "#4000897B"), new ColorStop(1, "#0000897B"));
            });
        });

    /// <summary>A generated, asymmetric picture: a sky gradient, a sun top right, a red arrow left.</summary>
    private static readonly byte[] Picture = CreatePicture();

    private static byte[] CreatePicture()
    {
        using var bitmap = new SKBitmap(new SKImageInfo(240, 100, SKColorType.Rgba8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(bitmap))
        {
            using var sky = new SKPaint();
            sky.Shader = SKShader.CreateLinearGradient(new SKPoint(0, 0), new SKPoint(0, 100),
                [new SKColor(0x1E, 0x88, 0xE5), new SKColor(0xBB, 0xDE, 0xFB)], SKShaderTileMode.Clamp);
            canvas.DrawRect(0, 0, 240, 100, sky);
            using var sun = new SKPaint { IsAntialias = true, Color = new SKColor(0xFF, 0xD5, 0x4F) };
            canvas.DrawCircle(200, 30, 18, sun);
            using var arrow = new SKPaint { IsAntialias = true, Color = new SKColor(0xC6, 0x28, 0x28) };
            canvas.DrawRect(20, 40, 70, 16, arrow);
        }

        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }
}
