#nullable enable
using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using AwesomeAssertions;
using LitoPDF.Drawing;
using LitoPDF.Fluent;
using LitoPDF.Helpers;
using LitoPDF.Infrastructure;
using LitoPDF.Pdf.Metadata;
using NUnit.Framework;
using SkiaSharp;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Tokens;

namespace LitoPDF.UnitTests.Pdf
{
    /// <summary>
    /// PDF/A-2b/2u/3b/3u of LitoPDF's own writer (WI-07355): XMP metadata equal to the Info dictionary, the sRGB output
    /// intent, page transparency groups, caller-defined XMP properties, language, compression, the compatibility of the
    /// PdfA flag and the SkiaSharp path. The external validation (veraPDF) runs over the golden documents in
    /// scripts/validate-pdfs.ps1.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public class PdfAConformanceTests
    {
        private static readonly DateTime Created = new(2026, 12, 10, 13, 5, 9, DateTimeKind.Utc);
        private static readonly XNamespace Rdf = XmpPacket.RdfNamespace;
        private static readonly XNamespace Dc = XmpPacket.DublinCoreNamespace;
        private static readonly XNamespace XmpBasic = XmpPacket.XmpBasicNamespace;
        private static readonly XNamespace AdobePdf = XmpPacket.AdobePdfNamespace;
        private static readonly XNamespace PdfAId = XmpPacket.PdfAIdNamespace;
        private static readonly XNamespace PdfASchema = XmpPacket.PdfASchemaNamespace;
        private static readonly XNamespace PdfAProperty = XmpPacket.PdfAPropertyNamespace;

        private static DocumentMetadata Metadata(PdfConformance conformance = PdfConformance.None) => new()
        {
            Title = "Faktura – zkouška <&> \"PDF/A\"",
            Author = "Intelis s.r.o.",
            Subject = "Zkouška PDF/A",
            Keywords = "pdf, archiv",
            Creator = "LitoPDF tests",
            CreationDate = Created,
            ModifiedDate = Created.AddHours(2),
            PdfConformance = conformance,
        };

        private static Document TextDocument(DocumentMetadata metadata, string text = "Příliš žluťoučký kůň úpěl ďábelské ódy. Zażółć gęślą jaźń.") =>
            Document.Create(d => d.Page(p =>
            {
                p.Size(PageSizes.A5);
                p.Margin(20);
                p.Content().Text(text);
            })).WithMetadata(metadata);

        #region XMP metadata

        [TestCase(PdfConformance.PdfA2b, 2, "B")]
        [TestCase(PdfConformance.PdfA2u, 2, "U")]
        [TestCase(PdfConformance.PdfA3b, 3, "B")]
        [TestCase(PdfConformance.PdfA3u, 3, "U")]
        public void Xmp_IdentifiesTheLevel(PdfConformance conformance, int part, string level)
        {
            var pdf = PdfWriterScope.GenerateWithLitoPdf(TextDocument(Metadata(conformance)));
            PdfWriterScope.Keep("pdfa-" + conformance.ToString().ToLowerInvariant(), pdf);
            var xmp = Xmp(pdf);

            Value(xmp, PdfAId + "part").Should().Be(part.ToString(System.Globalization.CultureInfo.InvariantCulture));
            Value(xmp, PdfAId + "conformance").Should().Be(level);
        }

        [Test]
        public void Xmp_WithoutConformance_HasNoIdentificationButTheSameMetadata()
        {
            // without PDF/A only caller properties (or PDF/UA) give a packet
            var metadata = Metadata();
            metadata.XmpProperties.Add(new XmpProperty("https://example.com/ns/", "ex", "Kind", "test"));
            var pdf = PdfWriterScope.GenerateWithLitoPdf(TextDocument(metadata));
            var xmp = Xmp(pdf);

            xmp.Descendants(PdfAId + "part").Should().BeEmpty();
            Value(xmp, XmpBasic + "CreatorTool").Should().Be("LitoPDF tests");
        }

        [Test]
        public void Xmp_EqualsTheInfoDictionary()
        {
            var pdf = PdfWriterScope.GenerateWithLitoPdf(TextDocument(Metadata(PdfConformance.PdfA3u)));
            using var document = PdfDocument.Open(pdf);
            var info = document.Information;
            var xmp = Xmp(pdf);

            info.Title.Should().Be("Faktura – zkouška <&> \"PDF/A\"");
            AlternativeDefault(xmp, Dc + "title").Should().Be(info.Title);
            xmp.Descendants(Dc + "creator").Single().Descendants(Rdf + "li").Select(x => x.Value).Should().Equal(info.Author);
            AlternativeDefault(xmp, Dc + "description").Should().Be(info.Subject);
            Value(xmp, AdobePdf + "Keywords").Should().Be(info.Keywords);
            Value(xmp, XmpBasic + "CreatorTool").Should().Be(info.Creator);
            Value(xmp, AdobePdf + "Producer").Should().Be(info.Producer).And.Be("LitoPDF");

            info.CreationDate.Should().Be("D:20261210130509+00'00'");
            Value(xmp, XmpBasic + "CreateDate").Should().Be("2026-12-10T13:05:09+00:00");
            info.ModifiedDate.Should().Be("D:20261210150509+00'00'");
            Value(xmp, XmpBasic + "ModifyDate").Should().Be("2026-12-10T15:05:09+00:00");
            Value(xmp, XmpBasic + "MetadataDate").Should().Be("2026-12-10T15:05:09+00:00");
        }

        [Test]
        public void Xmp_DatesKeepTheOffsetOfALocalDate()
        {
            var metadata = Metadata(PdfConformance.PdfA2b);
            metadata.CreationDate = new DateTime(2026, 7, 1, 10, 0, 0, DateTimeKind.Local);
            var offset = TimeZoneInfo.Local.GetUtcOffset(metadata.CreationDate);

            var pdf = PdfWriterScope.GenerateWithLitoPdf(TextDocument(metadata));
            using var document = PdfDocument.Open(pdf);

            var sign = offset < TimeSpan.Zero ? "-" : "+";
            Value(Xmp(pdf), XmpBasic + "CreateDate").Should().Be($"2026-07-01T10:00:00{sign}{offset.Duration():hh\\:mm}");
            document.Information.CreationDate.Should().Be($"D:20260701100000{sign}{offset.Duration():hh\\'mm}'");
        }

        [Test]
        public void MetadataText_WithLineBreaksAndControlCharacters_StaysEqualInInfoAndXmp()
        {
            var metadata = Metadata(PdfConformance.PdfA2u);
            metadata.Title = "Řádek 1\r\nŘádek 2\u0001 & <konec>";

            var pdf = PdfWriterScope.GenerateWithLitoPdf(TextDocument(metadata));
            using var document = PdfDocument.Open(pdf);

            document.Information.Title.Should().Be("Řádek 1\r\nŘádek 2 & <konec>", "characters XML cannot hold are left out of both");
            AlternativeDefault(Xmp(pdf), Dc + "title").Should().Be(document.Information.Title);
        }

        [TestCase(3500)]
        [TestCase(3501)]
        [TestCase(9000)]
        public void LongMetadataText_WithSurrogatePairs_IsEncodedIntact(int length)
        {
            // long enough to span several chunks of the packet's builder; the emoji may fall on a chunk boundary
            var metadata = Metadata(PdfConformance.PdfA2u);
            metadata.Title = string.Concat(Enumerable.Repeat("Žluťoučký 😀 kůň ", length / 17 + 1))[..length].TrimEnd('\uD83D');

            var pdf = PdfWriterScope.GenerateWithLitoPdf(TextDocument(metadata));
            using var document = PdfDocument.Open(pdf);

            AlternativeDefault(Xmp(pdf), Dc + "title").Should().Be(metadata.Title).And.Be(document.Information.Title);
        }

        [Test]
        public void MetadataStream_IsAnUncompressedXmpPacket()
        {
            var pdf = PdfWriterScope.GenerateWithLitoPdf(TextDocument(Metadata(PdfConformance.PdfA2b)));
            using var document = PdfDocument.Open(pdf);
            var catalog = document.Structure.Catalog.CatalogDictionary;
            var stream = (StreamToken)document.Structure.GetObject(((IndirectReferenceToken)catalog.Data["Metadata"]).Data).Data;

            ((NameToken)stream.StreamDictionary.Data["Type"]).Data.Should().Be("Metadata");
            ((NameToken)stream.StreamDictionary.Data["Subtype"]).Data.Should().Be("XML");
            stream.StreamDictionary.Data.Should().NotContainKey("Filter");

            var packet = Encoding.UTF8.GetString(stream.Data.ToArray());
            packet.Should().StartWith("<?xpacket begin=\"﻿\" id=\"W5M0MpCehiHzreSzNTczkc9d\"?>");
            packet.Should().EndWith("<?xpacket end=\"w\"?>");
            packet.Should().NotContain("bytes=").And.NotContain("encoding=");
        }

        #endregion

        #region Caller-defined XMP properties

        [Test]
        public void CustomXmpProperties_AreWrittenWithTheirExtensionSchema()
        {
            const string ns = "https://example.com/ns/invoice/1.0/";
            var metadata = Metadata(PdfConformance.PdfA3u);
            metadata.XmpProperties.Add(new XmpProperty(ns, "inv", "InvoiceNumber", "FV-2026/0042 <&>")
            {
                Description = "Number of the invoice",
                SchemaDescription = "Invoice data",
            });
            metadata.XmpProperties.Add(new XmpProperty(ns, "inv", "Supplier", "Intelis s.r.o."));

            var xmp = Xmp(PdfWriterScope.GenerateWithLitoPdf(TextDocument(metadata)));
            XNamespace inv = ns;

            Value(xmp, inv + "InvoiceNumber").Should().Be("FV-2026/0042 <&>");
            Value(xmp, inv + "Supplier").Should().Be("Intelis s.r.o.");

            var schema = xmp.Descendants(PdfASchema + "namespaceURI").Single(x => x.Value == ns).Parent!;
            schema.Element(PdfASchema + "prefix")!.Value.Should().Be("inv");
            schema.Element(PdfASchema + "schema")!.Value.Should().Be("Invoice data");

            var properties = schema.Descendants(PdfAProperty + "name").Select(x => x.Parent!).ToList();
            properties.Select(x => x.Element(PdfAProperty + "name")!.Value).Should().Equal("InvoiceNumber", "Supplier");
            properties.Select(x => x.Element(PdfAProperty + "valueType")!.Value).Should().AllBe("Text");
            properties.Select(x => x.Element(PdfAProperty + "category")!.Value).Should().AllBe("external");
            properties.Select(x => x.Element(PdfAProperty + "description")!.Value).Should().Equal("Number of the invoice", "Supplier");
        }

        [TestCase("dc", "https://example.com/ns/", "Name", TestName = "Reserved prefix")]
        [TestCase("xmlThing", "https://example.com/ns/", "Name", TestName = "Prefix starting with xml")]
        [TestCase("ex", "http://purl.org/dc/elements/1.1/", "Name", TestName = "Reserved namespace")]
        [TestCase("ex", "not a uri", "Name", TestName = "Relative namespace")]
        [TestCase("ex", "https://example.com/ns/", "1Name", TestName = "Invalid property name")]
        [TestCase("e:x", "https://example.com/ns/", "Name", TestName = "Prefix with a colon")]
        public void CustomXmpProperty_WithAnInvalidName_IsRefused(string prefix, string ns, string name)
        {
            FluentActions.Invoking(() => new XmpProperty(ns, prefix, name, "value")).Should().Throw<ArgumentException>();
        }

        [Test]
        public void CustomXmpProperties_ThatConflict_FailBeforeTheFirstPage()
        {
            var twoPrefixes = Metadata(PdfConformance.PdfA2b);
            twoPrefixes.XmpProperties.Add(new XmpProperty("https://example.com/a/", "ex", "One", "1"));
            twoPrefixes.XmpProperties.Add(new XmpProperty("https://example.com/a/", "ey", "Two", "2"));

            var samePrefix = Metadata(PdfConformance.PdfA2b);
            samePrefix.XmpProperties.Add(new XmpProperty("https://example.com/a/", "ex", "One", "1"));
            samePrefix.XmpProperties.Add(new XmpProperty("https://example.com/b/", "ex", "Two", "2"));

            var twice = Metadata(PdfConformance.PdfA2b);
            twice.XmpProperties.Add(new XmpProperty("https://example.com/a/", "ex", "One", "1"));
            twice.XmpProperties.Add(new XmpProperty("https://example.com/a/", "ex", "One", "2"));

            foreach (var metadata in new[] { twoPrefixes, samePrefix, twice })
            {
                FluentActions.Invoking(() => PdfWriterScope.GenerateWithLitoPdf(TextDocument(metadata)))
                    .Should().Throw<InvalidOperationException>().WithMessage("*XMP*");
            }
        }

        #endregion

        #region Output intent, language, transparency

        [Test]
        public void OutputIntent_EmbedsTheSrgbProfile()
        {
            var pdf = PdfWriterScope.GenerateWithLitoPdf(TextDocument(Metadata(PdfConformance.PdfA2b)));
            using var document = PdfDocument.Open(pdf);
            var catalog = document.Structure.Catalog.CatalogDictionary;

            var intents = (ArrayToken)catalog.Data["OutputIntents"];
            var intent = (DictionaryToken)intents.Data.Single();
            ((NameToken)intent.Data["S"]).Data.Should().Be("GTS_PDFA1");
            ((StringToken)intent.Data["OutputConditionIdentifier"]).Data.Should().Be("sRGB IEC61966-2.1");

            var profile = (StreamToken)document.Structure.GetObject(((IndirectReferenceToken)intent.Data["DestOutputProfile"]).Data).Data;
            ((NumericToken)profile.StreamDictionary.Data["N"]).Int.Should().Be(3);

            var bytes = Inflate(profile.Data.ToArray());
            bytes.Should().Equal(OutputIntent.SrgbProfile.ToArray());
            Encoding.ASCII.GetString(bytes, 12, 8).Should().Be("mntrRGB ", "a display profile of the RGB colour space");
            bytes[8].Should().Be(2, "an ICC version 2 profile");
        }

        [Test]
        public void WithoutConformance_OnlyTheInfoDictionaryIsWritten()
        {
            var pdf = PdfWriterScope.GenerateWithLitoPdf(TextDocument(Metadata()));
            var raw = Encoding.Latin1.GetString(pdf);

            raw.Should().NotContain("/OutputIntents");
            raw.Should().NotMatchRegex(@"/Metadata \d+ 0 R");

            using var document = PdfDocument.Open(pdf);
            document.Information.Title.Should().Be(Metadata().Title);
        }

        [Test]
        public void WithoutConformance_EmptyMetadataTextIsWrittenNowhere()
        {
            var metadata = Metadata();
            metadata.Title = "   ";
            metadata.Author = "";

            var raw = Encoding.Latin1.GetString(PdfWriterScope.GenerateWithLitoPdf(TextDocument(metadata)));

            raw.Should().NotContain("/Title").And.NotContain("/Author");
        }

        [Test]
        public void WithPdfA_EmptyTitleAndAuthorGiveNoDublinCoreEntries()
        {
            var metadata = Metadata(PdfConformance.PdfA2b);
            metadata.Title = " ";
            metadata.Author = "";

            var xmp = Xmp(PdfWriterScope.GenerateWithLitoPdf(TextDocument(metadata)));

            xmp.Descendants(Dc + "title").Should().BeEmpty();
            xmp.Descendants(Dc + "creator").Should().BeEmpty();
        }

        [Test]
        public void WithoutConformance_CallerXmpPropertiesStillGiveAnXmpPacket_ButNoOutputIntent()
        {
            const string ns = "https://example.com/ns/invoice/1.0/";
            var metadata = Metadata();
            metadata.XmpProperties.Add(new XmpProperty(ns, "inv", "InvoiceNumber", "FV-2026/0042"));

            var pdf = PdfWriterScope.GenerateWithLitoPdf(TextDocument(metadata));

            Value(Xmp(pdf), (XNamespace)ns + "InvoiceNumber").Should().Be("FV-2026/0042");
            Encoding.Latin1.GetString(pdf).Should().NotContain("/OutputIntents");
        }

        [Test]
        public void Language_IsWrittenToTheCatalogAndTheXmp()
        {
            var metadata = Metadata(PdfConformance.PdfA2u);
            metadata.Language = "cs-CZ";

            var pdf = PdfWriterScope.GenerateWithLitoPdf(TextDocument(metadata));

            Encoding.Latin1.GetString(pdf).Should().Contain("/Lang (cs-CZ)");
            Xmp(pdf).Descendants(Dc + "language").Single().Descendants(Rdf + "li").Select(x => x.Value).Should().Equal("cs-CZ");
        }

        [Test]
        public void Language_WithoutIt_NoLangEntry()
        {
            Encoding.Latin1.GetString(PdfWriterScope.GenerateWithLitoPdf(TextDocument(Metadata()))).Should().NotContain("/Lang");
        }

        [TestCase("cs CZ")]
        [TestCase("-cs")]
        [TestCase("čeština")]
        public void Language_ThatIsNotATag_IsRefused(string language)
        {
            FluentActions.Invoking(() => new DocumentMetadata { Language = language }).Should().Throw<ArgumentException>();
        }

        [Test]
        public void PageWithTransparency_HasATransparencyGroupWithAnRgbBlendingSpace()
        {
            var document = Document.Create(d =>
            {
                d.Page(p => p.Content().Height(100).Background("#80FF0000"));
                d.Page(p => p.Content().Height(100).Background(Colors.Red.Medium));
            }).WithMetadata(Metadata(PdfConformance.PdfA2b));

            var raw = Encoding.Latin1.GetString(PdfWriterScope.GenerateWithLitoPdf(document));
            var pages = Regex.Matches(raw, @"<</Type /Page /Parent[^\n]*").Select(x => x.Value).ToList();

            pages.Should().HaveCount(2);
            pages[0].Should().Contain("/Group <</Type /Group /S /Transparency /CS /DeviceRGB>>");
            pages[1].Should().NotContain("/Group");
        }

        [Test]
        public void PageWithAnImageWithAlpha_HasATransparencyGroup()
        {
            using var bitmap = new SKBitmap(new SKImageInfo(4, 4, SKColorType.Rgba8888, SKAlphaType.Unpremul));
            bitmap.Erase(new SKColor(0, 128, 255, 128));
            using var data = SKImage.FromBitmap(bitmap).Encode(SKEncodedImageFormat.Png, 100);
            var png = data.ToArray();

            var document = Document.Create(d => d.Page(p => p.Content().Width(50).Image(png))).WithMetadata(Metadata(PdfConformance.PdfA2b));
            var raw = Encoding.Latin1.GetString(PdfWriterScope.GenerateWithLitoPdf(document));

            raw.Should().Contain("/SMask");
            Regex.Match(raw, @"<</Type /Page /Parent[^\n]*").Value.Should().Contain("/Group <</Type /Group /S /Transparency /CS /DeviceRGB>>");
        }

        [Test]
        public void CmykJpeg_IsDecodedToRgbInPdfA_AndPassedThroughOtherwise()
        {
            var jpeg = PdfImageEncoderTests.CmykJpeg(0, 255, 255, 0, adobe: true);

            Document Create(PdfConformance conformance) =>
                Document.Create(d => d.Page(p => p.Content().Width(50).Image(jpeg))).WithMetadata(Metadata(conformance));

            var plain = Encoding.Latin1.GetString(PdfWriterScope.GenerateWithLitoPdf(Create(PdfConformance.None)));
            var archival = Encoding.Latin1.GetString(PdfWriterScope.GenerateWithLitoPdf(Create(PdfConformance.PdfA2b)));

            plain.Should().Contain("/ColorSpace /DeviceCMYK");
            archival.Should().NotContain("DeviceCMYK");
            archival.Should().Contain("/ColorSpace /DeviceRGB");
        }

        [Test]
        public void FontWithARestrictedLicence_IsRefusedInPdfA()
        {
            const string family = "LitoPDF Restricted Test";
            FontManager.RegisterFontWithCustomName(family, new MemoryStream(RestrictedLato()));

            Document Create(PdfConformance conformance) => Document.Create(d => d.Page(p => p.Content().Text(t => t.Span("Text").FontFamily(family))))
                .WithMetadata(Metadata(conformance));

            FluentActions.Invoking(() => PdfWriterScope.GenerateWithLitoPdf(Create(PdfConformance.PdfA2b)))
                .Should().Throw<Exception>().Where(x => x.ToString().Contains("does not allow embedding"));

            // without PDF/A the writer keeps embedding it, as before
            PdfWriterScope.GenerateWithLitoPdf(Create(PdfConformance.None)).Should().NotBeEmpty();
        }

        /// <summary>Lato Regular with the OS/2 fsType set to 2 (Restricted License embedding).</summary>
        private static byte[] RestrictedLato()
        {
            using var stream = typeof(OutputIntent).Assembly.GetManifestResourceStream("LitoPDF.Resources.DefaultFont.Lato-Regular.ttf")!;
            using var memory = new MemoryStream();
            stream.CopyTo(memory);
            var font = memory.ToArray();

            var patched = 0;
            var tables = System.Buffers.Binary.BinaryPrimitives.ReadUInt16BigEndian(font.AsSpan(4));
            for (var i = 0; i < tables; i++)
            {
                var record = 12 + i * 16;
                var tag = Encoding.ASCII.GetString(font, record, 4);
                var offset = (int)System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(font.AsSpan(record + 8));
                var length = (int)System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(font.AsSpan(record + 12));

                if (tag == "OS/2")
                {
                    System.Buffers.Binary.BinaryPrimitives.WriteUInt16BigEndian(font.AsSpan(offset + 8), 2);
                    patched++;
                }
                else if (tag == "name")
                {
                    // registering a font also registers it under its own family name: rename "Lato" to "Xato", so the
                    // restricted copy never stands in for the default font of other tests
                    var table = font.AsSpan(offset, length);
                    for (var j = 0; j + 3 < table.Length; j++)
                    {
                        if (table[j] == 'L' && table[j + 1] == 'a' && table[j + 2] == 't' && table[j + 3] == 'o')
                            table[j] = (byte)'X';
                        else if (j + 7 < table.Length && table[j] == 0 && table[j + 1] == 'L' && table[j + 2] == 0 && table[j + 3] == 'a' && table[j + 5] == 't' && table[j + 7] == 'o')
                            table[j + 1] = (byte)'X';
                    }
                    patched++;
                }
            }

            if (patched != 2)
                throw new InvalidOperationException("Lato lacks the OS/2 or name table.");

            return font;
        }

        #endregion

        #region Text, determinism, compression

        [Test]
        public void CzechAndPolishText_InPdfA3u_IsExtractedUnchanged()
        {
            const string text = "Příliš žluťoučký kůň úpěl ďábelské ódy. Zażółć gęślą jaźń. ŁÓDŹ, ŻÓŁW.";
            var pdf = PdfWriterScope.GenerateWithLitoPdf(TextDocument(Metadata(PdfConformance.PdfA3u), text));
            PdfWriterScope.Keep("pdfa-3u-text", pdf);

            using var document = PdfDocument.Open(pdf);
            string.Join(" ", document.GetPage(1).GetWords().Select(x => x.Text)).Should().Be(text);
        }

        [Test]
        public void CombiningMarks_MapEveryGlyphAndExtractTheTextOnce()
        {
            // q and x have no precomposed letters with these marks: the marks are glyphs of their own in the base
            // letter's cluster, so they carry no characters and map to an empty string
            const string text = "q́ x̣́ b̈";
            var pdf = PdfWriterScope.GenerateWithLitoPdf(TextDocument(Metadata(PdfConformance.PdfA2u), text));
            PdfWriterScope.Keep("pdfa-2u-combining-marks", pdf);

            using var document = PdfDocument.Open(pdf);
            var page = document.GetPage(1);
            string.Join(" ", page.GetWords().Select(x => x.Text)).Should().Be(text);

            // every glyph code drawn has a ToUnicode entry
            var cmap = Encoding.ASCII.GetString(Inflate(ToUnicodeStream(document)));
            var mapped = Regex.Matches(cmap, @"^<([0-9A-F]{4})> <[0-9A-F]*>$", RegexOptions.Multiline).Select(x => x.Groups[1].Value).ToHashSet();
            var drawn = Regex.Matches(PdfDocumentCanvasTests.RawContent(pdf, 1), @"<([0-9A-F]+)>")
                .SelectMany(x => x.Groups[1].Value.Chunk(4).Select(c => new string(c))).ToHashSet();
            drawn.Should().NotBeEmpty();
            drawn.Except(mapped).Should().BeEmpty();
            cmap.Should().Contain("> <>\n");
        }

        [Test]
        public void SamePdfADocument_GivesIdenticalBytes()
        {
            Document Create()
            {
                var metadata = Metadata(PdfConformance.PdfA3u);
                metadata.Language = "cs-CZ";
                metadata.XmpProperties.Add(new XmpProperty("https://example.com/ns/", "ex", "Code", "A-1"));
                return TextDocument(metadata);
            }

            PdfWriterScope.GenerateWithLitoPdf(Create()).Should().Equal(PdfWriterScope.GenerateWithLitoPdf(Create()));
        }

        [Test]
        public void PdfAFile_HasAValidFileStructure()
        {
            PdfFileChecks.CheckCrossReferenceTable(PdfWriterScope.GenerateWithLitoPdf(TextDocument(Metadata(PdfConformance.PdfA3u))));
        }

        [Test]
        public void CompressionNone_WritesReadableContentStreams()
        {
            var metadata = Metadata();
            metadata.Compression = PdfCompression.None;
            var pdf = PdfWriterScope.GenerateWithLitoPdf(Document.Create(d => d.Page(p => p.Content().Height(100).Background(Colors.Red.Medium))).WithMetadata(metadata));
            var raw = Encoding.Latin1.GetString(pdf);

            raw.Should().NotContain("/FlateDecode");
            raw.Should().Contain(" re f");
            PdfFileChecks.CheckCrossReferenceTable(pdf);
        }

        [Test]
        public void CompressionNone_WritesImageSamplesWithoutAFilter()
        {
            using var bitmap = new SKBitmap(new SKImageInfo(8, 4, SKColorType.Rgba8888, SKAlphaType.Opaque));
            bitmap.Erase(new SKColor(10, 200, 30));
            using var data = SKImage.FromBitmap(bitmap).Encode(SKEncodedImageFormat.Png, 100);
            var png = data.ToArray();

            var metadata = Metadata();
            metadata.Compression = PdfCompression.None;
            var raw = Encoding.Latin1.GetString(PdfWriterScope.GenerateWithLitoPdf(Document.Create(d => d.Page(p => p.Content().Width(50).Image(png))).WithMetadata(metadata)));

            var image = Regex.Match(raw, @"<</Type /XObject /Subtype /Image [^\n]*>>");
            image.Value.Should().NotContain("/Filter").And.Contain("/Length 96", "8 × 4 RGB samples");
        }

        [Test]
        public void CompressionLevels_ChangeTheSizeButNotTheContent()
        {
            byte[] Generate(PdfCompression compression)
            {
                var metadata = Metadata();
                metadata.Compression = compression;
                return PdfWriterScope.GenerateWithLitoPdf(TextDocument(metadata, string.Join(" ", Enumerable.Repeat("Příliš žluťoučký kůň úpěl ďábelské ódy.", 40))));
            }

            var none = Generate(PdfCompression.None);
            var fastest = Generate(PdfCompression.Fastest);
            var optimal = Generate(PdfCompression.Optimal);
            var smallest = Generate(PdfCompression.SmallestSize);

            none.Length.Should().BeGreaterThan(fastest.Length);
            fastest.Length.Should().BeGreaterThanOrEqualTo(smallest.Length);
            optimal.Should().NotEqual(none);

            foreach (var pdf in new[] { none, fastest, optimal, smallest })
            {
                using var document = PdfDocument.Open(pdf);
                document.GetPage(1).Text.Should().StartWith("Příliš žluťoučký kůň");
            }
        }

        [Test]
        public void DefaultCompression_IsOptimal()
        {
            new DocumentMetadata().Compression.Should().Be(PdfCompression.Optimal);
        }

        #endregion

        #region PdfA flag and the SkiaSharp writer

        [Test]
        public void PdfAFlag_MeansPdfA2b()
        {
            var metadata = Metadata();
            metadata.PdfA = true;

            var xmp = Xmp(PdfWriterScope.GenerateWithLitoPdf(TextDocument(metadata)));

            Value(xmp, PdfAId + "part").Should().Be("2");
            Value(xmp, PdfAId + "conformance").Should().Be("B");
        }

        [Test]
        public void Conformance_WinsOverThePdfAFlag()
        {
            var metadata = Metadata(PdfConformance.PdfA3u);
            metadata.PdfA = true;

            var xmp = Xmp(PdfWriterScope.GenerateWithLitoPdf(TextDocument(metadata)));

            Value(xmp, PdfAId + "part").Should().Be("3");
            Value(xmp, PdfAId + "conformance").Should().Be("U");
        }

        [Test]
        public void SkiaWriter_PdfAFlag_StillWritesSkiasPdfAMetadata()
        {
            var metadata = Metadata();
            metadata.PdfA = true;

            using var _ = PdfWriterScope.Use(PdfWriter.Skia);
            var raw = Encoding.Latin1.GetString(TextDocument(metadata).GeneratePdf());

            raw.Should().StartWith("%PDF-1.4");
            raw.Should().Contain("pdfaid:part");
        }

        [Test]
        public void SkiaWriter_WithoutPdfA_WritesNoPdfAMetadata()
        {
            using var _ = PdfWriterScope.Use(PdfWriter.Skia);
            var raw = Encoding.Latin1.GetString(TextDocument(Metadata()).GeneratePdf());

            raw.Should().StartWith("%PDF-1.4");
            raw.Should().NotContain("pdfaid:part");
        }

        [TestCase(PdfConformance.PdfA2u)]
        [TestCase(PdfConformance.PdfA3b)]
        [TestCase(PdfConformance.PdfA3u)]
        public void SkiaWriter_OtherLevelsThanPdfA2b_AreRefused(PdfConformance conformance)
        {
            using var _ = PdfWriterScope.Use(PdfWriter.Skia);

            FluentActions.Invoking(() => TextDocument(Metadata(conformance)).GeneratePdf())
                .Should().Throw<NotSupportedException>().WithMessage("*PDF/A-2b*");
        }

        #endregion

        #region Helpers

        private static XDocument Xmp(byte[] pdf)
        {
            // the packet is UTF-8 (XMP Part 1, 7.3.2); read the stream bytes, not PdfPig's Latin-1 text of them
            using var document = PdfDocument.Open(pdf);
            var catalog = document.Structure.Catalog.CatalogDictionary;
            catalog.Data.Should().ContainKey("Metadata");
            var stream = (StreamToken)document.Structure.GetObject(((IndirectReferenceToken)catalog.Data["Metadata"]).Data).Data;
            return XDocument.Parse(Encoding.UTF8.GetString(stream.Data.ToArray()).TrimStart('﻿'));
        }

        private static string Value(XDocument xmp, XName name) => xmp.Descendants(name).Single().Value;

        private static string AlternativeDefault(XDocument xmp, XName name) =>
            xmp.Descendants(name).Single().Descendants(Rdf + "li")
                .Single(x => (string?)x.Attribute(XNamespace.Xml + "lang") == "x-default").Value;

        private static byte[] Inflate(byte[] data)
        {
            using var zlib = new ZLibStream(new MemoryStream(data), CompressionMode.Decompress);
            using var output = new MemoryStream();
            zlib.CopyTo(output);
            return output.ToArray();
        }

        private static byte[] ToUnicodeStream(PdfDocument document)
        {
            var page = document.GetPage(1);
            var resources = (DictionaryToken)page.Dictionary.Data["Resources"];
            var fonts = (DictionaryToken)resources.Data["Font"];
            var font = (DictionaryToken)document.Structure.GetObject(((IndirectReferenceToken)fonts.Data.Values.Single()).Data).Data;
            var toUnicode = (StreamToken)document.Structure.GetObject(((IndirectReferenceToken)font.Data["ToUnicode"]).Data).Data;
            return toUnicode.Data.ToArray();
        }

        #endregion
    }
}
