namespace LitoPDF.GoldenDocuments;

/// <summary>
/// Fonts for right-to-left scripts, used only by the golden documents and the tests (never shipped): Noto Sans Arabic
/// 2.013 and Noto Sans Hebrew 3.001 (The Noto Project Authors, SIL Open Font License 1.1, unhinted static TTF from
/// notofonts.github.io, unmodified; licences in <c>Resources/Fonts/*-OFL.txt</c>). Lato, the default font, has neither
/// script, so a document with Hebrew or Arabic registers them (<c>DocumentSettings.Fonts</c>) and the automatic font
/// fallback draws those characters with them.
/// </summary>
public static class TestFonts
{
    public const string ArabicFamily = "Noto Sans Arabic";
    public const string HebrewFamily = "Noto Sans Hebrew";

    public static byte[] NotoSansArabic { get; } = Load("NotoSansArabic-Regular.ttf");
    public static byte[] NotoSansHebrew { get; } = Load("NotoSansHebrew-Regular.ttf");

    private static byte[] Load(string fileName)
    {
        using var stream = typeof(TestFonts).Assembly.GetManifestResourceStream($"LitoPDF.GoldenDocuments.Resources.Fonts.{fileName}")
                           ?? throw new InvalidOperationException($"The test font {fileName} is not embedded.");
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        return memory.ToArray();
    }
}
