using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using AwesomeAssertions;
using LitoPDF.Pdf.Fonts;
using NUnit.Framework;
using SkiaSharp;

namespace LitoPDF.UnitTests.Pdf.Fonts
{
    [TestFixture]
    public class FontEmbedderTests
    {
        private const string CentralEuropeanText = "Příliš žluťoučký kůň úpěl ďábelské ódy. Zażółć gęślą jaźń. Ľúbostný kôň vŕtal ÄÔŇ";

        [Test]
        public void TrueTypeSubsetKeepsGlyphIdsAndOutlinesOfUsedGlyphsOnly()
        {
            using var typeface = LoadLato("Lato-Regular.ttf");
            var glyphText = GlyphText(typeface, CentralEuropeanText);

            var font = FontEmbedder.Embed(typeface, glyphText);

            font.ProgramKind.Should().Be(EmbeddedFontProgramKind.TrueType);
            font.BaseFont.Should().MatchRegex("^[A-Z]{6}\\+Lato-Regular$");

            using var subset = SKTypeface.FromData(SKData.CreateCopy(font.Program));
            subset.Should().NotBeNull();
            subset.GlyphCount.Should().BeGreaterThan(glyphText.Keys.Max(), "glyph IDs are retained");

            var kept = new HashSet<ushort>(glyphText.Keys) { 0 };
            kept.UnionWith(TrueTypeComponents(typeface, kept));

            using var original = new SKFont(typeface, 1000);
            using var subsetFont = new SKFont(subset, 1000);

            for (ushort glyph = 0; glyph < subset.GlyphCount; glyph++)
            {
                var subsetPath = OutlineOf(subsetFont, glyph);

                if (kept.Contains(glyph))
                    subsetPath.Should().Be(OutlineOf(original, glyph), $"glyph {glyph} is used");
                else
                    subsetPath.Should().BeEmpty($"glyph {glyph} is not used");
            }

            font.Program.Length.Should().BeLessThan(typeface.OpenStream().Length / 2);
        }

        [Test]
        public void WidthsMatchSkiaAdvances()
        {
            using var typeface = LoadLato("Lato-Bold.ttf");
            var glyphText = GlyphText(typeface, CentralEuropeanText + " 0123456789 WMil");

            var font = FontEmbedder.Embed(typeface, glyphText);

            using var skiaFont = new SKFont(typeface, 1000) { LinearMetrics = true, Hinting = SKFontHinting.None };
            var glyphs = glyphText.Keys.ToArray();
            var advances = skiaFont.GetGlyphWidths(glyphs);

            font.Widths.Keys.Should().Equal(glyphs.Order());
            for (var i = 0; i < glyphs.Length; i++)
                font.Widths[glyphs[i]].Should().BeCloseTo((int)Math.Round(advances[i]), 1, $"glyph {glyphs[i]}");

            font.DefaultWidth.Should().Be(font.Widths.Values.GroupBy(x => x).OrderByDescending(x => x.Count()).ThenBy(x => x.Key).First().Key);
        }

        [Test]
        public void ToUnicodeMapsCentralEuropeanLetters()
        {
            using var typeface = LoadLato("Lato-Regular.ttf");
            var glyphText = GlyphText(typeface, CentralEuropeanText);

            var font = FontEmbedder.Embed(typeface, glyphText);
            var map = ToUnicodeCMapParser.Parse(font.ToUnicode);

            map.Should().BeEquivalentTo(glyphText);
            foreach (var letter in "řžťůěďźćęąńľôŕŘŽŤŮĚĎŹĆĘĄŃĽÔŔ".Where(CentralEuropeanText.Contains))
                map.Values.Should().Contain(letter.ToString());
        }

        [Test]
        public void GlyphsWithoutTextMapToAnEmptyString()
        {
            // a further glyph of a cluster: its text belongs to the first glyph, yet PDF/A-u wants every code mapped
            using var typeface = LoadLato("Lato-Regular.ttf");
            var glyphText = GlyphText(typeface, "ab");
            var second = glyphText.Keys.Max();
            glyphText[second] = "";

            var font = FontEmbedder.Embed(typeface, glyphText);
            var map = ToUnicodeCMapParser.Parse(font.ToUnicode);

            map.Should().ContainKey(glyphText.Keys.Min());
            map[second].Should().BeEmpty();
            Encoding.ASCII.GetString(font.ToUnicode).Should().Contain($"<{second:X4}> <>\n");
        }

