using System;
using System.Collections.Generic;
using System.Globalization;
using LitoPDF.Drawing;
using LitoPDF.Elements;
using LitoPDF.Fluent;
using LitoPDF.Pdf.Fonts;
using LitoPDF.Pdf.Objects;
using LitoPDF.Pdf.Resources;
using SkiaSharp;

namespace LitoPDF.Pdf.Forms
{
    /// <summary>
    /// The interactive form (AcroForm, ISO 32000-1 section 12.7) of the own PDF writer (WI-07357): collects the widgets the
    /// layout draws and writes the fields, their widget annotations, the form font and the interactive form dictionary after
    /// the last page.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Every widget (section 12.5.6.19) is printable (<c>/F 4</c>), names its page (<c>/P</c>) and has a normal appearance
    /// of its own (<c>/AP</c> with only <c>/N</c>, section 12.5.5): text fields an empty variable-text stream
    /// (<c>/Tx BMC EMC</c>) or their default value drawn with the form font, check boxes and radio buttons an on and an
    /// <c>/Off</c> state (a stroked check mark, <c>/MK /CA (4)</c> = the check style), signature fields an empty stream. No
    /// <c>NeedAppearances</c>, no actions or JavaScript: ISO 19005-2 clauses 6.3.3 and 6.4.1 (PDF/A-2 and PDF/A-3) hold.
    /// </para>
    /// <para>
    /// A field with one widget is written as one dictionary that is both the field and the widget (section 12.7.3.1); a field
    /// drawn several times, and every radio group, is a parent field with the widgets as its <c>/Kids</c>. The appearances
    /// are written when the widget is drawn; the widget dictionaries wait for the end of the document (only then is it known
    /// whether a field has more widgets and which radio button is on), their object numbers are reserved at once, so the
    /// page's <c>/Annots</c> can name them. Fields are listed in the order they are first drawn: the output is deterministic.
    /// </para>
    /// <para>
    /// The values follow what Intercom's form writer produced (WI-07087), so documents read the same: text fields
    /// <c>/FT /Tx</c> with <c>/V ()</c> when empty, single-line with DoNotScroll (<c>/Ff 8388608</c>), multi-line with
    /// <c>/Ff 4096</c>; radio groups <c>/FT /Btn /Ff 32768</c> with <c>/V /Off</c> until chosen; signature fields
    /// <c>/FT /Sig</c> without a value.
    /// </para>
    /// </remarks>
    internal sealed class PdfForm
    {
        // field flags, ISO 32000-1 tables 221, 226 and 228
        private const int ReadOnlyFlag = 1 << 0;
        private const int MultilineFlag = 1 << 12;
        private const int RadioFlag = 1 << 15;
        private const int DoNotScrollFlag = 1 << 23;

        /// <summary>The inner padding of text in a text field, as viewers draw it (a 1 pt border width and 1 pt space).</summary>
        private const double TextPadding = 2;

        private const string OffState = "Off";

        private readonly List<Field> _fields = [];
        private readonly Dictionary<string, Field> _fieldsByName = new(StringComparer.Ordinal);
        private FontResource? _font;

        public bool IsEmpty => _fields.Count == 0;

        /// <summary>
        /// Adds a widget of <paramref name="definition"/>'s field at the page rectangle (PDF page coordinates) and writes its
        /// appearance streams. Returns the widget: its reference goes to the page's <c>/Annots</c>, its dictionary is written
        /// with the form (<see cref="Write"/>) and is the place where tagged PDF sets <c>/StructParent</c>.
        /// </summary>
        public Widget AddWidget(PdfFileWriter writer, FormFieldDefinition definition, PdfReference page, double left, double bottom, double right, double top)
        {
            var field = GetField(definition);
            var width = right - left;
            var height = top - bottom;

            var dictionary = new PdfDictionary()
                .SetName("Type", "Annot")
                .SetName("Subtype", "Widget")
                .Set("F", new PdfInteger(4))
                .Set("Rect", PdfArray.Reals(left, bottom, right, top))
                .Set("P", page);

            switch (definition.Kind)
            {
                case FormFieldKind.Text:
                    dictionary.Set("AP", new PdfDictionary().Set("N", TextAppearance(writer, definition.Text!, width, height)));
                    break;

                case FormFieldKind.Signature:
                    dictionary.Set("AP", new PdfDictionary().Set("N", Appearance(writer, width, height, [], null)));
                    break;

                case FormFieldKind.CheckBox:
                case FormFieldKind.RadioButton:
                    var onState = definition.Kind == FormFieldKind.CheckBox ? FormFieldExtensions.CheckBoxOnState : definition.ExportValue!;
                    dictionary
                        .Set("MK", new PdfDictionary().Set("CA", PdfString.FromText("4")))
                        .Set("AP", new PdfDictionary().Set("N", new PdfDictionary()
                            .Set(onState, Appearance(writer, width, height, CheckMark(width, height), null))
                            .Set(OffState, Appearance(writer, width, height, [], null))));
                    break;

                default:
                    throw new ArgumentOutOfRangeException(nameof(definition), definition.Kind, "Unknown form field kind.");
            }

            var widget = new Widget(writer.Reserve(), dictionary, definition.ExportValue);
            field.Widgets.Add(widget);
            return widget;
        }

