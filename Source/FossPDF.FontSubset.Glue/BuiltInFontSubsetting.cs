using FossPDF.Drawing;

namespace FossPDF.FontSubset.Glue;

public static class BuiltInFontSubsetting
{
    public static Action<DocumentSpecificFontManager, IEnumerable<FontToBeSubset>> Callback =>
        (fontManager, subsets) =>
        {
            // Each task returns its own subset; the results are collected after all of them finish,
            // so no shared list is written from several threads at once.
            var tasks = subsets.Select(fontToBeSubset => Task.Run(() =>
            {
                var builder = new FontSubsetBuilder();
                builder.AddGlyphs(fontToBeSubset.Glyphs);
                builder.SetFont(fontToBeSubset.ShaperFont);
                return builder.Build();
            })).ToArray();
            var newFonts = Task.WhenAll(tasks).GetAwaiter().GetResult();

            fontManager.ClearCacheReadyForSubsets();

            foreach (var newFont in newFonts)
            {
                using var ms = new MemoryStream(newFont);
                fontManager.RegisterFont(ms);
            }
        };
}
