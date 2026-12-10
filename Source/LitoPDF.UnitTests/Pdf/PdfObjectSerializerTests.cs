#nullable enable
using System.IO;
using System.Text;
using AwesomeAssertions;
using LitoPDF.Pdf.Content;
using LitoPDF.Pdf.Objects;
using NUnit.Framework;

namespace LitoPDF.UnitTests.Pdf
{
    [TestFixture]
    public class PdfObjectSerializerTests
    {
        private static string Write(PdfObject value) => value.ToString();

        [TestCase(0, "0")]
        [TestCase(1, "1")]
        [TestCase(-1, "-1")]
        [TestCase(1.5, "1.5")]
        [TestCase(-0.25, "-0.25")]
        [TestCase(0.00004, "0")]
        [TestCase(-0.00004, "0")]
        [TestCase(0.00005, "0.0001")]
        [TestCase(123.456789, "123.4568")]
        [TestCase(841.89, "841.89")]
        [TestCase(1e-10, "0")]
        [TestCase(100000.1, "100000.1")]
        [TestCase(double.NaN, "0")]
        public void Reals_AreCompactInvariantAndNeverExponential(double value, string expected)
        {
            Write(new PdfReal(value)).Should().Be(expected);
        }

        [Test]
        public void Reals_DoNotDependOnTheCulture()
        {
            var culture = System.Globalization.CultureInfo.CurrentCulture;
            try
            {
                System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("cs-CZ");
                Write(new PdfReal(-1234.5)).Should().Be("-1234.5");
                Write(new PdfInteger(-1234567)).Should().Be("-1234567");
            }
            finally
            {
                System.Globalization.CultureInfo.CurrentCulture = culture;
            }
        }

        [Test]
        public void Real_HonoursTheDecimalPlaces()
        {
            Write(new PdfReal(1.23456789, 2)).Should().Be("1.23");
            Write(new PdfReal(0.999, 2)).Should().Be("1");
            Write(new PdfReal(2.5, 0)).Should().Be("3");
        }

        [Test]
        public void LiteralString_EscapesBackslashParenthesesAndLineEnds()
        {
            Write(new PdfString(Encoding.ASCII.GetBytes("a(b)c\\d\re\nf\tg"))).Should().Be(@"(a\(b\)c\\d\re\nf\011g)");
        }

        [Test]
        public void HexString_IsUppercase()
        {
            Write(new PdfString([0x00, 0xAB, 0xFF], hex: true)).Should().Be("<00ABFF>");
        }

        [Test]
        public void TextString_AsciiIsLiteral_OtherTextIsUtf16WithByteOrderMark()
        {
            Write(PdfString.FromText("Invoice (draft)")).Should().Be(@"(Invoice \(draft\))");
            Write(PdfString.FromText("Žluť")).Should().Be("<FEFF017D006C00750165>");
        }

        [Test]
        public void Name_EncodesDelimitersSpacesAndNonAsciiAsHexPairs()
        {
            Write(new PdfName("Type")).Should().Be("/Type");
            Write(new PdfName("A B#C/D(E)")).Should().Be("/A#20B#23C#2FD#28E#29");
            Write(new PdfName("Ž")).Should().Be("/#C5#BD");
        }

        [Test]
        public void Dictionary_KeepsTheOrderOfItsKeysAndReplacesInPlace()
        {
            var dictionary = new PdfDictionary()
                .SetName("Type", "Annot")
                .Set("Rect", PdfArray.Reals(1, 2.5, 3, 4))
                .Set("Missing", null)
                .Set("Border", new PdfArray(0, 0, 0))
                .Set("P", new PdfReference(12));
            dictionary.Set("Rect", PdfArray.Reals(5, 6, 7, 8));

            Write(dictionary).Should().Be("<</Type /Annot /Rect [5 6 7 8] /Border [0 0 0] /P 12 0 R>>");
        }

        [Test]
        public void Array_OfMixedObjects()
        {
            Write(new PdfArray(new PdfReference(3), new PdfName("XYZ"), 0, new PdfReal(841.5), PdfNull.Instance, true, PdfString.FromText("x")))
                .Should().Be("[3 0 R /XYZ 0 841.5 null true (x)]");
        }