        private Field GetField(FormFieldDefinition definition)
        {
            if (!_fieldsByName.TryGetValue(definition.Name, out var field))
            {
                field = new Field(definition);
                _fieldsByName[definition.Name] = field;
                _fields.Add(field);
            }
            else if (field.Definition.Kind != definition.Kind)
            {
                throw new InvalidOperationException(
                    $"The form field name '{definition.Name}' is used for a {Describe(field.Definition.Kind)} and a {Describe(definition.Kind)}; " +
                    "a name drawn more than once is one field and must be of the same kind every time.");
            }

            field.Tooltip ??= definition.Tooltip;

            if (definition is { Kind: FormFieldKind.RadioButton, Checked: true })
            {
                if (field.Value != null && field.Value != definition.ExportValue)
                {
                    throw new InvalidOperationException(
                        $"Two buttons of the radio group '{definition.Name}' are selected ('{field.Value}' and '{definition.ExportValue}'); at most one can be on.");
                }

                field.Value = definition.ExportValue;
            }

            return field;
        }

        private static string Describe(FormFieldKind kind) => kind switch
        {
            FormFieldKind.Text => "text field",
            FormFieldKind.CheckBox => "check box",
            FormFieldKind.RadioButton => "radio group",
            _ => "signature field"
        };

        #region Appearances

        /// <summary>A form XObject (section 8.10) of the widget's size: the appearance stream of one state.</summary>
        private static PdfReference Appearance(PdfFileWriter writer, double width, double height, ReadOnlySpan<byte> content, PdfDictionary? resources)
        {
            var dictionary = new PdfDictionary()
                .SetName("Type", "XObject")
                .SetName("Subtype", "Form")
                .Set("BBox", PdfArray.Reals(0, 0, width, height))
                .Set("Resources", resources ?? new PdfDictionary());

            return writer.WriteCompressedStream(dictionary, content);
        }

        /// <summary>
        /// A check mark of two strokes with round caps and joins, black, scaled to the widget (the look of Intercom's form
        /// writer): what a viewer shows for the on state.
        /// </summary>
        private static byte[] CheckMark(double width, double height)
        {
            var lineWidth = Math.Max(0.8, Math.Min(width, height) * 0.14);

            return new PdfByteBuffer(128)
                .Append("q 0 0 0 RG ").AppendReal(lineWidth, 3).Append(" w 1 J 1 j ")
                .AppendReal(width * 0.2, 3).Space().AppendReal(height * 0.52, 3).Append(" m ")
                .AppendReal(width * 0.42, 3).Space().AppendReal(height * 0.25, 3).Append(" l ")
                .AppendReal(width * 0.82, 3).Space().AppendReal(height * 0.8, 3).Append(" l S Q\n")
                .ToArray();
        }

