using System;
using LitoPDF.Elements;
using LitoPDF.Infrastructure;

namespace LitoPDF.Fluent
{
    /// <summary>Options of a text field (<see cref="FormFieldExtensions.TextField"/>).</summary>
    public sealed class TextFieldOptions
    {
        /// <summary>
        /// Several lines of text (the Multiline flag). A single-line field (the default) has the DoNotScroll flag instead: a
        /// full line takes no more characters, so a name or date never runs out of sight.
        /// </summary>
        public bool Multiline { get; init; }

        /// <summary>
        /// The value the field starts with, written as its value and its default value (<c>/V</c>, <c>/DV</c>; a form reset
        /// restores it) and drawn in the field's appearance with the form font. Default: empty. A single-line field takes no
        /// line breaks.
        /// </summary>
        public string? DefaultValue { get; init; }

        /// <summary>The user cannot change the value (the ReadOnly flag).</summary>
        public bool ReadOnly { get; init; }

        /// <summary>The largest number of characters the field takes (<c>/MaxLen</c>). Default: no limit.</summary>
        public int? MaxLength { get; init; }

        /// <summary>The size of the text in points, typed or default (default appearance <c>/DA</c>). Default 10.</summary>
        public float FontSize { get; init; } = 10;

        /// <summary>The text a viewer shows on hover and reads to a screen reader (<c>/TU</c>). Default: none.</summary>
        public string? Tooltip { get; init; }
    }

    /// <summary>
    /// Interactive form fields (AcroForm, ISO 32000-1 section 12.7): text fields, check boxes, radio buttons and empty
    /// signature fields a reader fills in or signs in a PDF viewer.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A field covers the space its parent gives the element, e.g. <c>container.Height(60).Border(1).TextField("remarks")</c>
    /// makes a box 60 pt high across the column; give an element without content a size (<c>Width</c>, <c>Height</c>) or
    /// place it where the parent stretches it. The content of the element is drawn as usual, so borders and labels are
    /// ordinary content and the field's own appearance is transparent; a text field draws only its value. In a rotated
    /// container the widget covers the bounding box of the element and its appearance is not rotated.
    /// </para>
    /// <para>
    /// A field name may not be empty or contain a period (it would make a hierarchy of names). The same name drawn more
    /// than once (a page header, content continuing on the next page, or two elements) is one field with several widgets
    /// and one value; it must be of the same kind every time.
    /// </para>
    /// <para>
    /// Every widget has its own appearance (no <c>NeedAppearances</c>, no JavaScript), so the fields also hold in PDF/A-2
    /// and PDF/A-3. Text is written with the form font, an embedded subset of Lato Regular with Basic Latin, Latin-1,
    /// Latin Extended-A and common punctuation (Czech, Slovak, Polish, German and the other Central and Western European
    /// languages): what a reader types later is drawn by the viewer, which uses that font where it has the letters.
    /// </para>
    /// <para>
    /// Fields are written by LitoPDF's own PDF writer (<see cref="PdfWriter.LitoPdf"/>, the default). The SkiaSharp writer
    /// (<see cref="PdfWriter.Skia"/>), images, SVG and XPS draw the content of the element only.
    /// </para>
    /// </remarks>
    public static class FormFieldExtensions
    {
        /// <summary>The on state of a check box (the name ISO 32000-1 section 12.7.4.2.3 recommends).</summary>
        internal const string CheckBoxOnState = "Yes";

        /// <summary>Makes the space of this container a text field named <paramref name="name"/>.</summary>
        /// <remarks>Adobe Acrobat Reader opens every file that declares PDF/A in a read-only "PDF/A view": the fields cannot be filled in until the user clicks "Enable editing". A form meant to be filled in by people should therefore not declare PDF/A (leave <see cref="Drawing.PdfConformance"/> at <c>None</c>).</remarks>
        /// <exception cref="ArgumentException">The name is not valid, a single-line default value has a line break, or the max length is not positive.</exception>
        /// <exception cref="ArgumentOutOfRangeException">The font size is not positive.</exception>
        public static IContainer TextField(this IContainer element, string name, TextFieldOptions? options = null)
        {
            ValidateName(name, nameof(name));
            options ??= new TextFieldOptions();

            if (!options.Multiline && options.DefaultValue != null && options.DefaultValue.AsSpan().IndexOfAny('\r', '\n') >= 0)
                throw new ArgumentException("A single-line text field cannot have a default value with a line break. Set Multiline.", nameof(options));

            if (options.MaxLength is <= 0)
                throw new ArgumentException("The max length of a text field must be positive.", nameof(options));

            if (options.MaxLength is { } maxLength && options.DefaultValue is { } value && value.Length > maxLength)
                throw new ArgumentException($"The default value is longer than the max length {maxLength}.", nameof(options));

            if (!(options.FontSize > 0) || float.IsInfinity(options.FontSize))
                throw new ArgumentOutOfRangeException(nameof(options), options.FontSize, "The font size of a text field must be positive.");

            return element.Element(new FormField
            {
                Field = new FormFieldDefinition
                {
                    Kind = FormFieldKind.Text,
                    Name = name,
                    Tooltip = options.Tooltip,
                    Text = options
                }
            });
        }

