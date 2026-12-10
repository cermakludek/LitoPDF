using AwesomeAssertions;
using NUnit.Framework;

namespace LitoPDF.UnitTests
{
    [SetUpFixture]
    public class TestsBase
    {
        [OneTimeSetUp]
        public void RunBeforeAnyTests()
        {
            AssertionConfiguration.Current.Equivalency.Modify(options => options
                .IncludingNestedObjects()
                .IncludingInternalProperties()
                .IncludingInternalFields()
                .AllowingInfiniteRecursion()
                .PreferringRuntimeMemberTypes()
                .WithTracing()
                .WithStrictOrdering());
        }
    }
}
