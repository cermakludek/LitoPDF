# Manual viewer check: Adobe Acrobat Reader and macOS Preview

The CI job `render-compare` checks every golden document automatically in poppler, PDFium (Chrome, Edge) and pdf.js
(Firefox), see `CONTRIBUTING.md`, Rendering comparison. Adobe Acrobat Reader and macOS Preview cannot run in CI, so a
person checks them by hand: once for stage B1 of the own PDF writer, then after every change of the writer
(`Source/LitoPDF/Pdf/**`) that a release contains. It takes about 15 minutes per viewer.

## Get the documents

Either download the artifact `render-compare` of a green CI run (folder `pdf/`), or export them locally:

```shell
cd Source
dotnet run -c Release --project LitoPDF.GoldenDocuments -- export ../artifacts/manual-check --writer litopdf
```

Use the newest Adobe Acrobat Reader (Windows or macOS) and Preview of the newest macOS. Write down the viewer versions.

## What to look at

Open each document and compare it with the reference raster in the same artifact (`reference/<document>/page-001.png`)
or with the PDF opened in Chrome. "OK" means: it looks the same, no message or repair prompt when opening, no "fonts
missing" warning in the document properties.

| Document | Check |
|---|---|
| `multilingual-cs-pl-sk` | Every Czech, Polish and Slovak letter with a diacritic is shown (no boxes, no missing accents: ě š č ř ž ý á í é ů ú ň ť ď ľ ĺ ŕ ô ä ą ć ę ł ń ó ś ź ż and the capitals). **Copy and paste** the pangram lines into a text editor: the pasted text equals the shown text, diacritics included, no extra spaces inside words. **Search** (Ctrl+F / Cmd+F) for `žluťoučký`, `łódź` and `Kŕdeľ` finds them. |
| `small` | Heading, two paragraphs, italic "S pozdravem". Select all text and paste: reading order is correct. |
| `invoice-request` | Tables with rules, grey note box, bold totals; numbers right-aligned; "Strana 1 z 1" in the footer. |
| `acceptance-protocol` | The remarks box is a **multi-line text field** and the two signature lines are **signature fields** (Reader highlights them as fields; hovering shows the tooltip). Type Czech text into the remarks (`Chybí školení správců, ěščřžýáíéůú`): every letter is shown, the text wraps inside the box. Click a signature field: Reader offers to sign. Save, reopen: the typed text is still there. Printed (print preview) the empty fields add nothing to the page. No link anywhere. |
| `leave-request` | Diagonal **watermark** "NÁVRH" in light, semi-transparent red **over** the content, text under it still readable; the watermark is not black and not opaque. |
| `travel-order` | Watermark "KOPIE" as above; Polish address with ś, ł, ż correct. |
| `timesheet` | Two pages; the table header repeats on page 2; "Strana 1 z 2" and "Strana 2 z 2". |
| `grid-export-5000` | A4 landscape, 358 pages; repeated header; footer "Strana X z 358" on the first and the last page. Scroll from the first to the last page: no blank or half-drawn page, no error. |
| `pages-1000` | A5, **1 000 pages**. Scroll quickly through the whole document and jump to the last page: it opens in a few seconds, every page shows "Oddíl N" and "Strana N z 1000", no hang. Page thumbnails appear. |
| `images` | Page 1: the orange disc of the logo is **semi-transparent**: over the light-blue box (left figure) it looks brownish, on white (right figure) light orange; the dark-blue square is opaque; no black or white rectangle around the logo. Photo: red arrow on the left **pointing up**, sun top right. "JPEG s orientací EXIF 6": the same photo **turned right** (portrait, arrow pointing right at the top, sun bottom right). Greyscale gradient from black to white with a dark block top left and a light one bottom right. Rotated container: arrow at the bottom pointing left. Page 2: the bar chart (drawn on the `Canvas` element, embedded as a 300 DPI image) is sharp at 200 % zoom. |
| `long-word-narrow-column` | Long words and URLs are broken inside their narrow cells, nothing drawn outside the cell borders. |
| `right-to-left` | The row items are ordered right to left (item "1." on the right). |
| `empty-table` | Header and footer of the empty tables, the italic grey "Žádné záznamy…" line. |
| `paging-features` | Five pages. Odd pages have the header "Lichá strana – vnější okraj vpravo", even pages "Sudá strana – vnější okraj vlevo"; only page 5 has the italic note "Konec knihy záznamů…" above "Strana 5 z 5". Record card 6 starts page 2 whole; record 8 starts on page 2 right after card 7 and continues on page 3. The cell of ZAK-2611 continues from page 3 to page 4 under the repeated table header. The status badges are as wide as their text. On page 5 the last row of the remarks table reaches down to the signature lines. |
| `project-overview` | Two pages. Page 1 has the large header with the ALFARIS logo and "Strana 1 z 2" on the right, page 2 the compact header with the logo on the right and "Strana 2 z 2" on the left. A faint grey "DRAFT" runs diagonally through the middle of both pages, over the content. KPI cards with rounded corners, coloured gradient headers and a soft shadow; the bar chart, the ring chart and the line chart are sharp at 400 % zoom (vector graphics, their labels selectable text); the milestone table has rounded corners and a dark header band without seams. On page 2 the grid lines of the chart show faintly through the white "Prognóza k 26. 2. 2027" note; the comment runs in two balanced columns with a thin divider. |
| `paragraph-features` | One page. The small-caps heading in blue; the Czech and Polish paragraphs are flush with both margins except their last lines, their first lines indented. Selecting a justified line and copying it gives single spaces between words. In the table the long descriptions end with "…" after two lines. "Ligatury zapnuté" copies as "office, affix, fluffy, flow, Kafka, offline."; the small-capitals line "KAPITÁLKY ZE VŠECH PÍSMEN" copies (Acrobat uses `/ActualText`) as "Kapitálky ze všech písmen: Kraków, Kladno". The amounts in the table line up digit by digit (tabular figures). |
| `text-engine` | One page. The blue heading draws "ff", "ffi" and "fl" (standard ligatures on) and copies as "office, offline, affix a fluffy". Both columns are flush with both margins except their last lines; the Czech column breaks "zaměst-navatelský" at a soft hyphen, the Polish one "pań-stwem" and "spra-wiedliwości" at hyphenation points; copying those lines gives the words without the hyphen (Acrobat uses `/ActualText`). The paragraph with Hebrew and Arabic is justified, the phrases read right to left ("שלום עולם" with shin at the right). The Hebrew paragraph is justified from the right edge, its first line indented at the right; "INV-2026-0042", "Modrý Kámen s.r.o." and "Alfaris" read left to right. The grey Arabic box shows two lines, the second ends with "..." at its left end; "15/12/2026" stays whole. The last line is in small capitals. |
| any | **Document properties**: title, author "LitoPDF golden documents", PDF version 1.7, fonts listed as "Embedded Subset" (Lato). **Print preview** shows the same as the screen. |

