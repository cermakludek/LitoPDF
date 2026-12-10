using LitoPDF.Drawing;

namespace LitoPDF.FontSubset.Glue;

public static class BuiltInFontSubsetting
{
    public static Action<DocumentSpecificFontManager, IEnumerable<FontToBeSubset>> Callback =>
        (fontManager, subsets) =>
        {
            // Each task returns its own subset; the results are collected after all of them finish,
            // so no shared list is written from several threads at once.
            var requests = subsets.ToList();
            var tasks = requests.Select(fontToBeSubset => Task.Run(() =>
            {
                var builder = new FontSubsetBuilder();
                builder.AddGlyphs(fontToBeSubset.Glyphs);
                builder.SetFont(fontToBeSubset.ShaperFont);
                return builder.Build();
            })).ToArray();
            var newFonts = Task.WhenAll(tasks).GetAwaiter().GetResult();

            fontManager.ClearCacheReadyForSubsets();

            for (var i = 0; i < newFonts.Length; i++)
            {
                using var ms = new MemoryStream(newFonts[i]);
                fontManager.RegisterSubsetFont(ms, requests[i]);
            }
        };
}
