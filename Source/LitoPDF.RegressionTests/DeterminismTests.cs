using AwesomeAssertions;
using LitoPDF.Fluent;
using LitoPDF.GoldenDocuments;
using LitoPDF.RegressionTests.Infrastructure;
using NUnit.Framework;

namespace LitoPDF.RegressionTests;

/// <summary>Every golden document, generated twice from fresh instances, gives byte-identical PDFs.</summary>
[TestFixture]
[Category(GoldenCases.Category)]
public class DeterminismTests
{
    [TestCaseSource(typeof(GoldenCases), nameof(GoldenCases.All))]
    public void GeneratedTwice_GivesIdenticalBytes(GoldenDocument document)
    {
        var first = GoldenCases.Pdf(document);
        var second = document.Create().GeneratePdf();

        // compare as a whole first: Should().Equal on megabyte arrays reports slowly
        if (first.AsSpan().SequenceEqual(second))
            return;

        var firstDifference = Enumerable.Range(0, Math.Min(first.Length, second.Length)).FirstOrDefault(i => first[i] != second[i]);
        first.Length.Should().Be(second.Length, $"both generations of '{document.Name}' have the same length");
        Assert.Fail($"'{document.Name}' generated twice differs at byte {firstDifference} (length {first.Length}).");
    }
}