## Accessibility (tagged PDF, PDF/UA-1)

veraPDF checks the machine-checkable PDF/UA-1 rules in CI (`pdf-a/3a` of `validate-pdf`); the human part of the
Matterhorn Protocol needs a person, once per release that changes tagging (`Source/LitoPDF/Pdf/Tagging`, the elements).
Export the tagged documents:

```shell
cd Source
dotnet run -c Release --project LitoPDF.GoldenDocuments -- export ../artifacts/manual-check-ua --conformance pdfa3a,pdfua1
```

- **PAC** (PDF Accessibility Checker, Windows, free from the PDF/UA Foundation): open `invoice-request`,
  `report-with-outline`, `images` and `grid-export-5000`. The PDF/UA and WCAG results show no failures; in the
  logical structure view the order of the elements is the reading order, the table has its header cells, the figures
  of `images` have their captions as alternative texts.
- **NVDA** (Windows) with Adobe Acrobat Reader: read `small` and `invoice-request` from the start (NVDA+Down):
  the heading is announced as a heading of level 1, paragraphs follow in visual order, page headers, footers and the
  `NÁVRH` watermark of `leave-request` are not read. In a table (`invoice-request`) move by cells (Ctrl+Alt+arrows):
  NVDA announces the column header of each cell. In `images` the figures are read by their alternative text. In
  `acceptance-protocol` the Tab key moves through the three form fields in reading order and each is announced with its
  tooltip (the remarks field, then the two signature fields).
- Record the PAC and NVDA versions and the findings as below.

## Record the result

Record in the work item: date, viewer and version, operating system, the documents checked and, for each problem, the
document, page, a screenshot and what differs. A problem that also shows in Chrome or Firefox belongs to the automatic
check; one that shows only in Reader or Preview is a finding of this manual check.
