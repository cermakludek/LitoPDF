using LitoPDF.Drawing;
using LitoPDF.Infrastructure;

namespace LitoPDF.Elements
{
    /// <summary>The kinds of interactive form fields (ISO 32000-1 section 12.7.4) LitoPDF writes.</summary>
    internal enum FormFieldKind
    {
        /// <summary>A text field (<c>/FT /Tx</c>), single-line or multi-line.</summary>
        Text,

        /// <summary>A check box (<c>/FT /Btn</c> without the radio and push-button flags), on state <c>/Yes</c>.</summary>
        CheckBox,

        /// <summary>One button of a radio group (<c>/FT /Btn</c> with the Radio flag); the group is the field.</summary>
        RadioButton,

        /// <summary>An empty, unsigned signature field (<c>/FT /Sig</c>, section 12.7.4.5).</summary>
        Signature
    }

    /// <summary>
    /// What a form field element asks the canvas to write: the field (or radio group) name, its kind and its options. Built
    /// and validated by <see cref="Fluent.FormFieldExtensions"/>; the own PDF writer turns it into a field with a widget
    /// annotation (<c>Pdf/Forms/PdfForm.cs</c>), the other canvases ignore it.
    /// </summary>
    internal sealed class FormFieldDefinition
    {
        public required FormFieldKind Kind { get; init; }

        /// <summary>The partial field name (<c>/T</c>); for a radio button the name of its group.</summary>
        public required string Name { get; init; }

        /// <summary>The alternate field name (<c>/TU</c>), shown by viewers on hover and read by screen readers.</summary>
        public string? Tooltip { get; init; }

        /// <summary>Text fields: the options of the field.</summary>
        public Fluent.TextFieldOptions? Text { get; init; }

        /// <summary>Check boxes: on at first; radio buttons: this button is the selected one of its group.</summary>
        public bool Checked { get; init; }

        /// <summary>Radio buttons: the export value of this button (the name of its on state and the group's value when selected).</summary>
        public string? ExportValue { get; init; }
    }

    /// <summary>
    /// An interactive form field over the space of this element (<c>container.TextField(…)</c>, <c>CheckBox</c>,
    /// <c>RadioButton</c>, <c>SignatureField</c>). The content of the element is drawn as usual; the field's widget covers
    /// the space the parent gives the element. Drawn again (a page header, content continuing on the next page), the element
    /// adds another widget of the same field.
    /// </summary>
    internal sealed class FormField : ContainerElement
    {
        // Set by the fluent API when the element is created.
        public FormFieldDefinition Field { get; set; } = null!;

        internal override void Draw(Size availableSpace)
        {
            if (base.Measure(availableSpace).Type == SpacePlanType.Wrap)
                return;

            Canvas.DrawFormField(Field, availableSpace);
            base.Draw(availableSpace);
        }
    }
}
