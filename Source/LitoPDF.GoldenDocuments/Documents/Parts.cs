using LitoPDF.Fluent;
using LitoPDF.Helpers;
using LitoPDF.Infrastructure;

namespace LitoPDF.GoldenDocuments.Documents;

/// <summary>Building blocks shared by the business golden documents (header, party box, footer, watermark).</summary>
internal static class Parts
{
    /// <summary>Document title on the left, business code and date on the right.</summary>
    public static void Header(IContainer container, string title, string code, string? subtitle = null) =>
        container.PaddingBottom(8).BorderBottom(1).BorderColor(Colors.Grey.Lighten1).PaddingBottom(6).Row(row =>
        {
            row.RelativeItem().Column(column =>
            {
                column.Item().Text(title).FontSize(18).Bold();
                if (subtitle != null)
                    column.Item().Text(subtitle).FontColor(Colors.Grey.Darken2);
            });
            row.ConstantItem(150).AlignRight().Column(column =>
            {
                column.Item().AlignRight().Text(code).FontSize(12).SemiBold();
                column.Item().AlignRight().Text($"Datum: {Date(Fixed.Timestamp)}");
            });
        });

    /// <summary>A bordered box with a small caption and lines of an address.</summary>
    public static void Party(IContainer container, string role, string name, params string[] lines) =>
        container.Border(1).BorderColor(Colors.Grey.Lighten1).Padding(8).Column(column =>
        {
            column.Item().Text(role).FontSize(8).FontColor(Colors.Grey.Darken1);
            column.Item().Text(name).SemiBold();
            foreach (var line in lines)
                column.Item().Text(line);
        });

    /// <summary>Label and value side by side, the label in grey.</summary>
    public static void Field(IContainer container, string label, string value) =>
        container.Row(row =>
        {
            row.ConstantItem(130).Text(label).FontColor(Colors.Grey.Darken2);
            row.RelativeItem().Text(value);
        });

    /// <summary>"Strana X z Y", centred.</summary>
    public static void PageFooter(IContainer container) =>
        container.AlignCenter().Text(text =>
        {
            text.DefaultTextStyle(x => x.FontSize(8).FontColor(Colors.Grey.Darken1));
            text.Span("Strana ");
            text.CurrentPageNumber();
            text.Span(" z ");
            text.TotalPages();
        });

    /// <summary>
    /// A large, semi-transparent text across the page, rotated by 45 degrees around the page centre.
    /// Put it into the page foreground so it overlays the content.
    /// </summary>
    public static void Watermark(IContainer container, string text) =>
        container
            .AlignCenter()
            .AlignMiddle()
            .Unconstrained()
            .Rotate(-45)
            .TranslateX(-250)
            .TranslateY(-50)
            .Width(500)
            .AlignCenter()
            .Text(text)
            .FontSize(96)
            .Bold()
            .FontColor("#40C62828");

    /// <summary>Header cell of a table: semi-bold text with a bottom border.</summary>
    public static IContainer HeaderCell(IContainer container) =>
        container.BorderBottom(1).PaddingBottom(4).PaddingHorizontal(2);

    /// <summary>Body cell of a table: a thin bottom line between rows.</summary>
    public static IContainer BodyCell(IContainer container) =>
        container.BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).PaddingVertical(3).PaddingHorizontal(2);

    public static string Date(DateTime date) => date.ToString("d. M. yyyy", Fixed.Culture);

    public static string Money(decimal amount) => $"{Fixed.Number(amount)} Kč";
}