        [Test]
        public void DescriptorValues()
        {
            using var regular = LoadLato("Lato-Regular.ttf");
            using var italic = LoadLato("Lato-BoldItalic.ttf");

            var regularFont = FontEmbedder.Embed(regular, GlyphText(regular, "Hx"));
            var italicFont = FontEmbedder.Embed(italic, GlyphText(italic, "Hx"));

            var d = regularFont.Descriptor;
            d.Flags.Should().Be(4, "Lato is a symbolic (CID-keyed) sans serif, not fixed pitch, upright");
            d.ItalicAngle.Should().Be(0);
            d.Ascent.Should().BeGreaterThan(700).And.BeLessThan(1200);
            d.Descent.Should().BeLessThan(0).And.BeGreaterThan(-400);
            d.CapHeight.Should().BeInRange(650, 800);
            d.XHeight.Should().BeInRange(450, 560);
            d.FontBBox.Left.Should().BeLessThan(0);
            d.FontBBox.Top.Should().BeGreaterThan(d.Ascent - 1);
            d.StemV.Should().Be(82);

            using var skiaFont = new SKFont(regular, 1000);
            d.CapHeight.Should().BeCloseTo((int)Math.Round(skiaFont.Metrics.CapHeight), 2);

            italicFont.Descriptor.Flags.Should().Be(4 | 64);
            italicFont.Descriptor.ItalicAngle.Should().BeNegative();
            italicFont.Descriptor.StemV.Should().Be(136);
        }

        [Test]
        public void OutputIsDeterministicAndTagDependsOnGlyphs()
        {
            using var typeface = LoadLato("Lato-Regular.ttf");

            var first = FontEmbedder.Embed(typeface, GlyphText(typeface, CentralEuropeanText));
            using var again = LoadLato("Lato-Regular.ttf");
            var second = FontEmbedder.Embed(again, GlyphText(again, CentralEuropeanText));
            var other = FontEmbedder.Embed(typeface, GlyphText(typeface, "other glyphs"));

            second.Program.Should().Equal(first.Program);
            second.ToUnicode.Should().Equal(first.ToUnicode);
            second.BaseFont.Should().Be(first.BaseFont);
            second.Widths.Should().Equal(first.Widths);
            other.BaseFont.Should().NotBe(first.BaseFont);
        }

        [Test]
        public void CffFontIsEmbeddedAsBareCffWithGlyphIdsAsCids()
        {
            using var typeface = LoadTestFont("SourceSans3-Regular.otf");
            var glyphText = GlyphText(typeface, CentralEuropeanText);

            var font = FontEmbedder.Embed(typeface, glyphText);

            font.ProgramKind.Should().Be(EmbeddedFontProgramKind.CffCid);
            font.BaseFont.Should().MatchRegex("^[A-Z]{6}\\+SourceSans3-Regular$");
            font.Program[0].Should().Be(1, "a bare CFF program starts with major version 1");
            CffProgram.FindGlyphWithDifferentCid(font.Program, glyphText.Keys).Should().BeNull("the font is not CID-keyed");
            CffGlyphCount(font.Program).Should().Be(glyphText.Keys.Max() + 1, "glyph IDs are retained up to the last used glyph");

            using var skiaFont = new SKFont(typeface, 1000) { LinearMetrics = true, Hinting = SKFontHinting.None };
            var glyphs = glyphText.Keys.ToArray();
            var advances = skiaFont.GetGlyphWidths(glyphs);
            for (var i = 0; i < glyphs.Length; i++)
                font.Widths[glyphs[i]].Should().BeCloseTo((int)Math.Round(advances[i]), 1);

            ToUnicodeCMapParser.Parse(font.ToUnicode).Should().BeEquivalentTo(glyphText);
            font.Descriptor.Flags.Should().Be(4);
        }

