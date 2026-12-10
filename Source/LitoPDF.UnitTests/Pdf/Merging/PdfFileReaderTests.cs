#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using AwesomeAssertions;
using LitoPDF.Drawing.Exceptions;
using LitoPDF.Pdf.Objects;
using LitoPDF.Pdf.Reading;
using NUnit.Framework;
using static LitoPDF.UnitTests.Pdf.Merging.MergeTestSupport;

namespace LitoPDF.UnitTests.Pdf.Merging
{
    /// <summary>The own reader of existing PDFs (WI-07357, docs/adr/0002-importing-existing-pdfs.md).</summary>
    [TestFixture]
    public class PdfFileReaderTests
    {
        private static readonly string[] AllStrings = ["a1", "a2", "a3", "a4", "a5", "a6", "a7", "a8", "a8b", "a9", "a10", "a11", "a12"];

        /// <summary>
        /// strings.pdf holds a string at every nesting level: in arrays and dictionaries of the catalog, in dictionaries inside
        /// arrays, in separate objects. Encrypted with and without object streams, every one must come back decrypted once
        /// (PdfPig 0.1.16 leaves the catalog's strings encrypted and decrypts strings in object streams a second time).
        /// </summary>
        [TestCase("strings.pdf")]
        [TestCase("strings-aes256.pdf")]
        [TestCase("strings-objstm-aes256.pdf")]
        [TestCase("strings-objstm-aes128.pdf")]
        [TestCase("strings-rc4-128.pdf")]
        [TestCase("strings-rc4-40.pdf")]
        public void Decrypts_every_string_exactly_once(string fixture)
        {
            var reader = new PdfFileReader(Fixture(fixture));
            reader.IsEncrypted.Should().Be(fixture != "strings.pdf");

            var strings = new List<string>();
            Collect(reader, reader.Catalog, strings, new HashSet<int>());
            strings.Where(x => x.StartsWith('a')).Order(StringComparer.Ordinal).Should().Equal(AllStrings.Order(StringComparer.Ordinal));
        }

        private static void Collect(PdfFileReader reader, PdfObject value, List<string> strings, HashSet<int> visited)
        {
            switch (value)
            {
                case PdfIndirect reference when visited.Add(reference.Number):
                    Collect(reader, reader.Resolve(reference), strings, visited);
                    break;
                case PdfString text:
                    strings.Add(Encoding.Latin1.GetString(text.Bytes));
                    break;
                case PdfArray array:
                    foreach (var item in array.Items)
                        Collect(reader, item, strings, visited);
                    break;
                case PdfDictionary dictionary:
                    foreach (var (key, item) in dictionary.Entries)
                    {
                        if (key != "Pages")
                            Collect(reader, item, strings, visited);
                    }
                    break;
            }
        }

        [Test]
        public void Reads_classic_and_stream_cross_references_alike()
        {
            foreach (var fixture in new[] { "base.pdf", "base-objstm.pdf", "base-linearized.pdf" })
            {
                var reader = new PdfFileReader(Fixture(fixture));
                reader.Pages.Should().HaveCount(2, fixture);
                reader.Pages[0].MediaBox.Count.Should().Be(4);
                reader.Resolve(reader.Pages[0].Dictionary["Contents"]).Should().BeOfType<PdfStreamObject>();
            }
        }

        [Test]
        public void Repairs_a_file_with_a_broken_cross_reference_table()
        {
            var original = Fixture("base.pdf");
            var text = Encoding.Latin1.GetString(original);

            // a wrong startxref offset
            var startxref = text.LastIndexOf("startxref\n", StringComparison.Ordinal) + 10;
            var broken = text[..startxref] + "99" + text[startxref..];
            new PdfFileReader(Encoding.Latin1.GetBytes(broken)).Pages.Should().HaveCount(2);

            // junk before the header shifts every offset
            new PdfFileReader([.. "garbage\n"u8, .. original]).Pages.Should().HaveCount(2);

            // no cross-reference table and no trailer at all
            var xref = text.LastIndexOf("\nxref\n", StringComparison.Ordinal) + 1;
            var trailer = text.IndexOf("trailer", xref, StringComparison.Ordinal);
            var withoutTable = text[..xref] + text[(text.IndexOf(">>", trailer, StringComparison.Ordinal) + 2)..].Replace("startxref", "");
            withoutTable = withoutTable.Replace("trailer", "");
            new PdfFileReader(Encoding.Latin1.GetBytes(withoutTable)).Pages.Should().HaveCount(2);
        }

        [Test]
        public void Parses_the_syntax_of_section_7_3()
        {
            var lexer = new PdfLexer(Encoding.Latin1.GetBytes(
                "<< /Name#20With#23Hash (lit\\(eral\\)\\n\\101\r\nend) <4A6F2> [1 -2.50 +.5 3 0 R true null] /Nested << /A 12 0 R >> /Empty () >>"));

            var dictionary = (PdfDictionary)lexer.ReadObject()!;
            dictionary.Entries.Select(x => x.Key).Should().Equal("Name With#Hash", "Nested", "Empty");

            var hex = new PdfLexer("<4A6F2>"u8.ToArray()).ReadObject();
            ((PdfString)hex!).Bytes.Should().Equal(0x4A, 0x6F, 0x20);

            var literal = (PdfString)new PdfLexer(Encoding.Latin1.GetBytes("(lit\\(eral\\)\\n\\101\r\nend)")).ReadObject()!;
            Encoding.Latin1.GetString(literal.Bytes).Should().Be("lit(eral)\nA\nend");

            var array = (PdfArray)new PdfLexer("[1 -2.50 +.5 3 0 R true null]"u8.ToArray()).ReadObject()!;
            array.Items[0].Should().BeOfType<PdfInteger>();
            array.Items[1].ToString().Should().Be("-2.5");
            array.Items[2].ToString().Should().Be("0.5");
            array.Items[3].Should().Be(new PdfIndirect(3, 0));
            array.Items[4].Should().Be(PdfBoolean.True);
            array.Items[5].Should().Be(PdfNull.Instance);
        }

        [Test]
        public void Refuses_an_unknown_security_handler()
        {
            var text = Encoding.Latin1.GetString(Fixture("strings-aes256.pdf")).Replace("/Filter /Standard", "/Filter /Unknown0");
            FluentActions.Invoking(() => new PdfFileReader(Encoding.Latin1.GetBytes(text)))
                .Should().Throw<PdfReadException>().WithMessage("*security handler 'Unknown0'*");
        }
    }
}