        /// <summary>
        /// The appearance of a text field (section 12.7.3.3): the variable text between <c>/Tx BMC</c> and <c>EMC</c>, clipped
        /// to the field less 1 pt. The default value is drawn with the form font in the field's size and black, a single line
        /// centred vertically, multi-line text from the top with lines broken at spaces to the width of the field.
        /// </summary>
        private PdfReference TextAppearance(PdfFileWriter writer, TextFieldOptions options, double width, double height)
        {
            var font = Font(writer);
            var value = options.DefaultValue;

            if (string.IsNullOrEmpty(value))
                return Appearance(writer, width, height, "/Tx BMC\nEMC\n"u8, null);

            var size = (double)options.FontSize;
            using var skFont = new SKFont(FormFont.Typeface, options.FontSize);
            var metrics = skFont.Metrics;
            var ascent = -(double)metrics.Ascent;
            var descent = (double)metrics.Descent;
            var lineHeight = ascent + descent + metrics.Leading;

            var lines = options.Multiline
                ? BreakLines(value, (width - 2 * TextPadding) * 1000 / size, font)
                : [FormFont.Glyphs(value)];

            var baseline = options.Multiline
                ? height - TextPadding - ascent
                : (height - (ascent + descent)) / 2 + descent;

            var content = new PdfByteBuffer(256)
                .Append("/Tx BMC\nq\n")
                .AppendReal(1, 3).Space().AppendReal(1, 3).Space()
                .AppendReal(Math.Max(0, width - 2), 3).Space().AppendReal(Math.Max(0, height - 2), 3).Append(" re W n\n")
                .Append("BT\n/").Append(FormFont.ResourceName).Space().AppendReal(size, 2).Append(" Tf\n0 0 0 rg\n")
                .AppendReal(TextPadding, 3).Space().AppendReal(baseline, 3).Append(" Td\n");

            for (var i = 0; i < lines.Count; i++)
            {
                if (i > 0)
                    content.Append("0 ").AppendReal(-lineHeight, 3).Append(" Td\n");

                if (lines[i].Count == 0)
                    continue;

                content.Append((byte)'<');
                foreach (var (glyph, text) in lines[i])
                {
                    font.Use(glyph, text);
                    content.AppendHex(glyph);
                }
                content.Append(">Tj\n");
            }

            content.Append("ET\nQ\nEMC\n");

            var resources = new PdfDictionary().Set("Font", new PdfDictionary().Set(FormFont.ResourceName, font.Reference));
            return Appearance(writer, width, height, content.Span, resources);
        }