        /// <summary>Makes the space of this container a check box named <paramref name="name"/>, ticked when <paramref name="isChecked"/>.</summary>
        /// <remarks>Adobe Acrobat Reader opens every file that declares PDF/A in a read-only "PDF/A view": the fields cannot be filled in until the user clicks "Enable editing". A form meant to be filled in by people should therefore not declare PDF/A (leave <see cref="Drawing.PdfConformance"/> at <c>None</c>).</remarks>
        /// <exception cref="ArgumentException">The name is not valid.</exception>
        public static IContainer CheckBox(this IContainer element, string name, bool isChecked = false, string? tooltip = null)
        {
            ValidateName(name, nameof(name));

            return element.Element(new FormField
            {
                Field = new FormFieldDefinition
                {
                    Kind = FormFieldKind.CheckBox,
                    Name = name,
                    Tooltip = tooltip,
                    Checked = isChecked
                }
            });
        }

        /// <summary>
        /// Makes the space of this container one button of the radio group <paramref name="group"/>; the group's value is
        /// <paramref name="value"/> when this button is chosen. At most one button of a group is on; none at first unless one
        /// is <paramref name="selected"/>. Clicking the chosen button again clears the choice. The
        /// <paramref name="tooltip"/> describes the group (the first one given is used).
        /// </summary>
        /// <remarks>Adobe Acrobat Reader opens every file that declares PDF/A in a read-only "PDF/A view": the fields cannot be filled in until the user clicks "Enable editing". A form meant to be filled in by people should therefore not declare PDF/A (leave <see cref="Drawing.PdfConformance"/> at <c>None</c>).</remarks>
        /// <exception cref="ArgumentException">The group name or the value is not valid (the value cannot be empty or <c>Off</c>).</exception>
        public static IContainer RadioButton(this IContainer element, string group, string value, bool selected = false, string? tooltip = null)
        {
            ValidateName(group, nameof(group));
            ArgumentNullException.ThrowIfNull(value);

            if (value.Length == 0 || value == "Off")
                throw new ArgumentException("The value of a radio button cannot be empty or 'Off' (the name of the off state).", nameof(value));

            return element.Element(new FormField
            {
                Field = new FormFieldDefinition
                {
                    Kind = FormFieldKind.RadioButton,
                    Name = group,
                    Tooltip = tooltip,
                    ExportValue = value,
                    Checked = selected
                }
            });
        }

        /// <summary>
        /// Makes the space of this container an empty signature field named <paramref name="name"/>: a viewer signs the
        /// document there (it adds the signature as an incremental update). LitoPDF writes no signature itself.
        /// </summary>
        /// <remarks>Adobe Acrobat Reader opens every file that declares PDF/A in a read-only "PDF/A view": the fields cannot be filled in until the user clicks "Enable editing". A form meant to be filled in by people should therefore not declare PDF/A (leave <see cref="Drawing.PdfConformance"/> at <c>None</c>).</remarks>
        /// <exception cref="ArgumentException">The name is not valid.</exception>
        public static IContainer SignatureField(this IContainer element, string name, string? tooltip = null)
        {
            ValidateName(name, nameof(name));

            return element.Element(new FormField
            {
                Field = new FormFieldDefinition
                {
                    Kind = FormFieldKind.Signature,
                    Name = name,
                    Tooltip = tooltip
                }
            });
        }

        /// <summary>A partial field name (section 12.7.3.2): not empty, no period (it separates the parts of a full name), no control characters.</summary>
        private static void ValidateName(string name, string parameter)
        {
            ArgumentNullException.ThrowIfNull(name, parameter);

            if (name.Length == 0)
                throw new ArgumentException("A form field name cannot be empty.", parameter);

            foreach (var c in name)
            {
                if (c == '.' || char.IsControl(c))
                    throw new ArgumentException($"The form field name '{name}' contains a period or a control character.", parameter);
            }
        }
    }
}
