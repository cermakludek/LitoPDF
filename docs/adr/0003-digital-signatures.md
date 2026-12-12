# ADR 0003: PAdES digital signatures (design, not implemented)

- Status: proposed (2026-12-10, analysis only; implementation is a separate piece of work)
- Deciders: LitoPDF maintainers

## Context

Business documents (acceptance protocols, contracts, orders) are to be signed electronically, by a person (a qualified
certificate or a remote signing service) or by the issuing organisation itself (an electronic seal). The forms stage (AcroForm)
adds empty signature fields (`/FT /Sig` widgets) to generated documents. A signature must be a PAdES signature
(ETSI EN 319 142-1, baseline profiles B-B, B-T, B-LT, B-LTA) so that Adobe Acrobat, the EU DSS validator and Czech
authorities accept it, and it must keep PDF/A-2/3 conformance (ISO 19005-2 section 6.4.3: CAdES-based signatures only).

## Design

### Signing is an incremental update

A signature covers the bytes of the file except its own `/Contents` value (ISO 32000-1 section 12.8.1), so it is added to
a finished PDF as an incremental update (section 7.5.6), never by rewriting the file:

1. Read the file with the own reader (ADR 0002): the trailer, `/Size`, the catalog, the AcroForm and the target field.
2. Append after the last `%%EOF`:
   - the **signature dictionary** (table 252): `/Type /Sig`, `/Filter /Adobe.PPKLite`, `/SubFilter /ETSI.CAdES.detached`,
     `/M` (signing time, the claimed time of PAdES B-B), optional `/Name`, `/Reason`, `/Location`, `/ContactInfo`,
     `/ByteRange [0 a b c]` written with fixed-width placeholders, and `/Contents <00…00>` reserved for the CMS object
     (default 16 kB of hex for B-B/B-T, 32 kB when B-LT data is embedded);
   - the **field** again under its own object number with `/V` pointing at the signature dictionary (and a visible
     appearance `/AP` when the widget has a non-zero `/Rect`);
   - the **AcroForm** again with `/SigFlags 3` (signatures exist, append only), or the catalog when it had no AcroForm;
   - a new cross-reference section of the same kind as the file's last one (a table after a table, a stream after a
     stream) with `/Prev`, and a trailer with the same `/ID[0]` and a new `/ID[1]`.
3. Fill in `/ByteRange` (the offsets of the two parts around the `/Contents` value), hash both parts with SHA-256, build
   the CMS object, write it as hex into the reserved space (zero-padded). Nothing else is touched afterwards.

An encrypted document stays encrypted: the appended objects use the document's file key (the decryptor of ADR 0002
already derives it; revision 6 needs no per-object key), except `/Contents` of the signature dictionary, which is never
encrypted (section 7.6.1).

### The CMS object (CAdES baseline)