        [Test]
        public void FileWriter_WritesCorrectCrossReferenceOffsetsAndAnId()
        {
            using var stream = new MemoryStream();
            using (var writer = new PdfFileWriter(stream))
            {
                writer.WriteHeader();
                var pages = writer.Reserve();
                var content = writer.WriteCompressedStream(new PdfDictionary(), "0 0 10 10 re f"u8);
                var page = writer.WriteObject(new PdfDictionary().SetName("Type", "Page").Set("Parent", pages).Set("Contents", content)
                    .Set("MediaBox", new PdfArray(0, 0, 10, 10)));
                writer.WriteObject(pages, new PdfDictionary().SetName("Type", "Pages").Set("Kids", new PdfArray(page)).Set("Count", 1));
                var catalog = writer.WriteObject(new PdfDictionary().SetName("Type", "Catalog").Set("Pages", pages));
                writer.Finish(catalog, null);
            }

            var bytes = stream.ToArray();
            PdfFileChecks.CheckCrossReferenceTable(bytes).Should().HaveCount(4);
            Encoding.Latin1.GetString(bytes).Should().MatchRegex(@"/ID \[<[0-9A-F]{32}> <[0-9A-F]{32}>\]");

            using var pdf = UglyToad.PdfPig.PdfDocument.Open(bytes);
            pdf.NumberOfPages.Should().Be(1);
        }

        [Test]
        public void FileWriter_RefusesToFinishWithAReservedObjectNotWritten()
        {
            using var stream = new MemoryStream();
            using var writer = new PdfFileWriter(stream);
            writer.WriteHeader();
            writer.Reserve();
            var catalog = writer.WriteObject(new PdfDictionary());

            FluentActions.Invoking(() => writer.Finish(catalog, null)).Should().Throw<System.InvalidOperationException>();
        }

        [Test]
        public void FlateStreams_UseTheZlibFormat()
        {
            using var stream = new MemoryStream();
            using (var writer = new PdfFileWriter(stream))
            {
                writer.WriteHeader();
                writer.WriteCompressedStream(new PdfDictionary(), Encoding.ASCII.GetBytes(new string('x', 1000)));
            }

            var text = Encoding.Latin1.GetString(stream.ToArray());
            var start = text.IndexOf("stream\n", System.StringComparison.Ordinal) + "stream\n".Length;
            var end = text.IndexOf("\nendstream", System.StringComparison.Ordinal);
            var compressed = stream.ToArray()[start..end];
            text.Should().Contain($"/Filter /FlateDecode /Length {compressed.Length}");

            using var zlib = new System.IO.Compression.ZLibStream(new MemoryStream(compressed), System.IO.Compression.CompressionMode.Decompress);
            using var reader = new StreamReader(zlib, Encoding.ASCII);
            reader.ReadToEnd().Should().Be(new string('x', 1000));
        }

        [Test]
        public void ContentStream_TracksStateAndWritesGlyphArrays()
        {
            var builder = new ContentStreamBuilder();
            builder.SetFillColor(0xFF0000);
            builder.SetFillColor(0xFF0000);
            builder.FillRectangle(10, 20, 30, 5);
            builder.BeginText();
            builder.SetFont("F1"u8.ToArray(), 12);
            builder.SetTextMatrix(new PdfMatrix(1, 0, 0, 1, 10, 700));
            builder.ShowGlyph(0x0041);
            builder.ShowGlyph(0x0102);
            builder.Adjust(-12.345);
            builder.ShowGlyph(0x0003);
            builder.Adjust(5);
            builder.Adjust(1);
            builder.EndText();

            Encoding.ASCII.GetString(builder.Data).Should().Be(
                "1 0 0 rg\n" +
                "10 5 20 15 re f\n" +
                "BT\n/F1 12 Tf\n1 0 0 1 10 700 Tm\n[<00410102>-12.35<0003>5 1]TJ\nET\n");
        }

        [Test]
        public void Matrix_RotationAndComposition()
        {
            var rotated = PdfMatrix.Rotation(90).Then(PdfMatrix.Translation(10, 0));
            rotated.Transform(1, 0).Should().Be((10.0, 1.0));
            PdfMatrix.Rotation(90).TransformBounds(0, 0, 20, 10).Should().Be((-10.0, 0.0, 0.0, 20.0));
        }
    }
}
