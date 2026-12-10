# ISDOC 6.0.2 XML schemas (vendored)

`isdoc-invoice-6.0.2.xsd` and `isdoc-commondocument-6.0.2.xsd`, unmodified, from the official ISDOC 6.0.2 distribution
`isdoc-schema-6.0.2-20220323.zip` (https://isdoc.cz/dist/isdoc-schema-6.0.2-20220323.zip, SHA-256
`028e248a39f23e18d2ecdfa41b6d36ef62488221ee48a4b729e47cc09898cfda`, folder `xsd/`). `scripts/validate-pdfs.ps1` checks
their SHA-256 before use:

| File | SHA-256 |
|---|---|
| `isdoc-invoice-6.0.2.xsd` | `fb5de36fe7b5517acb8aa0c7950d91f8e28910e63b8cdcaaf7db0b0f4f0420bb` |
| `isdoc-commondocument-6.0.2.xsd` | `d8cb0e1fba301e247ba580cc955cff5b6a7d2cf161f7a10cacbe8855b63b42e8` |

They are used only by the validation script (the embedded ISDOC of the golden `isdoc-invoice` is validated against
them); they are not part of the LitoPDF packages. They are vendored so the CI does not depend on isdoc.cz being
reachable. The files are stored byte for byte (`-text` in `.gitattributes`).

Licence, as stated in the header of each schema:

```
(c) 2022 MVČR, https://www.mvcr.cz/
(c) 2010-2014 ICT UNIE o.s., http://www.ictu.cz/
(c) 2009 Sdružení pro informační společnost, http://www.spis.cz/

Permission to use, copy, modify and distribute this schema and its
documentation for any purpose and without fee is hereby granted in
perpetuity, provided that the above copyright notice and this paragraph
appear in all copies. The copyright holders make no representation about the
suitability of the schema for any purpose. It is provided "as is" without
expressed or implied warranty.

Neither the name of the SPIS, ICT UNIE, nor the name ISDOC may be used to
endorse or promote products derived from this software without specific
prior written permission.
```

To update: download the new distribution, verify it, copy the schemas here and update the hashes in this file and in
`scripts/validate-pdfs.ps1` (`$IsdocSchemas`).
