# LitoPDF.RegressionTests

Regression tests over the golden documents of `LitoPDF.GoldenDocuments` (WI-07351). Every document in
`GoldenCatalog.All` is a test case of three fixtures (category `Regression`; heavy documents also `Slow`):

| Fixture | What it checks |
|---|---|
| `VisualRegressionTests` | Pages rendered with `GenerateImages` at 96 DPI equal the baseline PNGs of the current platform (heavy documents: first 3 pages). |
| `StructureTests` | PDF read with PdfPig: page count and size, text on every page, extracted text equals the source text incl. diacritics, fonts embedded, no text off the page, link annotations, footer `Strana X z Y` on every page. |
| `DeterminismTests` | Two generations of a document give identical bytes. |

## Baselines

`Baselines/<platform>/<document>/page-NNN.png`, platform `windows` or `linux`. Text is rasterized differently on
Windows (DirectWrite) and Linux (FreeType), so each platform has its own set; on the same platform the output is
pixel-identical.

Tolerance (`Infrastructure/ImageComparison.cs`): a pixel differs when a channel differs by more than **64**/255; a page
matches with at most **0.002 %** differing pixels (about 17 px of an A4 page). One changed letter is about 33 px;
Windows vs. Linux about 750–1 100 px per page.

On a mismatch the test writes `<document>.page-NNN.actual.png`, `.expected.png` and `.diff.png` (red = differing,
orange = under the threshold) to `RegressionResults/<platform>/<document>/` in the test output folder and attaches them
to the test, so `dotnet test --results-directory TestResults --logger trx` copies them into `TestResults/` (uploaded by CI).
A missing baseline fails the test and saves the rendered pages the same way.

### Updating the baselines

After an intended change of the output, update **both** platforms, review the PNGs and commit them:

```powershell
# Windows, from Source/
$env:LITOPDF_UPDATE_BASELINES = '1'
dotnet test LitoPDF.RegressionTests -c Release --filter "FullyQualifiedName~VisualRegression"
Remove-Item Env:LITOPDF_UPDATE_BASELINES
```

```shell
# Linux, in the SDK container; the sources are copied inside so bin/obj and lock files of the checkout stay untouched
docker run --rm -v "<repo>:/src:ro" -v "<repo>/Source/LitoPDF.RegressionTests/Baselines:/out" \
  mcr.microsoft.com/dotnet/sdk:10.0 sh -c '
    mkdir /work && cd /src && tar --exclude="*/bin" --exclude="*/obj" -cf - Source | tar -xf - -C /work &&
    cd /work/Source && dotnet restore LitoPDF.sln --locked-mode &&
    LITOPDF_UPDATE_BASELINES=1 dotnet test LitoPDF.RegressionTests -c Release --filter "FullyQualifiedName~VisualRegression" &&
    rm -rf /out/linux && cp -r LitoPDF.RegressionTests/Baselines/linux /out/linux'
```

The rendered pages of a failed CI run (`*.actual.png` in the uploaded `test-results-<os>` artifact) can also serve as
new baselines once reviewed.
