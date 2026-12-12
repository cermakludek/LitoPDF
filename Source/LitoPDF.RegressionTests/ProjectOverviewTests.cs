using AwesomeAssertions;
using LitoPDF.Fluent;
using LitoPDF.GoldenDocuments;
using LitoPDF.RegressionTests.Infrastructure;
using NUnit.Framework;

namespace LitoPDF.RegressionTests;

/// <summary>
/// The golden document <c>project-overview</c>, the acceptance proof of SVG, box appearance, paging and structure together:
/// it is built from the fluent API without the <c>Canvas</c> element, so everything in it is vector graphics or text.
/// </summary>
[Category(GoldenCases.Category)]
public class ProjectOverviewTests
{
    [Test]
    public void ProjectOverview_NeverUsesTheCanvasElement()
    {
        var types = GoldenInspection.ComposedElementTypes(GoldenCatalog.ProjectOverview.Create());

        types.Should().NotContain("Canvas", "project-overview draws its graphics with SVG and box appearance only");
        types.Should().Contain(["SvgDrawing", "Opacity", "MultiColumnElement", "Rotate", "StyledBox"]);
    }

    [Test]
    public void Inspection_FindsTheCanvasElement_WhereADocumentUsesIt()
    {
        var document = Document.Create(container => container.Page(page => page.Content().Canvas((_, _) => { })));

        GoldenInspection.ComposedElementTypes(document).Should().Contain("Canvas");
    }
}