        /// <summary>
        /// The lines of a multi-line value: paragraphs at line breaks, each broken at spaces where the next word would pass
        /// <paramref name="maxWidth"/> (in 1/1000 of the font size); a word wider than the field stays on its own line.
        /// </summary>
        private static List<List<(ushort Glyph, string Text)>> BreakLines(string value, double maxWidth, FontResource font)
        {
            var lines = new List<List<(ushort, string)>>();

            foreach (var paragraph in value.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n'))
            {
                var line = new List<(ushort Glyph, string Text)>();
                double lineWidth = 0;

                foreach (var word in paragraph.Split(' '))
                {
                    var glyphs = FormFont.Glyphs(word);
                    double wordWidth = 0;
                    foreach (var (glyph, _) in glyphs)
                        wordWidth += font.Advances[glyph];

                    if (line.Count > 0)
                    {
                        var space = FormFont.Glyphs(" ")[0];
                        var spaceWidth = font.Advances[space.Glyph];

                        if (lineWidth + spaceWidth + wordWidth > maxWidth)
                        {
                            lines.Add(line);
                            line = [];
                            lineWidth = 0;
                        }
                        else
                        {
                            line.Add(space);
                            lineWidth += spaceWidth;
                        }
                    }

                    line.AddRange(glyphs);
                    lineWidth += wordWidth;
                }

                lines.Add(line);
            }

            return lines;
        }

        /// <summary>The form font of this document, reserved by the first text field with every glyph of the charset.</summary>
        private FontResource Font(PdfFileWriter writer)
        {
            if (_font == null)
            {
                _font = new FontResource(FormFont.Typeface, writer.Reserve(), FormFont.ResourceName);

                foreach (var (glyph, text) in FormFont.CharsetGlyphs)
                    _font.Use(glyph, text);
            }

            return _font;
        }

        #endregion

        /// <summary>
        /// Writes the fields (with the widget dictionaries), the form font and the interactive form dictionary (section
        /// 12.7.2); returns the reference for the catalog's <c>/AcroForm</c>.
        /// </summary>
        public PdfReference Write(PdfFileWriter writer)
        {
            var fields = new PdfArray();

            foreach (var field in _fields)
            {
                if (field.Definition.Kind == FormFieldKind.RadioButton || field.Widgets.Count > 1)
                {
                    var parentReference = writer.Reserve();
                    var kids = new PdfArray();

                    foreach (var widget in field.Widgets)
                    {
                        widget.Dictionary.Set("Parent", parentReference);
                        SetState(field, widget);
                        writer.WriteObject(widget.Reference, widget.Dictionary);
                        kids.Add(widget.Reference);
                    }

                    writer.WriteObject(parentReference, FieldEntries(field, new PdfDictionary()).Set("Kids", kids));
                    fields.Add(parentReference);
                }
                else
                {
                    var widget = field.Widgets[0];
                    SetState(field, widget);
                    writer.WriteObject(widget.Reference, FieldEntries(field, widget.Dictionary));
                    fields.Add(widget.Reference);
                }
            }

            var form = new PdfDictionary().Set("Fields", fields);

            if (_font != null)
            {
                form.Set("DR", new PdfDictionary().Set("Font", new PdfDictionary().Set(FormFont.ResourceName, _font.Reference)))
                    .Set("DA", PdfString.FromText(DefaultAppearance(10)));

                // without default values outside the charset the subset is the same in every document: made once per process
                if (_font.GlyphCount == FormFont.CharsetGlyphs.Count)
                {
                    var flateProgram = writer.Compression == PdfCompression.None ? null : FormFont.CharsetFlateProgram(writer.Compression);
                    _font.Write(writer, FormFont.CharsetSubset, flateProgram);
                }
                else
                {
                    _font.Write(writer, FontEmbedder.Embed(_font.Typeface, _font.GlyphText));
                }
            }

            return writer.WriteObject(form);
        }

        /// <summary>The appearance state (<c>/AS</c>) of a check box or radio button widget: on when its field's value is its on state.</summary>
        private static void SetState(Field field, Widget widget)
        {
            switch (field.Definition.Kind)
            {
                case FormFieldKind.CheckBox:
                    widget.Dictionary.SetName("AS", field.Definition.Checked ? FormFieldExtensions.CheckBoxOnState : OffState);
                    break;
                case FormFieldKind.RadioButton:
                    widget.Dictionary.SetName("AS", widget.ExportValue == field.Value ? widget.ExportValue! : OffState);
                    break;
            }
        }

        /// <summary>The field entries (section 12.7.3.1 table 220 and the tables of each field type) added to <paramref name="dictionary"/>.</summary>
        private static PdfDictionary FieldEntries(Field field, PdfDictionary dictionary)
        {
            var definition = field.Definition;
            var name = PdfString.FromText(definition.Name);
            var tooltip = field.Tooltip == null ? null : PdfString.FromText(field.Tooltip);

            switch (definition.Kind)
            {
                case FormFieldKind.Text:
                    var options = definition.Text!;
                    var flags = (options.Multiline ? MultilineFlag : DoNotScrollFlag) | (options.ReadOnly ? ReadOnlyFlag : 0);
                    var value = PdfString.FromText(options.DefaultValue ?? string.Empty);

                    return dictionary
                        .SetName("FT", "Tx")
                        .Set("T", name)
                        .Set("TU", tooltip)
                        .Set("Ff", new PdfInteger(flags))
                        .Set("DA", PdfString.FromText(DefaultAppearance(options.FontSize)))
                        .Set("V", value)
                        .Set("DV", string.IsNullOrEmpty(options.DefaultValue) ? null : value)
                        .Set("MaxLen", options.MaxLength is { } maxLength ? new PdfInteger(maxLength) : null);

                case FormFieldKind.CheckBox:
                    return dictionary
                        .SetName("FT", "Btn")
                        .Set("T", name)
                        .Set("TU", tooltip)
                        .SetName("V", definition.Checked ? FormFieldExtensions.CheckBoxOnState : OffState);

                case FormFieldKind.RadioButton:
                    // Radio without NoToggleToOff: clicking the chosen button again clears the choice
                    return dictionary
                        .SetName("FT", "Btn")
                        .Set("Ff", new PdfInteger(RadioFlag))
                        .Set("T", name)
                        .Set("TU", tooltip)
                        .SetName("V", field.Value ?? OffState);

                default:
                    return dictionary
                        .SetName("FT", "Sig")
                        .Set("T", name)
                        .Set("TU", tooltip);
            }
        }

        /// <summary>The default appearance string (section 12.7.3.3): the form font in the given size, black.</summary>
        private static string DefaultAppearance(float fontSize) =>
            $"/{FormFont.ResourceName} {Math.Round(fontSize, 2).ToString("0.##", CultureInfo.InvariantCulture)} Tf 0 g";

        private sealed class Field(FormFieldDefinition definition)
        {
            /// <summary>The definition of the first widget, which gives the field its entries.</summary>
            public FormFieldDefinition Definition { get; } = definition;
            public string? Tooltip { get; set; }
            /// <summary>Radio groups: the export value of the selected button.</summary>
            public string? Value { get; set; }
            public List<Widget> Widgets { get; } = [];
        }

        /// <summary>A widget annotation: its reserved object, its dictionary (written by <see cref="Write"/>) and, for a radio button, its export value.</summary>
        internal sealed class Widget(PdfReference reference, PdfDictionary dictionary, string? exportValue)
        {
            public PdfReference Reference { get; } = reference;
            public PdfDictionary Dictionary { get; } = dictionary;
            public string? ExportValue { get; } = exportValue;
        }
    }
}
