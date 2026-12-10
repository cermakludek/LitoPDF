# ADR 0002: LitoPDF reads existing PDFs with its own managed parser

- Status: accepted (2026-12-10, WI-07357)
- Deciders: Intelis

## Context

Stage B3 (WI-07357) merges documents: whole PDFs and selected pages of existing files and of LitoPDF documents are
concatenated into one output, and pages of a PDF (a letterhead) are drawn under or over generated pages. That needs a
reader of existing PDFs that hands the writer (ADR 0001) the objects of a page: its dictionary, its resources (fonts,
images, Form XObjects), its content streams and annotations, as they are in the file.

Inputs Intercom will see: scanned contracts (big JPEG/JBIG2/CCITT images, often a single page per object), PDFs saved
from Word and Excel (PDF 1.7 with cross-reference streams and object streams), PDF/A from other tools (LibreOffice,
Adobe, scanners), LitoPDF's own output, and "protected" PDFs that open without a password but carry an owner password
and permission flags (RC4-128, AES-128 or AES-256).

Options:

- **(a)** PdfPig (Apache-2.0, already a test dependency) and its low-level token API (`Structure.GetObject`,
  `DictionaryToken`, `StreamToken`), as a runtime dependency of the `LitoPDF` package.
- **(b)** qpdf (Apache-2.0, native C++): native binaries for win-x64 and linux-x64 (and arm64) in the package, called
  as a process or by P/Invoke.
- **(c)** an own parser in `Source/LitoPDF/Pdf/Reading`, on top of the writer's object model.

## Evidence (spike, 2026-12-10)

Samples: a LitoPDF document (own writer: text, a URI link, a GoTo link to a named destination, two pages), the same
document from the SkiaSharp writer, both transformed by qpdf 12.4.3 (Docker) into object streams with a
cross-reference stream (`--object-streams=generate`), linearized, and encrypted with an empty user password (AES-256
R6, AES-128 R4, RC4-128 R3) and with a user password (AES-256); a PDF/A-2b from LibreOffice 26.8 (Writer, tagged, with
bookmarks) and a Calc PDF; and a hand-written file with strings at every nesting level (in arrays, in dictionaries
inside arrays, in the catalog, in separate objects), encrypted by qpdf with and without object streams.

PdfPig 0.1.16 opened every file, page count, page boxes and text were right in all of them, and streams were decrypted
correctly (R3, R4 and R6, user and owner password). **Strings of encrypted files were not**:

| Where the string is | Encrypted file, no object streams | Encrypted file with object streams |
|---|---|---|
| in the catalog object (any nesting, e.g. `/OutputIntents [<< /OutputConditionIdentifier (…) >>]`, `/Names`) | left encrypted | wrongly decrypted (garbage) |
| in any other object | decrypted | wrongly decrypted (garbage) |

Strings inside an object stream are not encrypted on their own (ISO 32000-1 section 7.5.7, the stream as a whole is);
PdfPig decrypts them a second time. Decrypted strings come back as `HexToken`s, so a wrong result cannot be detected or
undone (the AES initialisation vector of the bogus decryption is gone). For an import that copies objects byte for byte
this means broken link URIs, annotation texts, form values, `CIDSystemInfo` strings of fonts and destination names in
every protected PDF from Word (object streams), which is a key input. A patched input ("hide `/Encrypt`, decrypt
ourselves") does not work either: the objects inside an encrypted object stream can be parsed only after decrypting
the stream, which PdfPig then cannot do.

## Decision

Option **(c)**: an own, small reader (`Source/LitoPDF/Pdf/Reading`), used only to import objects; PdfPig stays a test
dependency and is the independent reader that checks LitoPDF's output.

| Criterion | (a) PdfPig | (b) qpdf | (c) own parser |
|---|---|---|---|
| Real-world robustness | very good parsing and repair; **wrong strings in encrypted files** (above) | the reference | classic and stream cross-references, hybrid files, object streams, `/Prev` chains, repair by scanning for `n g obj` when offsets or the table are broken, `/Length` checked against `endstream`; long tail of broken files less tested than PdfPig |
| Encrypted input | streams yes, strings no | yes | Standard security handler R2–R6 (RC4 40–128, AES-128, AES-256), user or owner password, crypt filter `/Identity`, `/EncryptMetadata false` |
| Native build | none | binaries per RID (win-x64, linux-x64, linux-arm64, osx), process start or P/Invoke | none |
| Licence | Apache-2.0: NOTICE, licence text in the package | Apache-2.0 plus its bundled native libraries (zlib, libjpeg, GnuTLS/OpenSSL) | MIT, own code |
| Size | +5.7 MB managed DLLs (PdfPig, Fonts, Core, Tokens, Tokenization, DocumentLayoutAnalysis) | +5–10 MB native per platform | about 1 500 lines |
| Performance | parses the whole document model (fonts, page factories) | process start per merge (tens of ms) or interop | parses only the objects a page reaches, lazily, from one byte array |
| Determinism | object order of `Dictionary` enumeration | yes | dictionary keys in file order, objects copied in reach order |
| Coupling | the import depends on token types of a 0.x library | CLI or C API | the writer's own object model (`PdfDictionary` keeps key order) |

What the reader does **not** do: it does not interpret content streams, fonts or images (they are copied as they are,
filters included), it decodes only `FlateDecode` (with PNG/TIFF predictors) for cross-reference and object streams and
`FlateDecode`, `ASCIIHexDecode` and `ASCII85Decode` when several content streams of a page must become one Form XObject.
The public-key security handler (`/Adobe.PubSec`) and unknown security handlers are refused with a clear error.
Permission flags of an encrypted source are not enforced: opening it with its user password (or the empty one) is the
same right a viewer grants; the caller is responsible for merging documents it may assemble.

## Linearization (Annex F)

Not implemented. A linearized file needs the first page's objects first, a linearization parameter dictionary with the
file length, the page offset hint table and the shared object hint table (bit-packed, Annex F.4) in a hint stream, and
a second cross-reference section; all offsets in the hints are known only after the whole file is laid out. LitoPDF's
writer streams pages to the output as they finish, so linearization means buffering the whole document, ordering objects
by page, writing twice with fixed-width placeholders and checking against `qpdf --check-linearization`. Estimate 5–8
days including tests and viewer checks. Benefit for Intercom is small: documents are generated on request and
downloaded whole (tens to hundreds of kB), not streamed page by page from a web server. Post-processing with
`qpdf --linearize` is not acceptable either (no native dependency in the package). Revisit if large documents are served
for in-browser viewing with HTTP range requests.

## Consequences

- No new runtime dependency; the `LitoPDF` package stays MIT plus the components listed in `NOTICE.md`.
- LitoPDF owns the correctness of the import: unit tests over generated, Skia-made, qpdf-transformed (object streams,
  cross-reference streams, linearized, encrypted R3/R4/R6) and LibreOffice PDF/A samples, checked by PdfPig and
  `qpdf --check`. A source that cannot be read fails with `PdfReadException` naming the reason.
- A later PdfPig release that fixes string decryption does not change this decision by itself: the import needs object
  identity and raw stream bytes, which the own reader gives directly.
