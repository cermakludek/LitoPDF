using NUnit.Framework;
using LitoPDF.Elements;
using LitoPDF.UnitTests.TestEngine;

namespace LitoPDF.UnitTests
{
    [TestFixture]
    public class InternalLocationTests
    {
        [Test]
        public void Measure() => SimpleContainerTests.Measure<SectionLink>();
        
        // TODO: consider tests for the Draw method
    }
}