        [Test]
        public void CffSubsetKeepsOutlinesOfUsedGlyphsOnly()
        {
            using var typeface = LoadTestFont("SourceSans3-Regular.otf");
            var glyphText = GlyphText(typeface, CentralEuropeanText);

            // the OpenType file the bare CFF program is cut from; Skia reads it, so outlines can be compared
            var sfnt = HarfBuzzSubsetter.Subset(typeface, glyphText.Keys, FontEmbedder.DroppedTables);
            using var subset = SKTypeface.FromData(SKData.CreateCopy(sfnt));
            using var original = new SKFont(typeface, 1000);
            using var subsetFont = new SKFont(subset, 1000);

            var kept = new HashSet<ushort>(glyphText.Keys) { 0 };
            for (ushort glyph = 0; glyph < subset.GlyphCount; glyph++)
            {
                if (kept.Contains(glyph))
                    OutlineOf(subsetFont, glyph).Should().Be(OutlineOf(original, glyph), $"glyph {glyph} is used");
                else
                    OutlineOf(subsetFont, glyph).Should().BeEmpty($"glyph {glyph} is not used");
            }

            FontEmbedder.Embed(typeface, glyphText).Program.Should().Equal(CffProgram.ExtractTable(sfnt, OpenTypeTables.CffTag));
        }

        [Test]
        public void GlyphOutsideTheFontIsRejected()
        {
            using var typeface = LoadLato("Lato-Regular.ttf");

            var act = () => FontEmbedder.Embed(typeface, new Dictionary<ushort, string> { [(ushort)typeface.GlyphCount] = "x" });

            act.Should().Throw<ArgumentException>();
        }

        [TestCase(0, 82)]
        [TestCase(100, 28)]
        [TestCase(400, 82)]
        [TestCase(700, 136)]
        [TestCase(900, 172)]
        public void StemVFollowsWeight(int weight, int stemV) => FontEmbedder.StemV(weight).Should().Be(stemV);

        [TestCase("Lato-Regular", "Lato-Regular")]
        [TestCase("My Font (Bold)/x%", "MyFontBoldx")]
        [TestCase("Žluťák-Bold", "luk-Bold")]
        public void PostScriptNameIsSanitised(string name, string expected)
        {
            using var typeface = LoadLato("Lato-Regular.ttf");
            FontEmbedder.SanitizePostScriptName(name, typeface).Should().Be(expected);
        }

        /// <summary>
        /// Writes subsets for an independent check with fontTools (see docs/sources-log.md, WI-07352):
        /// set LITOPDF_FONT_DUMP to a directory, run this test, then run <c>ttx</c> over the files.
        /// </summary>
        [Test, Explicit("writes files for external validation")]
        public void WriteSubsetsForExternalValidation()
        {
            var directory = Environment.GetEnvironmentVariable("LITOPDF_FONT_DUMP") ?? Path.Combine(Path.GetTempPath(), "litopdf-font-dump");
            Directory.CreateDirectory(directory);

            using var lato = LoadLato("Lato-Regular.ttf");
            File.WriteAllBytes(Path.Combine(directory, "lato-subset.ttf"), FontEmbedder.Embed(lato, GlyphText(lato, CentralEuropeanText)).Program);

            using var sourceSans = LoadTestFont("SourceSans3-Regular.otf");
            File.WriteAllBytes(Path.Combine(directory, "sourcesans-subset.cff"), FontEmbedder.Embed(sourceSans, GlyphText(sourceSans, CentralEuropeanText)).Program);
            File.WriteAllBytes(Path.Combine(directory, "sourcesans-subset.otf"), HarfBuzzSubsetter.Subset(sourceSans, GlyphText(sourceSans, CentralEuropeanText).Keys, FontEmbedder.DroppedTables));

            TestContext.Out.WriteLine(directory);
        }

        private static SKTypeface LoadLato(string fileName)
        {
            using var stream = typeof(FontEmbedder).Assembly.GetManifestResourceStream($"LitoPDF.Resources.DefaultFont.{fileName}")
                ?? throw new InvalidOperationException(fileName);
            return SKTypeface.FromStream(stream) ?? throw new InvalidOperationException(fileName);
        }

        private static SKTypeface LoadTestFont(string fileName)
        {
            var path = Path.Combine(TestContext.CurrentContext.TestDirectory, "Resources", "Fonts", fileName);
            return SKTypeface.FromFile(path) ?? throw new InvalidOperationException(path);
        }

        /// <summary>Glyph of every character as the first use would report it (one glyph per code point, no shaping).</summary>
        private static Dictionary<ushort, string> GlyphText(SKTypeface typeface, string text)
        {
            using var font = new SKFont(typeface);
            var result = new Dictionary<ushort, string>();

            for (var i = 0; i < text.Length; i += char.IsSurrogatePair(text, i) ? 2 : 1)
            {
                var character = char.ConvertFromUtf32(char.ConvertToUtf32(text, i));
                var glyph = font.GetGlyph(char.ConvertToUtf32(text, i));
                glyph.Should().NotBe(0, $"the font has '{character}'");
                result.TryAdd(glyph, character);
            }

            return result;
        }

