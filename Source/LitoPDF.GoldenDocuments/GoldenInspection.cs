using LitoPDF.Drawing;
using LitoPDF.Helpers;
using LitoPDF.Infrastructure;

namespace LitoPDF.GoldenDocuments;

/// <summary>Looks into the composed element tree of a golden document (the tests cannot reach LitoPDF's internals).</summary>
public static class GoldenInspection
{
    /// <summary>
    /// The type names of every element the document composes (pages with their header, content, footer, background and
    /// foreground), as <c>Compose</c> builds them before the layout; content composed later (lazy content, dynamic
    /// components) is not included.
    /// </summary>
    public static IReadOnlySet<string> ComposedElementTypes(IDocument document)
    {
        var container = new DocumentContainer();
        document.Compose(container);

        var types = new HashSet<string>(StringComparer.Ordinal);
        container.Compose().VisitChildren(element => types.Add(element.GetType().Name));
        return types;
    }
}
