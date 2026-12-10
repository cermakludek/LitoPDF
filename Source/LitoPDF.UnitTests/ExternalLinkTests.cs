using NUnit.Framework;
using LitoPDF.Elements;
using LitoPDF.UnitTests.TestEngine;

namespace LitoPDF.UnitTests
{
    [TestFixture]
    public class ExternalLinkTests
    {
        [Test]
        public void Measure() => SimpleContainerTests.Measure<Hyperlink>();
        
        // TODO: consider tests for the Draw method
    }
}
