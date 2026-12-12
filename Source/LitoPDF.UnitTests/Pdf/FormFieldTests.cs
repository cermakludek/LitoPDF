#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using AwesomeAssertions;
using LitoPDF.Drawing;
using LitoPDF.Fluent;
using LitoPDF.Helpers;
using LitoPDF.Infrastructure;
using LitoPDF.Pdf.Forms;
using NUnit.Framework;
using SkiaSharp;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Annotations;
using UglyToad.PdfPig.Tokens;
using static LitoPDF.UnitTests.Pdf.ReferenceAcceptanceForm;

namespace LitoPDF.UnitTests.Pdf
{
    /// <summary>
    /// Native AcroForm fields of LitoPDF's own writer: field and widget dictionaries read back with PdfPig, the
    /// same names, types, flags and values the former form writer of the host application produced, appearance streams, check box and radio states,
    /// the form font, Czech default values, and the compatibility with the host application's reader of the signed protocol
    /// (<see cref="ReferenceAcceptanceForm"/>). The external validation (veraPDF, qpdf, pdfcpu) runs over the golden
    /// acceptance protocol and over the PDFs these tests keep (<c>litopdf-writer/forms-*.pdf</c>).
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public class FormFieldTests
    {
        private const int DoNotScroll = 1 << 23;
        private const int Multiline = 1 << 12;
        private const int Radio = 1 << 15;
        private const int ReadOnly = 1;

        private static readonly DateTime Date = new(2026, 12, 10, 12, 0, 0, DateTimeKind.Utc);
        private static readonly NameToken Ff = NameToken.Create("Ff");
        private static readonly NameToken Tu = NameToken.Create("TU");
        private static readonly NameToken Dv = NameToken.Create("DV");
        private static readonly NameToken MaxLen = NameToken.Create("MaxLen");
        private static readonly NameToken Mk = NameToken.Create("MK");

        private static DocumentMetadata Metadata(PdfConformance conformance = PdfConformance.None, PdfCompression compression = PdfCompression.Optimal) => new()
        {
            Title = "Formulář",
            CreationDate = Date,
            ModifiedDate = Date,
            PdfConformance = conformance,
            Compression = compression
        };

        private static byte[] Protocol(PdfConformance conformance = PdfConformance.None, PdfCompression compression = PdfCompression.Optimal) =>
            PdfWriterScope.GenerateWithLitoPdf(ReferenceAcceptanceForm.Protocol(Metadata(conformance, compression)));

        private static IDocument Create(Action<ColumnDescriptor> content, DocumentMetadata? metadata = null) =>
            Document.Create(document => document.Page(page =>
            {
                page.Size(PageSizes.A4);
                page.Margin(40);
                page.Content().Column(content);
            })).WithMetadata(metadata ?? Metadata(compression: PdfCompression.None));

        /// <summary>The terminal fields of the AcroForm by name (a radio group is its parent field).</summary>
        private static Dictionary<string, DictionaryToken> FieldDictionaries(PdfDocument document)
        {
            document.TryGetForm(out var form).Should().BeTrue("the document has an AcroForm");
            return form!.Fields.ToDictionary(f => f.Information.PartialName!, f => f.Dictionary);
        }

        private static T Get<T>(PdfDocument document, DictionaryToken dictionary, NameToken key) where T : class, IToken =>
            dictionary.Get<T>(key, document.Structure.TokenScanner);

        private static int? Flags(PdfDocument document, DictionaryToken field) =>
            field.TryGet(Ff, document.Structure.TokenScanner, out NumericToken? flags) ? flags!.Int : null;

        private static byte[] StreamData(PdfDocument document, IToken token)
        {
            var stream = (StreamToken)(token is IndirectReferenceToken reference ? document.Structure.GetObject(reference.Data).Data : token);
            var data = stream.Data.ToArray();

            if (stream.StreamDictionary.Data.TryGetValue(NameToken.Filter.Data, out var filter) && filter is NameToken { Data: "FlateDecode" })
            {
                using var zlib = new ZLibStream(new MemoryStream(data), CompressionMode.Decompress);
                using var output = new MemoryStream();
                zlib.CopyTo(output);
                return output.ToArray();
            }

            return data;
        }

        #region Field dictionaries

        [Test]
        public void Fields_HaveTheNamesTypesFlagsAndValuesOfTheFormerFormWriter()
        {
            var pdf = Protocol();
            PdfWriterScope.Keep("forms-reference-protocol", pdf);
            PdfFileChecks.CheckCrossReferenceTable(pdf);

            using var document = PdfDocument.Open(pdf);
            var fields = FieldDictionaries(document);

            fields.Keys.Should().Equal(
                Fields.Reservations, Fields.ReservationsText, Fields.CustomerDate, Fields.CustomerSignature,
                Fields.SupplierDate, Fields.SupplierSignature);

            Get<NameToken>(document, fields[Fields.Reservations], NameToken.Ft).Data.Should().Be("Btn");
            Flags(document, fields[Fields.Reservations]).Should().Be(Radio);
            Get<NameToken>(document, fields[Fields.Reservations], NameToken.V).Data.Should().Be("Off");

            Get<NameToken>(document, fields[Fields.ReservationsText], NameToken.Ft).Data.Should().Be("Tx");
            Flags(document, fields[Fields.ReservationsText]).Should().Be(Multiline);
            Get<StringToken>(document, fields[Fields.ReservationsText], NameToken.V).Data.Should().BeEmpty();

            foreach (var date in new[] { Fields.CustomerDate, Fields.SupplierDate })
            {
                Get<NameToken>(document, fields[date], NameToken.Ft).Data.Should().Be("Tx");
                Flags(document, fields[date]).Should().Be(DoNotScroll, "a single-line field does not scroll, as in the host application");
                Get<StringToken>(document, fields[date], NameToken.Da).Data.Should().Be("/Lato 10 Tf 0 g");
            }

            foreach (var signature in new[] { Fields.CustomerSignature, Fields.SupplierSignature })
            {
                Get<NameToken>(document, fields[signature], NameToken.Ft).Data.Should().Be("Sig");
                fields[signature].ContainsKey(NameToken.V).Should().BeFalse("an unsigned signature field has no value");
                Flags(document, fields[signature]).Should().BeNull();
            }

            foreach (var (name, tooltip) in ReferenceAcceptanceForm.Tooltips)
            {
                var token = fields[name].Data[Tu.Data];
                (token as StringToken)?.Data.Should().Be(tooltip, name);
                (token as HexToken)?.Data.Should().Be(tooltip, name);
            }
        }

        [Test]
        public void RadioGroup_IsOneParentWithTwoOptionsOffAtFirst()
        {
            using var document = PdfDocument.Open(Protocol());
            var widgets = document.GetPage(1).GetAnnotations().Where(a => a.Type == AnnotationType.Widget).ToList();
            var options = widgets.Where(w => w.AnnotationDictionary.TryGet(NameToken.Parent, out _)).ToList();

            options.Should().HaveCount(2);
            options.Should().AllSatisfy(o => Get<NameToken>(document, o.AnnotationDictionary, NameToken.As).Data.Should().Be("Off"));
            options.Select(o => Get<DictionaryToken>(document, Get<DictionaryToken>(document, o.AnnotationDictionary, NameToken.Ap), NameToken.N)
                    .Data.Keys.Single(k => k != "Off"))
                .Should().BeEquivalentTo(Fields.AcceptedWithout, Fields.AcceptedWith);
            options.Should().AllSatisfy(o => Get<StringToken>(document, Get<DictionaryToken>(document, o.AnnotationDictionary, Mk), NameToken.Ca)
                .Data.Should().Be("4", "the check style, like the host application's check mark"));

            // both options are 10 × 10 pt boxes in one row
            options.Should().AllSatisfy(o =>
            {
                o.Rectangle.Width.Should().BeApproximately(10, 0.01);
                o.Rectangle.Height.Should().BeApproximately(10, 0.01);
            });
            options[0].Rectangle.Bottom.Should().BeApproximately(options[1].Rectangle.Bottom, 0.01);
        }

        [Test]
        public void Widgets_ArePrintable_HaveOnlyANormalAppearance_AndNameTheirPage()
        {
            var pdf = Protocol(compression: PdfCompression.None);
            using var document = PdfDocument.Open(pdf);
            var page = document.GetPage(1);
            var annotations = page.GetAnnotations().ToList();

            annotations.Should().HaveCount(7).And.OnlyContain(a => a.Type == AnnotationType.Widget, "no link is left behind");

            foreach (var annotation in annotations)
            {
                var dictionary = annotation.AnnotationDictionary;
                Get<NumericToken>(document, dictionary, NameToken.F).Int.Should().Be(4, "every widget is printed");
                ((IndirectReferenceToken)dictionary.Data["P"]).Data.ObjectNumber.Should().Be(PageObjectNumber(document));

                var appearance = Get<DictionaryToken>(document, dictionary, NameToken.Ap);
                appearance.Data.Keys.Should().Equal(["N"], "PDF/A allows only the normal appearance");

                var isButton = dictionary.TryGet(NameToken.Parent, out _);
                var normal = appearance.Data["N"];
                if (isButton)
                    Get<DictionaryToken>(document, appearance, NameToken.N).Data.Should().HaveCount(2);
                else
                    document.Structure.GetObject(((IndirectReferenceToken)normal).Data).Data.Should().BeOfType<StreamToken>();
            }

            var raw = Encoding.Latin1.GetString(pdf);
            raw.Should().NotContain("/NeedAppearances").And.NotContain("/JavaScript").And.NotContain("/AA");
            raw.Should().Contain("/Tx BMC\nEMC\n", "an empty text field has an empty variable-text appearance");
        }

        private static long PageObjectNumber(PdfDocument document)
        {
            var kids = (ArrayToken)Get<DictionaryToken>(document, document.Structure.Catalog.CatalogDictionary, NameToken.Pages).Data["Kids"];
            return ((IndirectReferenceToken)kids.Data[0]).Data.ObjectNumber;
        }

        [Test]
        public void TheFieldCoversTheSpaceOfItsElement()
        {
            var pdf = PdfWriterScope.GenerateWithLitoPdf(Create(column =>
            {
                column.Item().Height(30).TextField("first");
                column.Item().PaddingLeft(100).Width(50).Height(20).CheckBox("second");
            }));

            using var document = PdfDocument.Open(pdf);
            var widgets = document.GetPage(1).GetAnnotations().ToList();

            var first = widgets[0].Rectangle;
            first.Left.Should().BeApproximately(40, 0.01);
            first.Bottom.Should().BeApproximately(PageSizes.A4.Height - 40 - 30, 0.01);
            first.Right.Should().BeApproximately(PageSizes.A4.Width - 40, 0.01);
            first.Top.Should().BeApproximately(PageSizes.A4.Height - 40, 0.01);

            var second = widgets[1].Rectangle;
            second.Left.Should().BeApproximately(140, 0.01);
            second.Width.Should().BeApproximately(50, 0.01);
            second.Height.Should().BeApproximately(20, 0.01);
            second.Top.Should().BeApproximately(PageSizes.A4.Height - 40 - 30, 0.01);
        }

        [Test]
        public void CheckBox_HasAnOnAndAnOffState_AndItsValue()
        {
            var pdf = PdfWriterScope.GenerateWithLitoPdf(Create(column =>
            {
                column.Item().Width(12).Height(12).Border(1).CheckBox("agreed", isChecked: true, tooltip: "Souhlasím");
                column.Item().Width(12).Height(12).Border(1).CheckBox("newsletter");
            }));

            using var document = PdfDocument.Open(pdf);
            var fields = FieldDictionaries(document);

            foreach (var (name, state) in new[] { ("agreed", "Yes"), ("newsletter", "Off") })
            {
                var field = fields[name];
                Get<NameToken>(document, field, NameToken.Ft).Data.Should().Be("Btn");
                Flags(document, field).Should().BeNull("a check box has no radio or push-button flag");
                Get<NameToken>(document, field, NameToken.V).Data.Should().Be(state);
                Get<NameToken>(document, field, NameToken.As).Data.Should().Be(state);
                Get<DictionaryToken>(document, Get<DictionaryToken>(document, field, NameToken.Ap), NameToken.N).Data.Keys
                    .Should().BeEquivalentTo("Yes", "Off");
            }

            document.TryGetForm(out var form);
            form!.Fields.Single(f => f.Information.PartialName == "agreed").Should().BeOfType<UglyToad.PdfPig.AcroForms.Fields.AcroCheckboxField>()
                .Which.IsChecked.Should().BeTrue();

            // the on state is a stroked check mark, the off state is empty
            var states = Get<DictionaryToken>(document, Get<DictionaryToken>(document, fields["agreed"], NameToken.Ap), NameToken.N);
            Encoding.ASCII.GetString(StreamData(document, states.Data["Yes"])).Should().MatchRegex(@"^q 0 0 0 RG [\d.]+ w 1 J 1 j .* m .* l .* l S Q\n$");
            StreamData(document, states.Data["Off"]).Should().BeEmpty();
        }

        [Test]
        public void RadioButton_Selected_IsTheValueOfTheGroupAndItsOnState()
        {
            var pdf = PdfWriterScope.GenerateWithLitoPdf(Create(column =>
            {
                column.Item().Width(10).Height(10).RadioButton("size", "small");
                column.Item().Width(10).Height(10).RadioButton("size", "large", selected: true);
                column.Item().Width(10).Height(10).RadioButton("size", "medium");
            }));

            using var document = PdfDocument.Open(pdf);
            var group = FieldDictionaries(document)["size"];
            Get<NameToken>(document, group, NameToken.V).Data.Should().Be("large");
            Get<ArrayToken>(document, group, NameToken.Kids).Data.Should().HaveCount(3);

            var states = document.GetPage(1).GetAnnotations()
                .Select(a => Get<NameToken>(document, a.AnnotationDictionary, NameToken.As).Data)
                .ToList();
            states.Should().Equal("Off", "large", "Off");
        }

        [Test]
        public void TextField_Options_AreItsFlagsMaxLengthAndDefaultAppearance()
        {
            var pdf = PdfWriterScope.GenerateWithLitoPdf(Create(column =>
            {
                column.Item().Height(20).TextField("code", new TextFieldOptions { ReadOnly = true, MaxLength = 8, FontSize = 12.5f, DefaultValue = "ACP-0042" });
            }));

            using var document = PdfDocument.Open(pdf);
            var field = FieldDictionaries(document)["code"];

            Flags(document, field).Should().Be(DoNotScroll | ReadOnly);
            Get<NumericToken>(document, field, MaxLen).Int.Should().Be(8);
            Get<StringToken>(document, field, NameToken.Da).Data.Should().Be("/Lato 12.5 Tf 0 g");
            Get<StringToken>(document, field, NameToken.V).Data.Should().Be("ACP-0042");
            Get<StringToken>(document, field, Dv).Data.Should().Be("ACP-0042", "a form reset restores the default value");

            document.TryGetForm(out var form);
            form!.Fields.Single().Should().BeOfType<UglyToad.PdfPig.AcroForms.Fields.AcroTextField>().Which.Value.Should().Be("ACP-0042");
        }

        [Test]
        public void SameName_DrawnOnTwoPages_IsOneFieldWithTwoWidgets()
        {
            var pdf = PdfWriterScope.GenerateWithLitoPdf(Document.Create(document => document.Page(page =>
            {
                page.Size(PageSizes.A5);
                page.Margin(30);
                page.Header().Height(20).TextField("reference", new TextFieldOptions { Tooltip = "Číslo jednací" });
                page.Content().Column(column =>
                {
                    column.Item().Text("První strana");
                    column.Item().PageBreak();
                    column.Item().Text("Druhá strana");
                });
            })).WithMetadata(Metadata()));

            using var document = PdfDocument.Open(pdf);
            var field = FieldDictionaries(document)["reference"];
            var kids = Get<ArrayToken>(document, field, NameToken.Kids).Data.Cast<IndirectReferenceToken>().ToList();
            kids.Should().HaveCount(2);
            Get<NameToken>(document, field, NameToken.Ft).Data.Should().Be("Tx");

            document.GetPage(1).GetAnnotations().Should().ContainSingle();
            document.GetPage(2).GetAnnotations().Should().ContainSingle();
            kids.Select(k => ((IndirectReferenceToken)((DictionaryToken)document.Structure.GetObject(k.Data).Data).Data["P"]).Data.ObjectNumber)
                .Distinct().Should().HaveCount(2, "each widget names its own page");
        }

        [Test]
        public void NoFormFields_NoAcroForm()
        {
            var pdf = PdfWriterScope.GenerateWithLitoPdf(Create(column => column.Item().Text("Bez formuláře")));

            Encoding.Latin1.GetString(pdf).Should().NotContain("/AcroForm").And.NotContain("/Widget");
        }

        #endregion

        #region Appearances and the form font

        [Test]
        public void TextField_CzechDefaultValue_IsDrawnWithTheEmbeddedFormFont()
        {
            const string value = "Příliš žluťoučký kůň úpěl ďábelské ódy – Zażółć gęślą jaźń";

            var pdf = PdfWriterScope.GenerateWithLitoPdf(Create(column =>
            {
                column.Item().Height(24).TextField("note", new TextFieldOptions { DefaultValue = value, FontSize = 12 });
            }));
            PdfWriterScope.Keep("forms-czech-default-value", pdf);

            using var document = PdfDocument.Open(pdf);
            var field = FieldDictionaries(document)["note"];
            ((HexToken)field.Data["V"]).Data.Should().Be(value);

            var normal = Get<DictionaryToken>(document, field, NameToken.Ap).Data["N"];
            var content = Encoding.Latin1.GetString(StreamData(document, normal));
            content.Should().StartWith("/Tx BMC\nq\n").And.Contain("/Lato 12 Tf\n0 0 0 rg\n").And.EndWith("ET\nQ\nEMC\n");

            using var font = new SKFont(FormFont.Typeface);
            var expectedGlyphs = string.Concat(value.Select(c => font.GetGlyph(c).ToString("X4")));
            content.Should().Contain("<" + expectedGlyphs + ">Tj", "every character is one glyph of the form font, no glyph is missing");

            // the appearance names the form font, an embedded Type0 font with a ToUnicode map
            var stream = (StreamToken)document.Structure.GetObject(((IndirectReferenceToken)normal).Data).Data;
            var resources = Get<DictionaryToken>(document, stream.StreamDictionary, NameToken.Resources);
            var formFont = Get<DictionaryToken>(document, Get<DictionaryToken>(document, resources, NameToken.Font), NameToken.Create("Lato"));
            Get<NameToken>(document, formFont, NameToken.Subtype).Data.Should().Be("Type0");
            Get<NameToken>(document, formFont, NameToken.BaseFont).Data.Should().MatchRegex("^[A-Z]{6}\\+Lato-Regular$");
            var descendant = Get<DictionaryToken>(document, Get<ArrayToken>(document, formFont, NameToken.DescendantFonts).Data[0] is IndirectReferenceToken d
                ? (DictionaryToken)document.Structure.GetObject(d.Data).Data
                : throw new InvalidOperationException(), NameToken.FontDescriptor);
            descendant.ContainsKey(NameToken.FontFile2).Should().BeTrue("the form font is embedded");

            var toUnicode = Encoding.ASCII.GetString(StreamData(document, formFont.Data["ToUnicode"]));
            toUnicode.Should().Contain($"<{font.GetGlyph('ř'):X4}> <0159>").And.Contain($"<{font.GetGlyph('ź'):X4}> <017A>");
        }

        [Test]
        public void TextField_MultilineDefaultValue_IsBrokenIntoLinesFromTheTop()
        {
            var pdf = PdfWriterScope.GenerateWithLitoPdf(Create(column =>
            {
                column.Item().Width(150).Height(80).TextField("remarks", new TextFieldOptions
                {
                    Multiline = true,
                    DefaultValue = "Chybí školení správců a dokumentace k nasazení.\nDruhý odstavec."
                });
            }));

            using var document = PdfDocument.Open(pdf);
            var field = FieldDictionaries(document)["remarks"];
            var content = Encoding.Latin1.GetString(StreamData(document, Get<DictionaryToken>(document, field, NameToken.Ap).Data["N"]));

            Regex.Matches(content, ">Tj\n").Count.Should().BeGreaterThan(2, "the first paragraph is wider than the field and wraps");
            content.Should().Contain("2 ").And.Contain(" Td\n");
            var firstBaseline = double.Parse(Regex.Match(content, @"\n2 ([\d.]+) Td\n").Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
            firstBaseline.Should().BeInRange(80 - 2 - 12, 80 - 2 - 8, "the first line starts at the top of the field");
        }

        [Test]
        public void FormFont_HoldsTheLatinCharsetForTypedValues()
        {
            FormFont.CharsetGlyphs.Count.Should().BeGreaterThan(300);

            using var font = new SKFont(FormFont.Typeface);
            foreach (var c in "ěščřžýáíéúůďťňĚŠČŘŽÝÁÍÉÚŮĎŤŇ ąćęłńóśźżĄĆĘŁŃÓŚŹŻ äöüßÄÖÜ ľĺŕôĽĹŔÔ őűŐŰ €–„“")
                FormFont.CharsetGlyphs.Select(x => x.Glyph).Should().Contain(font.GetGlyph(c), $"'{c}' is in the form font");

            var pdf = PdfWriterScope.GenerateWithLitoPdf(Create(column => column.Item().Height(20).TextField("empty")));
            using var document = PdfDocument.Open(pdf);
            var form = Get<DictionaryToken>(document, document.Structure.Catalog.CatalogDictionary, NameToken.AcroForm);
            Get<StringToken>(document, form, NameToken.Da).Data.Should().Be("/Lato 10 Tf 0 g");
            var formFont = Get<DictionaryToken>(document, Get<DictionaryToken>(document, Get<DictionaryToken>(document, form, NameToken.Dr), NameToken.Font), NameToken.Create("Lato"));
            var descendant = (DictionaryToken)document.Structure.GetObject(((IndirectReferenceToken)Get<ArrayToken>(document, formFont, NameToken.DescendantFonts).Data[0]).Data).Data;
            var widths = Get<ArrayToken>(document, descendant, NameToken.W).Data.OfType<ArrayToken>().Sum(x => x.Length);
            widths.Should().Be(FormFont.CharsetGlyphs.Count, "every glyph of the charset is in the font, so it can be typed");

            TestContext.Out.WriteLine($"A document with one empty text field: {pdf.Length} bytes; the charset has {FormFont.CharsetGlyphs.Count} glyphs.");
        }

        [Test]
        public void FormFont_ProgramMadeOncePerProcess_IsTheCharsetSubset()
        {
            using var document = PdfDocument.Open(Protocol());
            var form = Get<DictionaryToken>(document, document.Structure.Catalog.CatalogDictionary, NameToken.AcroForm);
            var formFont = Get<DictionaryToken>(document, Get<DictionaryToken>(document, Get<DictionaryToken>(document, form, NameToken.Dr), NameToken.Font), NameToken.Create("Lato"));
            var descendant = (DictionaryToken)document.Structure.GetObject(((IndirectReferenceToken)Get<ArrayToken>(document, formFont, NameToken.DescendantFonts).Data[0]).Data).Data;
            var descriptor = Get<DictionaryToken>(document, descendant, NameToken.FontDescriptor);
            var program = (StreamToken)document.Structure.GetObject(((IndirectReferenceToken)descriptor.Data["FontFile2"]).Data).Data;

            StreamData(document, descriptor.Data["FontFile2"]).Should().Equal(FormFont.CharsetSubset.Program);
            program.StreamDictionary.Get<NumericToken>(NameToken.Create("Length1"), document.Structure.TokenScanner).Int.Should().Be(FormFont.CharsetSubset.Program.Length);
            program.Data.ToArray().Should().Equal(FormFont.CharsetFlateProgram(PdfCompression.Optimal));
        }

        [Test]
        public void TextField_ValueOutsideTheCharset_AddsItsGlyphsToTheFormFont()
        {
            var pdf = PdfWriterScope.GenerateWithLitoPdf(Create(column =>
                column.Item().Height(20).TextField("greek", new TextFieldOptions { DefaultValue = "Ωμέγα и Ж" })));

            using var document = PdfDocument.Open(pdf);
            var form = Get<DictionaryToken>(document, document.Structure.Catalog.CatalogDictionary, NameToken.AcroForm);
            var formFont = Get<DictionaryToken>(document, Get<DictionaryToken>(document, Get<DictionaryToken>(document, form, NameToken.Dr), NameToken.Font), NameToken.Create("Lato"));
            var descendant = (DictionaryToken)document.Structure.GetObject(((IndirectReferenceToken)Get<ArrayToken>(document, formFont, NameToken.DescendantFonts).Data[0]).Data).Data;
            var widths = Get<ArrayToken>(document, descendant, NameToken.W).Data.OfType<ArrayToken>().Sum(x => x.Length);

            widths.Should().Be(FormFont.CharsetGlyphs.Count + "Ωμέγαи Ж".Distinct().Count(c => c > 0x17F), "the Greek and Cyrillic letters join the charset");
        }

        [Test]
        public void TextField_ValueWithoutAGlyphInTheFormFont_Fails()
        {
            var act = () => PdfWriterScope.GenerateWithLitoPdf(Create(column =>
                column.Item().Height(20).TextField("emoji", new TextFieldOptions { DefaultValue = "\U0001F600" })));

            act.Should().Throw<Exception>().Where(e => AllMessages(e).Contains("U+1F600"));
        }

        private static string AllMessages(Exception exception) =>
            exception.InnerException == null ? exception.Message : exception.Message + " | " + AllMessages(exception.InnerException);

        #endregion

        #region Validation

        [Test]
        public void Names_AndValues_AreValidated()
        {
            var container = new LitoPDF.Elements.Container();

            ((Action)(() => container.TextField(""))).Should().Throw<ArgumentException>();
            ((Action)(() => container.TextField("a.b"))).Should().Throw<ArgumentException>().WithMessage("*period*");
            ((Action)(() => container.CheckBox("tab\there"))).Should().Throw<ArgumentException>();
            ((Action)(() => container.RadioButton("group", "Off"))).Should().Throw<ArgumentException>();
            ((Action)(() => container.RadioButton("group", ""))).Should().Throw<ArgumentException>();
            ((Action)(() => container.TextField("x", new TextFieldOptions { DefaultValue = "a\nb" }))).Should().Throw<ArgumentException>();
            ((Action)(() => container.TextField("x", new TextFieldOptions { MaxLength = 0 }))).Should().Throw<ArgumentException>();
            ((Action)(() => container.TextField("x", new TextFieldOptions { MaxLength = 2, DefaultValue = "abc" }))).Should().Throw<ArgumentException>();
            ((Action)(() => container.TextField("x", new TextFieldOptions { FontSize = 0 }))).Should().Throw<ArgumentOutOfRangeException>();
        }

        [Test]
        public void SameName_OfDifferentKinds_Fails()
        {
            var act = () => PdfWriterScope.GenerateWithLitoPdf(Create(column =>
            {
                column.Item().Height(20).TextField("x");
                column.Item().Height(20).CheckBox("x");
            }));

            act.Should().Throw<Exception>().Where(e => AllMessages(e).Contains("same kind"));
        }

        [Test]
        public void RadioGroup_WithTwoSelectedButtons_Fails()
        {
            var act = () => PdfWriterScope.GenerateWithLitoPdf(Create(column =>
            {
                column.Item().Height(10).RadioButton("g", "a", selected: true);
                column.Item().Height(10).RadioButton("g", "b", selected: true);
            }));

            act.Should().Throw<Exception>().Where(e => AllMessages(e).Contains("at most one"));
        }

        #endregion

        #region The host application's reader of the signed protocol

        [Test]
        public void Reader_UnfilledForm_ReadsNothing()
        {
            Reader.Read(Protocol()).Should().Be(Values.Empty);
        }

        [Test]
        public void Reader_FilledForm_ReadsTheStatementTheTextAndTheTypedDate()
        {
            var filled = Filler.Fill(Protocol(), new Dictionary<string, string>
            {
                [Fields.Reservations] = "/" + Fields.AcceptedWith,
                [Fields.ReservationsText] = Filler.Text("  Chybí školení správců.  "),
                [Fields.CustomerDate] = Filler.Text("5. 11. 2026"),
            });
            PdfWriterScope.Keep("forms-reference-protocol-filled", filled);

            Reader.Read(filled).Should().Be(new Values(true, "Chybí školení správců.", new DateTime(2026, 11, 5)));
        }

        [Test]
        public void Reader_WithoutReservations_IsFalse()
        {
            var filled = Filler.Fill(Protocol(), new Dictionary<string, string>
            {
                [Fields.Reservations] = "/" + Fields.AcceptedWithout,
            });

            Reader.Read(filled).HasReservations.Should().BeFalse();
        }

        [Test]
        public void Reader_ReservationsTypedWithoutTickingAnOption_AreReservations()
        {
            var filled = Filler.Fill(Protocol(), new Dictionary<string, string>
            {
                [Fields.ReservationsText] = Filler.Text("Jen text."),
            });

            Reader.Read(filled).Should().Be(new Values(true, "Jen text.", null));
        }

        [Test]
        public void Reader_TheElectronicSignatureDate_WinsOverTheTypedDate()
        {
            var filled = Filler.Fill(Protocol(), new Dictionary<string, string>
            {
                [Fields.CustomerDate] = Filler.Text("1. 11. 2026"),
            }, signatureTime: "D:20261106233000+01'00'");

            Reader.Read(filled).SignedOn.Should().Be(new DateTime(2026, 11, 6));
        }

        [Test]
        public void Reader_ReadsAPdfA3uProtocolToo()
        {
            var filled = Filler.Fill(Protocol(PdfConformance.PdfA3u), new Dictionary<string, string>
            {
                [Fields.Reservations] = "/" + Fields.AcceptedWithout,
                [Fields.SupplierDate] = Filler.Text("6.11.2026"),
                [Fields.CustomerDate] = Filler.Text("2026-11-05"),
            });

            Reader.Read(filled).Should().Be(new Values(false, null, new DateTime(2026, 11, 5)));
        }

        #endregion

        #region Tagged PDF

        private static DocumentMetadata TaggedMetadata(PdfConformance conformance = PdfConformance.None) => new()
        {
            Title = "Akceptační protokol",
            Language = "cs-CZ",
            CreationDate = Date,
            ModifiedDate = Date,
            Accessibility = PdfAccessibility.PdfUA1,
            PdfConformance = conformance,
            Compression = PdfCompression.None
        };

        [Test]
        public void Tagged_EveryWidgetIsAFormElementWithAnObjectReferenceAndStructParent()
        {
            var bytes = PdfWriterScope.GenerateWithLitoPdf(ReferenceAcceptanceForm.Protocol(TaggedMetadata(PdfConformance.PdfA3a)));
            PdfWriterScope.Keep("forms-tagged-pdfa-3a-ua1", bytes);
            var pdf = new TaggedPdfReader(bytes);
            pdf.CheckCrossReferenceStream();

            var parentTree = pdf.ParentTree();
            var forms = pdf.All("Form").ToList();
            forms.Should().HaveCount(7, "two radio buttons, the reservations, two dates and two signatures");

            foreach (var form in forms)
            {
                form.Kids.Should().ContainSingle().Which.Object.Should().NotBeNull("the only kid of a Form element is its widget");
                form.Page.Should().NotBeNull();

                var widget = pdf.Objects[form.Kids[0].Object!.Value];
                widget.Should().Contain("/Subtype /Widget");
                var key = int.Parse(Regex.Match(widget, @"/StructParent (\d+)").Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
                parentTree[key].Should().Be(form.Number, "the parent tree maps the widget to its Form element");
            }

            pdf.Objects[pdf.Pages[0]].Should().Contain("/Tabs /S", "the tab order of a page with widgets follows the structure");
            pdf.All("P").Should().NotBeEmpty("the labels of the fields stay ordinary tagged text");

            // the accessible names (/TU) are on the fields, the radio group's on its parent
            using var document = PdfDocument.Open(bytes);
            FieldDictionaries(document).Values.Should().OnlyContain(field => field.Data.ContainsKey(Tu.Data));
        }

        [Test]
        public void Tagged_UntaggedFormsHaveNoStructParent()
        {
            Encoding.Latin1.GetString(Protocol(compression: PdfCompression.None)).Should().NotContain("/StructParent").And.NotContain("/Tabs");
        }

        [Test]
        public void PdfUA_FieldWithoutATooltip_Fails()
        {
            var act = () => PdfWriterScope.GenerateWithLitoPdf(Create(column =>
            {
                column.Item().Text("Jméno:");
                column.Item().Height(20).TextField("name");
            }, TaggedMetadata()));

            act.Should().Throw<Exception>().Where(e => AllMessages(e).Contains("accessible name"));
        }

        #endregion

        #region Encryption

        [TestCase(false)]
        [TestCase(true)]
        public void Encrypted_FieldNamesValuesAndAppearancesRoundTripWithTheUserPassword(bool tagged)
        {
            var metadata = tagged ? TaggedMetadata() : Metadata(compression: PdfCompression.None);
            metadata.Encryption = new PdfEncryption { UserPassword = "user", OwnerPassword = "owner" };

            var pdf = PdfWriterScope.GenerateWithLitoPdf(Create(column =>
            {
                column.Item().Text("Poznámka:");
                column.Item().Height(24).TextField("note", new TextFieldOptions { DefaultValue = "Tajná poznámka – žluťoučký kůň", Tooltip = "Poznámka odběratele" });
                column.Item().Width(12).Height(12).Border(1).CheckBox("agreed", isChecked: true, tooltip: "Souhlas");
                column.Item().Height(40).BorderBottom(1).SignatureField("signature", "Podpis");
            }, metadata));
            PdfWriterScope.Keep(tagged ? "encrypted-forms-tagged.password-user" : "encrypted-forms.password-user", pdf);

            var raw = Encoding.Latin1.GetString(pdf);
            raw.Should().NotContain("(note)").And.NotContain("Lato 10 Tf").And.NotContain("/Tx BMC", "names, the default appearance and appearance streams are encrypted");

            using var document = PdfDocument.Open(pdf, new ParsingOptions { UseLenientParsing = false, Password = "user" });
            document.IsEncrypted.Should().BeTrue();
            document.TryGetForm(out var form).Should().BeTrue();

            var note = form!.Fields.OfType<UglyToad.PdfPig.AcroForms.Fields.AcroTextField>().Single();
            note.Information.PartialName.Should().Be("note");
            note.Information.AlternateName.Should().Be("Poznámka odběratele");
            note.Value.Should().Be("Tajná poznámka – žluťoučký kůň");
            form.Fields.OfType<UglyToad.PdfPig.AcroForms.Fields.AcroCheckboxField>().Single().IsChecked.Should().BeTrue();
            form.Fields.Select(f => f.Information.PartialName).Should().Equal("note", "agreed", "signature");

            var normal = FieldDictionaries(document)["note"].Data["AP"] is DictionaryToken ap ? ap.Data["N"] : throw new InvalidOperationException();
            var appearance = ((StreamToken)document.Structure.GetObject(((IndirectReferenceToken)normal).Data).Data).Decode(UglyToad.PdfPig.Filters.DefaultFilterProvider.Instance);
            Encoding.Latin1.GetString(appearance.ToArray()).Should().StartWith("/Tx BMC\nq\n").And.Contain("/Lato 10 Tf", "the appearance stream decrypts");
        }

        #endregion

        #region PDF/A, determinism, other canvases

        [Test]
        public void PdfA3u_WithFields_KeepsThePdfARulesOfForms()
        {
            var pdf = PdfWriterScope.GenerateWithLitoPdf(Create(column =>
            {
                column.Item().Height(20).TextField("name", new TextFieldOptions { DefaultValue = "Řehoř Žďárský", Tooltip = "Jméno" });
                column.Item().Height(60).TextField("remarks", new TextFieldOptions { Multiline = true, DefaultValue = "Bez výhrad.\nDěkujeme." });
                column.Item().Width(12).Height(12).Border(1).CheckBox("agreed", isChecked: true);
                column.Item().Width(12).Height(12).Border(1).RadioButton("variant", "a");
                column.Item().Width(12).Height(12).Border(1).RadioButton("variant", "b", selected: true);
                column.Item().Height(40).BorderBottom(1).SignatureField("signature");
            }, Metadata(PdfConformance.PdfA3u, PdfCompression.None)));
            PdfWriterScope.Keep("forms-pdfa-3u", pdf);

            var raw = Encoding.Latin1.GetString(pdf);
            raw.Should().Contain("<pdfaid:part>3</pdfaid:part>");
            raw.Should().NotContain("/NeedAppearances").And.NotContain("/JavaScript").And.NotContain("/AA ").And.NotContain("/D <<");
            raw.Should().NotContain("Helvetica").And.NotContain("ZapfDingbats", "every font of the form is embedded");
        }

        [Test]
        public void Output_IsDeterministic()
        {
            Protocol().Should().Equal(Protocol());
        }

        [Test]
        public void OtherCanvases_DrawTheContentOnly()
        {
            var document = ReferenceAcceptanceForm.Protocol(Metadata());

            document.GenerateImages().Should().ContainSingle();

            using (PdfWriterScope.Use(PdfWriter.Skia))
                Encoding.Latin1.GetString(document.GeneratePdf()).Should().NotContain("/AcroForm");
        }

        #endregion
    }
}
