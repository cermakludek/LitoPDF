using System;
using AwesomeAssertions;
using NUnit.Framework;

namespace LitoPDF.UnitTests
{
    [TestFixture]
    public class SharedImageTests
    {
        [Test]
        public void InvalidImageDataThrowsClearError()
        {
            Action action = () => Infrastructure.Image.FromBinaryData(new byte[] { 1, 2, 3 });

            action.Should().Throw<ArgumentException>().WithMessage("Cannot decode the provided image*");
        }
    }
}
