# Forms compatibility: native form fields instead of placeholders

This note is for an application that generates a form (here: a client acceptance protocol with a radio group for the
client's statement, a multi-line box for the reservations, empty date lines and two signature fields) and used to post-process
the PDF with its own field writer. That application drew each field area with a hyperlink to a placeholder URL
(`https://<host>.invalid/acroform/<kind>/<name>[/<value>]`) and turned those link annotations into AcroForm fields
afterwards (one incremental update). LitoPDF 2026.12.1 writes the same fields directly from the layout, so both the
placeholders and the post-processor go away.

## What changes in the application

In the renderer of the protocol:

| Today | With LitoPDF |
|---|---|
| `.Hyperlink(Writer.RadioMarker(group, value))` | `.RadioButton(group, value, tooltip: tooltips[group])` |
| `.Hyperlink(Writer.MultilineTextMarker(name))` | `.TextField(name, new TextFieldOptions { Multiline = true, Tooltip = tooltips[name] })` |
| `.Hyperlink(Writer.TextMarker(name))` | `.TextField(name, new TextFieldOptions { Tooltip = tooltips[name] })` |
| `.Hyperlink(Writer.SignatureMarker(name))` | `.SignatureField(name, tooltips[name])` |
| `return Writer.Apply(pdf, Tooltips(text));` | `return pdf;` |

Then delete the post-processor and its test for a PDF without placeholders. The dictionary of tooltips stays: it now feeds
the `tooltip` arguments. The field names do not change, a Word renderer of the same document is not affected.

The field takes the space its parent gives the element, as the placeholder link did: keep the field call where the
`Hyperlink` call was (after `Width/Height/Border` of the radio box, after `BorderBottom` of the signature line, after
`Height(60).Border(…)` of the reservations box). The borders stay ordinary content, so the printed protocol looks the same.

## What stays the same

A reader of the signed form works with the native fields unchanged. LitoPDF writes the names, types, flags and values the
post-processor wrote:

| Field | `/FT` | `/Ff` | `/V` before filling | Widgets |
|---|---|---|---|---|
| `reservations` (radio group) | `Btn` | 32768 (Radio) | `/Off` | two kids with `/Parent`, `/AS /Off`, `/AP /N` with `/acceptedWithout` or `/acceptedWith` and `/Off`, `/MK /CA (4)` |
| `reservationsText` | `Tx` | 4096 (Multiline) | `()` | the field itself |
| `customerDate`, `supplierDate` | `Tx` | 8388608 (DoNotScroll) | `()` | the field itself |
| `customerSignature`, `supplierSignature` | `Sig` | – | none | the field itself |

Every widget is printable (`/F 4`) and has its own appearance; no `NeedAppearances`, no JavaScript. `/AcroForm` is an
indirect object in the catalog with `/Fields` as a direct array, so a test form filler that edits the file works as well.

Differences that do not matter to the reader:

- Typed text uses `/DA (/Lato 10 Tf 0 g)` with an embedded Lato subset in `/DR` (Basic Latin, Latin-1, Latin Extended-A)
  instead of the non-embedded Helvetica: Czech letters typed by the client are in the file. Radio buttons have no `/DA`
  and no ZapfDingbats (the check mark is the appearance stream, as before).
- Widgets name their page (`/P`), and the file is one revision instead of the original plus an update.
- The form works with PDF/A as well, but a form meant to be filled in by people should not declare PDF/A: Adobe Acrobat
  Reader opens every PDF/A file in a read-only "PDF/A view", and the fields cannot be filled in until the user clicks
  "Enable editing" (verified with a PDF/A-2a form). Keep `PdfConformance.None` for such a protocol.

## Proof of compatibility

- `Source/LitoPDF.UnitTests/Pdf/FormFieldTests.cs` builds a protocol laid out like the application's with native fields and
  runs faithful copies of the application's reader and of its test filler (`ReferenceAcceptanceForm.cs`): unfilled form,
  statement + reservations + typed date, statement without reservations, text without a ticked option, the signature date
  winning over the typed date, and a PDF/A-3u protocol.
- Checked once by hand outside the repository: the application's unchanged reader of the signed form read the LitoPDF
  protocol filled by pypdf 6.1.1 (a third-party form filler, incremental update) and by the application's test filler:
  `HasReservations = true`, the Czech reservations text and the typed date came back.

## Migration checklist

1. Update the LitoPDF package to 2026.12.1 or later.
2. Replace the four kinds of `Hyperlink(…Marker(…))` calls as in the table above; remove the `Apply` call.
3. Delete the post-processor; keep the reader of the signed form and the field names.
4. Run the form tests of the application: all PDF and reader tests must pass without changes (except the deleted
   post-processor test).
5. Open a generated protocol in Acrobat Reader: tick an option, type Czech reservations, sign; upload it and check the
   prefilled values.
