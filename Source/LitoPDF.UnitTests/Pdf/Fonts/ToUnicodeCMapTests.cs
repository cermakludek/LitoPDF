using System.Collections.Generic;
using System.Linq;
using System.Text;
using AwesomeAssertions;
using LitoPDF.Pdf.Fonts;
using NUnit.Framework;

namespace LitoPDF.UnitTests.Pdf.Fonts
{
    [TestFixture]
    public class ToUnicodeCMapTests
    {
        [Test]
        public void WritesCompleteCMapFile()
        {
            var text = Encoding.ASCII.GetString(ToUnicodeCMap.Build(new Dictionary<ushort, string> { [3] = " " }));

            text.Should().StartWith("/CIDInit /ProcSet findresource begin\n12 dict begin\nbegincmap\n");
            text.Should().Contain("/CIDSystemInfo << /Registry (Adobe) /Ordering (UCS) /Supplement 0 >> def\n");
            text.Should().Contain("/CMapName /Adobe-Identity-UCS def\n/CMapType 2 def\n");
            text.Should().Contain("1 begincodespacerange\n<0000> <FFFF>\nendcodespacerange\n");
            text.Should().Contain("1 beginbfchar\n<0003> <0020>\nendbfchar\n");
            text.Should().EndWith("endcmap\nCMapName currentdict /CMap defineresource pop\nend\nend\n");
        }

        [Test]
        public void LeavesOutNullAndByteOrderMarks()
        {
            // PDF/A-2u/3u (ISO 19005-2 6.2.11.7.2) forbid U+0000, U+FEFF and U+FFFE as Unicode values
            var map = ToUnicodeCMapParser.Parse(ToUnicodeCMap.Build(new Dictionary<ushort, string>
            {
                [20] = "\uFEFF",
                [21] = "a\u0000b",
                [22] = "\uFFFEc",
            }));

            map.Should().BeEquivalentTo(new Dictionary<ushort, string> { [20] = "", [21] = "ab", [22] = "c" });
        }
        [Test]
        public void MapsSurrogatePairsClustersAndEmptyText()
        {
            var map = ToUnicodeCMapParser.Parse(ToUnicodeCMap.Build(new Dictionary<ushort, string>
            {
                [10] = "\U0001D400", // MATHEMATICAL BOLD CAPITAL A
                [11] = "\U0001F600", // emoji
                [12] = "fi", // ligature
                [13] = "č", // c + combining caron, one cluster
                [14] = "", // second glyph of a cluster
                [15] = "\uD800", // unpaired surrogate
            }));

            map.Should().BeEquivalentTo(new Dictionary<ushort, string>
            {
                [10] = "\U0001D400",
                [11] = "\U0001F600",
                [12] = "fi",
                [13] = "č",
                [14] = "", // mapped to nothing: PDF/A-u wants every used code mapped
                [15] = "�",
            });
        }

        [Test]
        public void SurrogatePairIsWrittenAsUtf16BigEndian()
        {
            var text = Encoding.ASCII.GetString(ToUnicodeCMap.Build(new Dictionary<ushort, string> { [5] = "\U0001D400" }));

            text.Should().Contain("<0005> <D835DC00>\n");
        }

        [Test]
        public void ConsecutiveCodesAndCharactersBecomeRanges()
        {
            var input = new Dictionary<ushort, string>
            {
                [0x41] = "a", [0x42] = "b", [0x43] = "c", // range
                [0x50] = "x", // single
                [0xFE] = "þ", [0xFF] = "ÿ", [0x100] = "Ā", // the range must not cross the low byte of the code
            };

            var text = Encoding.ASCII.GetString(ToUnicodeCMap.Build(input));

            text.Should().Contain("<0041> <0043> <0061>\n");
            text.Should().Contain("<00FE> <00FF> <00FE>\n");
            text.Should().Contain("<0100> <0100>\n");
            ToUnicodeCMapParser.Parse(Encoding.ASCII.GetBytes(text)).Should().BeEquivalentTo(input);
        }

        [Test]
        public void BlocksHoldAtMostHundredEntriesInCodeOrder()
        {
            // every second code, so no ranges form
            var input = Enumerable.Range(0, 250).ToDictionary(x => (ushort)(x * 2), x => ((char)('A' + x % 26)).ToString());

            var bytes = ToUnicodeCMap.Build(input);
            var text = Encoding.ASCII.GetString(bytes);

            text.Should().Contain("100 beginbfchar").And.Contain("50 beginbfchar");
            ToUnicodeCMapParser.Parse(bytes).Should().BeEquivalentTo(input);

            var codes = ToUnicodeCMapParser.CodesInFileOrder(bytes);
            codes.Should().BeInAscendingOrder();
        }

        [Test]
        public void IsDeterministicWhateverTheInputOrder()
        {
            var forward = new Dictionary<ushort, string>();
            var backward = new Dictionary<ushort, string>();
            for (ushort i = 1; i < 300; i += 3)
                forward[i] = ((char)(0x100 + i)).ToString();
            foreach (var pair in forward.Reverse())
                backward[pair.Key] = pair.Value;

            ToUnicodeCMap.Build(forward).Should().Equal(ToUnicodeCMap.Build(backward));
        }
    }
}