`System.Security.Cryptography.Pkcs` builds it: `SignedCms` over the detached content (the two byte ranges), one
`CmsSigner` with SHA-256, signed attributes `content-type`, `message-digest` and ESS `signing-certificate-v2` (RFC 5035,
mandatory in PAdES), **no** `signing-time` attribute (PAdES puts the time in `/M`), the certificate chain without the root.
RSA (PKCS#1 v1.5 or PSS) and ECDSA keys. A remote key (signing service, HSM, Azure Key Vault) plugs in as an
`AsymmetricAlgorithm` subclass whose `SignHash` calls the service: `CmsSigner` accepts an explicit private key since
.NET 7, so the CMS code is the same for local and remote keys.

### Levels

| Level | Adds | How |
|---|---|---|
| B-B | the signature | above |
| B-T | a trusted time | RFC 3161 time-stamp token over the signature value as the unsigned attribute `signature-time-stamp` (`Rfc3161TimestampRequest`, HTTP POST `application/timestamp-query` to the TSA) |
| B-LT | validation data | a second incremental update with the Document Security Store `/DSS` (`/Certs`, `/OCSPs`, `/CRLs`, optional `/VRI`) of the signer's and the TSA's chains; OCSP requests built with `System.Formats.Asn1` (RFC 6960) to the responder of the certificate's AIA extension, CRLs downloaded from its CDP extension |
| B-LTA | long-term archival | a third incremental update with a document time-stamp (`/Type /DocTimeStamp`, `/SubFilter /ETSI.RFC3161`) |

### API sketch

```csharp
byte[] signed = PdfSigner.Sign(pdf, new PdfSignature
{
    FieldName = "SignatureCustomer",          // an empty field of the form, or a new invisible one
    Certificate = certificateWithPrivateKey,   // or PrivateKey = remoteRsa (AsymmetricAlgorithm) + Certificate + Chain
    Reason = "Acceptance protocol approved",
    Location = "Praha",
    SigningTime = clock.UtcNow,                // written to /M; no system clock inside the library
    Level = PadesLevel.BaselineT,
    TimestampAuthority = new Uri("https://tsa.example/"),
    Appearance = PdfSignatureAppearance.NameAndDate // visible fields only
});

byte[] archived = PdfSigner.AddDocumentTimestamp(signed, timestampAuthority); // B-LTA
```

`PdfSigner` works on bytes of any PDF the reader opens, LitoPDF output or not. A document may be certified (DocMDP,
`/Reference` with `/TransformMethod /DocMDP` and the catalog's `/Perms`) by an option of the first signature.

### What it does not change

- Merging (`PdfMerge`) drops signatures: the merged file is a new document, its old signatures would be invalid.
- Encryption, PDF/A and outlines are unaffected; signing a PDF/A file keeps it PDF/A (CAdES detached, no JavaScript,
  `/SigFlags`, an appearance stream for visible fields).

## Verification plan

- pyHanko (MIT) in Docker validates the signature, the byte ranges, the CMS attributes and the PAdES level, the DSS and the
  document time-stamp; the EU DSS demonstration validator (LGPL, separate tool) as a second opinion for PAdES baselines.
- qpdf `--check` on every signed file (structure of the incremental updates), veraPDF for signed PDF/A.
- Tests with a self-signed test CA created in the test (`CertificateRequest`), a local RFC 3161 responder stub for B-T, and
  OCSP/CRL stubs for B-LT; no network in the default test run.
- Adobe Acrobat Reader by hand (green check with a trusted test root), recorded in `docs/manual-viewer-check.md`.

## Effort

| Part | Days |
|---|---|
| incremental update writer (table and stream cross-references, encrypted files) | 2 |
| signature dictionary, byte ranges, CAdES CMS (B-B), local and remote keys | 2 |
| visible appearance of the signature field | 1 |
| RFC 3161 client (B-T) | 1 |
| DSS with OCSP and CRL retrieval (B-LT) | 3 |
| document time-stamp (B-LTA), DocMDP option | 1 |
| validation tooling in Docker (pyHanko, DSS) and tests with stub CA/TSA/OCSP | 2 |
| **Total** | **about 12** |

## Sources

ISO 32000-1 sections 7.5.6 (incremental updates), 7.6.1 (strings not encrypted), 12.7.4.5 (signature fields), 12.8
(digital signatures: signature dictionary, byte range, DocMDP), ISO 32000-2 section 12.8.4–12.8.5 (DSS, document
time-stamps); ETSI EN 319 142-1 (PAdES baseline profiles) and EN 319 122-1 (CAdES baseline); RFC 5652 (CMS), RFC 5035
(ESS signing-certificate-v2), RFC 3161 (time-stamp protocol), RFC 6960 (OCSP), RFC 5280 (CRL, AIA and CDP extensions);
.NET documentation of `System.Security.Cryptography.Pkcs` (`SignedCms`, `CmsSigner`, `Rfc3161TimestampRequest`) and
`System.Formats.Asn1`; pyHanko and EU DSS documentation as validators only.