        private static string OutlineOf(SKFont font, ushort glyph)
        {
            using var path = font.GetGlyphPath(glyph);
            return path?.ToSvgPathData() ?? string.Empty;
        }

        /// <summary>Components of composite TrueType glyphs (OpenType glyf table), recursively.</summary>
        private static HashSet<ushort> TrueTypeComponents(SKTypeface typeface, IEnumerable<ushort> glyphs)
        {
            typeface.TryGetTableData(0x68656164, out var head).Should().BeTrue();
            typeface.TryGetTableData(0x6C6F6361, out var loca).Should().BeTrue();
            typeface.TryGetTableData(0x676C7966, out var glyf).Should().BeTrue();
            var longOffsets = BinaryPrimitives.ReadInt16BigEndian(head.AsSpan(50)) == 1;

            int Offset(int glyph) => longOffsets
                ? (int)BinaryPrimitives.ReadUInt32BigEndian(loca.AsSpan(glyph * 4))
                : BinaryPrimitives.ReadUInt16BigEndian(loca.AsSpan(glyph * 2)) * 2;

            var result = new HashSet<ushort>();
            var pending = new Stack<ushort>(glyphs);

            while (pending.Count > 0)
            {
                var glyph = pending.Pop();
                var start = Offset(glyph);
                if (Offset(glyph + 1) == start || BinaryPrimitives.ReadInt16BigEndian(glyf.AsSpan(start)) >= 0)
                    continue;

                var p = start + 10;
                ushort flags;
                do
                {
                    flags = BinaryPrimitives.ReadUInt16BigEndian(glyf.AsSpan(p));
                    var component = BinaryPrimitives.ReadUInt16BigEndian(glyf.AsSpan(p + 2));
                    p += 4 + ((flags & 0x0001) != 0 ? 4 : 2);
                    p += (flags & 0x0008) != 0 ? 2 : (flags & 0x0040) != 0 ? 4 : (flags & 0x0080) != 0 ? 8 : 0;

                    if (result.Add(component))
                        pending.Push(component);
                } while ((flags & 0x0020) != 0);
            }

            return result;
        }

        /// <summary>Number of glyphs of a bare CFF program: the count of its CharStrings INDEX (Technical Note #5176).</summary>
        private static int CffGlyphCount(byte[] cff)
        {
            // Name INDEX after the header, then the Top DICT INDEX (one entry); the CharStrings offset is operator 17
            int SkipIndex(int position)
            {
                var count = BinaryPrimitives.ReadUInt16BigEndian(cff.AsSpan(position));
                if (count == 0)
                    return position + 2;
                var offSize = cff[position + 2];
                var last = 0;
                for (var i = 0; i < offSize; i++)
                    last = (last << 8) | cff[position + 3 + count * offSize + i];
                return position + 3 + (count + 1) * offSize + last - 1;
            }

            var topIndex = SkipIndex(cff[2]);
            var topOffSize = cff[topIndex + 2];
            var topStart = topIndex + 3 + 2 * topOffSize - 1 + 1;
            var topEnd = SkipIndex(topIndex);

            var operand = 0;
            for (var p = topStart; p < topEnd;)
            {
                int b0 = cff[p];
                if (b0 == 17)
                    return BinaryPrimitives.ReadUInt16BigEndian(cff.AsSpan(operand));
                if (b0 == 12) { p += 2; continue; }
                if (b0 <= 21) { p++; continue; }
                if (b0 == 28) { operand = BinaryPrimitives.ReadInt16BigEndian(cff.AsSpan(p + 1)); p += 3; }
                else if (b0 == 29) { operand = BinaryPrimitives.ReadInt32BigEndian(cff.AsSpan(p + 1)); p += 5; }
                else if (b0 == 30) { p++; while ((cff[p] & 0x0F) != 0x0F && (cff[p] & 0xF0) != 0xF0) p++; p++; }
                else if (b0 <= 246) { operand = b0 - 139; p++; }
                else if (b0 <= 250) { operand = (b0 - 247) * 256 + cff[p + 1] + 108; p += 2; }
                else { operand = -(b0 - 251) * 256 - cff[p + 1] - 108; p += 2; }
            }

            throw new FormatException("The CFF Top DICT has no CharStrings.");
        }
    }
}
