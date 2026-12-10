#!/usr/bin/env pwsh
#Requires -Version 7.2
<#
.SYNOPSIS
    Renders the golden documents with poppler, PDFium and pdf.js and compares every page with LitoPDF's own raster (WI-07352).

.DESCRIPTION
    Answers "does the PDF of LitoPDF's own writer look right in real viewers" the same way locally (Windows, Linux, macOS)
    and in CI (job render-compare in .github/workflows/ci.yml). Steps:

      1. Export the golden documents with the own writer (pdf/) and with Skia's SKDocument writer (pdf-skia/), and their
         Skia raster at -Dpi (reference/, LitoPDF.GoldenDocuments images: GenerateImages; heavy documents: first 3 pages).
      2. Render the same pages with three independent renderers, each in a container without network:
           poppler   pdftoppm (Debian package, pinned version)                         ~ Evince, Okular, many Linux viewers
           PDFium    pypdfium2 (pinned with SHA-256)                                    ~ Chrome, Edge
           pdf.js    pdfjs-dist + @napi-rs/canvas in Node (pinned by package-lock.json) ~ Firefox
      3. Compare per renderer and page (scripts/render-compare/python/compare.py, algorithm and tolerances documented there):
           pages    page count, page size in points and renderer warnings/errors
           raster   against the Skia raster of the document (wide tolerance: different rasterizers)
           parity   against the same renderer's drawing of the Skia-writer PDF (tight tolerance: same rasterizer)
      4. Self-test (unless -SkipSelfTest): deliberately broken copies of -SelfTestDocument (a glyph removed or changed, text
         moved 1 pt, a rule removed, a colour swapped, transparency lost, the largest text removed, the largest image
         removed or mirrored) must fail. Every mutation must fail the parity check in every renderer; the visible ones
         (alpha-dropped, largest-text-removed, image-removed, image-mirrored) must also fail the raster check. A mutation that passes means the tolerance has become too loose: the run fails.

    Pins: the container images are built from scripts/render-compare/python and scripts/render-compare/pdfjs (base images by
    digest, Debian packages by exact version, Python packages by SHA-256, npm packages by package-lock.json integrity) and
    tagged by a hash of those folders, so a changed pin rebuilds the image. The network is used only while building them.

    Results in -OutputDir:
      results.md             document x renderer matrix (also appended to $GITHUB_STEP_SUMMARY in CI), failures, self-test
      junit.xml              one test suite per check, one test case per renderer and document (or mutation)
      compare/<renderer>/    expected, actual and diff PNG of every failed page
      selftest/              the broken PDFs, their renderings and their comparison
      pdf/, pdf-skia/, reference/, render/, render-skia/   inputs and renderings

    Exit code 0 when every gating check passes, 1 otherwise.

.PARAMETER OutputDir
    Where everything goes. Default: artifacts/render-compare in the repository (git-ignored). Deleted on every run.

.PARAMETER PdfDir
    Compare the PDF files in this directory instead of exporting the golden documents with the own writer. The file names
    must be golden document names (<name>.pdf): the references are made from the catalog.

.PARAMETER Document
    Only these golden documents (names from `LitoPDF.GoldenDocuments list`). Default: all.

.PARAMETER Dpi
    Resolution of the reference and of the renderings. The tolerances are calibrated at 150 DPI.

.PARAMETER Renderer
    Renderers to run: poppler, pdfium, pdfjs. Default: all three.

.PARAMETER SelfTestDocument
    Golden documents the self-test breaks. Default: leave-request (watermark: colour, transparency, rotated text),
    invoice-request (tables, rules, text) and images (images: missing, mirrored).

.PARAMETER SkipSelfTest
    Do not run the self-test.

.EXAMPLE
    pwsh scripts/render-compare.ps1
.EXAMPLE
    pwsh scripts/render-compare.ps1 -Document small,leave-request -Renderer pdfium
#>
[CmdletBinding()]
param(
    [string] $OutputDir,
    [string] $PdfDir,
    [string[]] $Document = @(),
    [ValidateRange(72, 300)]
    [int] $Dpi = 150,
    [string[]] $Renderer = @('poppler', 'pdfium', 'pdfjs'),
    [string[]] $SelfTestDocument = @('leave-request', 'invoice-request', 'images'),
    [switch] $SkipSelfTest
)

Set-StrictMode -Version 3.0
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false

# Accept "a,b" as well as an array (pwsh -File passes a single string).
function Split-List([string[]] $Values) { @($Values | ForEach-Object { $_ -split '[,\s]+' } | Where-Object { $_ }) }
$Document = Split-List $Document
$Renderer = Split-List $Renderer
$SelfTestDocument = Split-List $SelfTestDocument
foreach ($name in $Renderer) {
    if ($name -notin 'poppler', 'pdfium', 'pdfjs') { throw "Unknown renderer '$name'; use poppler, pdfium or pdfjs." }
}
# Mutations whose damage is visible at a glance: the raster check (against the Skia raster) must catch them too.
$RasterMutations = @('alpha-dropped', 'largest-text-removed', 'image-removed', 'image-mirrored')

$RepoRoot = Split-Path -Parent $PSScriptRoot
$ToolDir = Join-Path $PSScriptRoot 'render-compare'
if (-not $OutputDir) { $OutputDir = Join-Path $RepoRoot 'artifacts/render-compare' }
$OutputDir = [IO.Path]::GetFullPath($OutputDir)
$timings = [ordered]@{}
$clock = [Diagnostics.Stopwatch]::StartNew()

function Write-Step([string] $Text) { Write-Host "==> $Text" -ForegroundColor Cyan }
function Complete-Step([string] $Name) { $timings[$Name] = $clock.Elapsed.TotalSeconds; $clock.Restart() }

# Runs docker with the given arguments and shows its output; throws on a non-zero exit code.
function Invoke-Docker([string[]] $Arguments, [string] $What) {
    & docker @Arguments | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "$What failed (docker exit code $LASTEXITCODE)." }
}

# ---------------------------------------------------------------------------------------------------------
# 1. Output directory, golden documents, references
# ---------------------------------------------------------------------------------------------------------
if ($PdfDir -and [IO.Path]::GetFullPath($PdfDir).StartsWith($OutputDir, [StringComparison]::OrdinalIgnoreCase)) {
    throw "-PdfDir must not be inside -OutputDir ($OutputDir), which is deleted at the start of every run."
}
$marker = Join-Path $OutputDir '.render-compare'
if ((Test-Path $OutputDir) -and (Get-ChildItem -Force $OutputDir | Select-Object -First 1) -and -not (Test-Path $marker)) {
    throw "$OutputDir is not empty and was not created by this script; choose another -OutputDir."
}
if (Test-Path $OutputDir) { Remove-Item -Recurse -Force $OutputDir }
New-Item -ItemType Directory -Force $OutputDir | Out-Null
Set-Content -Path $marker -Value 'Created by scripts/render-compare.ps1; deleted and recreated on every run.'

Write-Step 'Building LitoPDF.GoldenDocuments'
$project = Join-Path $RepoRoot 'Source/LitoPDF.GoldenDocuments'
dotnet build $project -c Release -p:RestoreLockedMode=true -v q -nologo
if ($LASTEXITCODE -ne 0) { throw "Build of LitoPDF.GoldenDocuments failed (exit code $LASTEXITCODE)." }
$golden = Join-Path $project 'bin/Release/net10.0/LitoPDF.GoldenDocuments.dll'
function Invoke-Golden([string[]] $Arguments) {
    dotnet $golden @Arguments | ForEach-Object { Write-Host "    $_" }
    if ($LASTEXITCODE -ne 0) { throw "LitoPDF.GoldenDocuments $($Arguments[0]) failed (exit code $LASTEXITCODE)." }
}

$pdfSkiaDir = Join-Path $OutputDir 'pdf-skia'
$referenceDir = Join-Path $OutputDir 'reference'
if ($PdfDir) {
    $PdfDir = [IO.Path]::GetFullPath($PdfDir)
    $names = @(Get-ChildItem -File -Path $PdfDir -Filter '*.pdf' | ForEach-Object BaseName | Where-Object { -not $Document -or $_ -in $Document })
    if ($names.Count -eq 0) { throw "No PDF files in $PdfDir." }
    Write-Step "Comparing existing PDF files in $PdfDir"
    $Document = $names
}
else {
    $PdfDir = Join-Path $OutputDir 'pdf'
    Write-Step 'Exporting the golden documents with the own writer'
    Invoke-Golden (@('export', $PdfDir) + $Document + @('--writer', 'litopdf'))
}
Write-Step 'Exporting the golden documents with the Skia writer (parity reference)'
Invoke-Golden (@('export', $pdfSkiaDir) + $Document + @('--writer', 'skia'))
Write-Step "Rasterizing the golden documents with Skia at $Dpi DPI (reference)"
Invoke-Golden (@('images', $referenceDir) + $Document + @('--dpi', "$Dpi"))
$pdfs = @(Get-ChildItem -File -Path $PdfDir -Filter '*.pdf' | Sort-Object Name)
Complete-Step 'export and reference'

# ---------------------------------------------------------------------------------------------------------
# 2. Renderer images (built once per content hash of their folder)
# ---------------------------------------------------------------------------------------------------------
Write-Step 'Preparing the renderers'
docker version --format '    Docker {{.Server.Version}} ({{.Server.Os}}/{{.Server.Arch}})'
if ($LASTEXITCODE -ne 0) { throw 'Docker is not available. Start Docker (Docker Desktop on Windows/macOS) and retry.' }

function Get-RendererImage([string] $Name) {
    $context = Join-Path $ToolDir $Name
    $sha = [Security.Cryptography.SHA256]::Create()
    foreach ($file in Get-ChildItem -File -Recurse $context | Sort-Object { [IO.Path]::GetRelativePath($context, $_.FullName).Replace('\', '/') }) {
        $relative = [Text.Encoding]::UTF8.GetBytes([IO.Path]::GetRelativePath($context, $file.FullName).Replace('\', '/') + "`n")
        [void]$sha.TransformBlock($relative, 0, $relative.Length, $null, 0)
        # line endings normalised, so a Windows checkout (CRLF) gives the same tag as Linux
        $content = [Text.Encoding]::UTF8.GetBytes(([IO.File]::ReadAllText($file.FullName)).Replace("`r`n", "`n"))
        [void]$sha.TransformBlock($content, 0, $content.Length, $null, 0)
    }
    [void]$sha.TransformFinalBlock([byte[]]::new(0), 0, 0)
    $tag = "litopdf-render-${Name}:" + [Convert]::ToHexString($sha.Hash).Substring(0, 16).ToLowerInvariant()
    docker image inspect $tag *> $null
    if ($LASTEXITCODE -ne 0) {
        Write-Host "    building $tag"
        Invoke-Docker @('build', '--quiet', '--platform', 'linux/amd64', '--tag', $tag, $context) "docker build of $Name"
    }
    else { Write-Host "    $tag (cached)" }
    $tag
}
$pythonImage = Get-RendererImage 'python'
$pdfjsImage = if ($Renderer -contains 'pdfjs') { Get-RendererImage 'pdfjs' } else { $null }
Complete-Step 'renderer images'

# The renderers run without network, as the host user (Linux: so the bind-mounted output stays writable), read-only.
$userArguments = if ($IsWindows) { @() } else { @('--user', "$(id -u):$(id -g)") }
$sandbox = @('run', '--rm', '--platform', 'linux/amd64', '--network', 'none', '--read-only', '--tmpfs', '/tmp',
    '--cap-drop', 'ALL', '--security-opt', 'no-new-privileges', '-e', 'HOME=/tmp') + $userArguments

function Invoke-Renderers([string] $Pdfs, [string] $Output) {
    foreach ($name in $Renderer) {
        $mounts = @('-v', "${Pdfs}:/in:ro", '-v', "${referenceDir}:/ref:ro", '-v', "${Output}:/out")
        if ($name -eq 'pdfjs') {
            Invoke-Docker ($sandbox + $mounts + @($pdfjsImage, 'node', 'render.mjs', '/in', '/ref', "/out/$name", "$Dpi")) 'pdf.js rendering'
        }
        else {
            Invoke-Docker ($sandbox + $mounts + @($pythonImage, 'python', 'render.py', $name, '/in', '/ref', "/out/$name", "$Dpi")) "$name rendering"
        }
    }
}

function Invoke-Compare([string] $Renders, [string] $Output) {
    $mounts = @('-v', "${referenceDir}:/ref:ro", '-v', "${Renders}:/render:ro", '-v', "$(Join-Path $OutputDir 'render-skia'):/parity:ro", '-v', "${Output}:/out")
    Invoke-Docker ($sandbox + $mounts + @($pythonImage, 'python', 'compare.py', '/ref', '/render', '/parity', '/out', "$Dpi") + $Renderer) 'comparison'
    (Get-Content -Raw (Join-Path $Output 'results.json') | ConvertFrom-Json).results
}

# ---------------------------------------------------------------------------------------------------------
# 3. Rendering and comparison
# ---------------------------------------------------------------------------------------------------------
$renderDir = Join-Path $OutputDir 'render'
$renderSkiaDir = Join-Path $OutputDir 'render-skia'
$compareDir = Join-Path $OutputDir 'compare'
foreach ($directory in $renderDir, $renderSkiaDir, $compareDir) { New-Item -ItemType Directory -Force $directory | Out-Null }

Write-Step "Rendering $($pdfs.Count) document(s) with $($Renderer -join ', ')"
Invoke-Renderers $PdfDir $renderDir
Write-Step 'Rendering the Skia-writer PDFs (parity reference)'
Invoke-Renderers $pdfSkiaDir $renderSkiaDir
Complete-Step 'rendering'
Write-Step 'Comparing'
$results = @(Invoke-Compare $renderDir $compareDir)
$versions = [ordered]@{}
foreach ($name in $Renderer) { $versions[$name] = (Get-Content -Raw (Join-Path $renderDir "$name/version.txt")).Trim() }
Complete-Step 'comparison'

# ---------------------------------------------------------------------------------------------------------
# 4. Self-test: broken PDFs must fail
# ---------------------------------------------------------------------------------------------------------
$selfTest = [Collections.Generic.List[object]]::new()
# with -Document the self-test breaks only the self-test documents that are among the compared ones
$missingSelfTest = @($SelfTestDocument | Where-Object { -not (Test-Path (Join-Path $PdfDir "$_.pdf")) })
if (-not $SkipSelfTest -and $missingSelfTest.Count) {
    Write-Warning "Self-test without $($missingSelfTest -join ', '): not among the compared documents."
    $SelfTestDocument = @($SelfTestDocument | Where-Object { $_ -notin $missingSelfTest })
    if ($SelfTestDocument.Count -eq 0) { $SkipSelfTest = [switch]$true }
}
if (-not $SkipSelfTest) {
    Write-Step "Self-test: breaking $($SelfTestDocument -join ', ')"
    $selfDir = Join-Path $OutputDir 'selftest'
    $selfPdf = Join-Path $selfDir 'pdf'
    foreach ($directory in $selfPdf, (Join-Path $selfDir 'render'), (Join-Path $selfDir 'compare')) { New-Item -ItemType Directory -Force $directory | Out-Null }
    $mutationLog = foreach ($name in $SelfTestDocument) {
        $source = Join-Path $PdfDir "$name.pdf"
        if (-not (Test-Path $source)) { throw "Self-test document '$name' is not among the compared documents; pass -SelfTestDocument or -SkipSelfTest." }
        $out = & docker @($sandbox + @('-v', "${PdfDir}:/in:ro", '-v', "${selfPdf}:/out", $pythonImage, 'python', 'mutate.py', "/in/$name.pdf", '/out'))
        if ($LASTEXITCODE -ne 0) { throw "Mutating $name failed (docker exit code $LASTEXITCODE)." }
        $out | ForEach-Object { $parts = $_ -split "`t", 2; [pscustomobject]@{ Document = $name; Mutation = $parts[0]; Detail = $parts[1] } }
    }
    Invoke-Renderers $selfPdf (Join-Path $selfDir 'render')
    $selfResults = @(Invoke-Compare (Join-Path $selfDir 'render') (Join-Path $selfDir 'compare'))
    foreach ($mutation in $mutationLog | Where-Object { $_.Detail -notlike 'skipped*' }) {
        $id = "$($mutation.Document)~$($mutation.Mutation)"
        foreach ($name in $Renderer) {
            $own = @($selfResults | Where-Object { $_.document -eq $id -and $_.renderer -eq $name })
            $caught = @{}
            foreach ($check in 'pages', 'raster', 'parity') { $caught[$check] = [bool]@($own | Where-Object { $_.check -eq $check -and $_.status -ne 'pass' }).Count }
            $needRaster = $RasterMutations -contains $mutation.Mutation
            $ok = $caught['parity'] -and (-not $needRaster -or $caught['raster'] -or $caught['pages'])
            $worst = { param($check) ($own | Where-Object { $_.check -eq $check -and $_.PSObject.Properties['blob'] } | Sort-Object blob -Descending | ForEach-Object { if ($_.PSObject.Properties['blob']) { "blob $($_.blob), $(([double]$_.share * 100).ToString('0.000', [Globalization.CultureInfo]::InvariantCulture)) %" } } | Select-Object -First 1) }
            $selfTest.Add([pscustomobject]@{
                    Mutation = $id; Renderer = $name; Detail = $mutation.Detail; Raster = $caught['raster'] -or $caught['pages']; Parity = $caught['parity']
                    NeedRaster = $needRaster; Ok = $ok; RasterMetric = (& $worst 'raster'); ParityMetric = (& $worst 'parity')
                })
        }
    }
    foreach ($skipped in $mutationLog | Where-Object { $_.Detail -like 'skipped*' }) { Write-Host "    $($skipped.Document) $($skipped.Mutation): $($skipped.Detail)" }
    Complete-Step 'self-test'
}

# ---------------------------------------------------------------------------------------------------------
# 5. Reports
# ---------------------------------------------------------------------------------------------------------
$failures = @($results | Where-Object { $_.status -ne 'pass' })
$selfTestFailures = @($selfTest | Where-Object { -not $_.Ok })
$documents = @($pdfs | ForEach-Object BaseName)

$Invariant = [Globalization.CultureInfo]::InvariantCulture
function Format-Share($value) { if ($null -eq $value) { '-' } else { ($value * 100).ToString('0.000', $Invariant) + ' %' } }
function Get-Worst([object[]] $Rows, [string] $Check) {
    $rows = @($Rows | Where-Object { $_.check -eq $Check -and $_.PSObject.Properties['share'] -and $null -ne $_.share })
    if ($rows.Count -eq 0) { return $null }
    [pscustomobject]@{ Share = ($rows | Measure-Object share -Maximum).Maximum; Blob = ($rows | Measure-Object blob -Maximum).Maximum }
}

$md = [Text.StringBuilder]::new()
[void]$md.AppendLine('## Rendering comparison of the golden documents').AppendLine()
[void]$md.AppendLine("Renderers: $(($versions.Values) -join '; '). Resolution $Dpi DPI; heavy documents: first 3 pages.").AppendLine()
$verdict = if ($failures.Count -eq 0 -and $selfTestFailures.Count -eq 0) { 'all checks pass' } else { "**$($failures.Count) failed check(s), $($selfTestFailures.Count) self-test miss(es)**" }
[void]$md.AppendLine("Result: $verdict. Cell: raster check (against the Skia raster) / parity check (against the same renderer's drawing of the Skia-writer PDF), each the largest share of differing pixels of the document's pages and the largest blob.").AppendLine()
[void]$md.AppendLine("| Document | $($Renderer -join ' | ') |")
[void]$md.AppendLine("|---|$(($Renderer | ForEach-Object { '---' }) -join '|')|")
foreach ($name in $documents) {
    $cells = foreach ($r in $Renderer) {
        $rows = @($results | Where-Object { $_.document -eq $name -and $_.renderer -eq $r })
        $raster = Get-Worst $rows 'raster'
        $parity = Get-Worst $rows 'parity'
        $status = if ($rows.Count -eq 0) { '**MISSING**' } elseif (@($rows | Where-Object status -ne 'pass').Count) { '**FAIL**' } else { 'pass' }
        $metrics = "$(Format-Share $raster.Share) b$($raster.Blob) / $(Format-Share $parity.Share) b$($parity.Blob)"
        "$status $metrics"
    }
    [void]$md.AppendLine("| $name | $($cells -join ' | ') |")
}
if ($failures.Count -gt 0) {
    [void]$md.AppendLine().AppendLine('| Document | Renderer | Check | Detail | Diff |').AppendLine('|---|---|---|---|---|')
    foreach ($f in $failures) {
        $diff = if ($f.PSObject.Properties['diff'] -and $f.diff) { "compare/$($f.diff)" } else { '' }
        [void]$md.AppendLine("| $($f.document) | $($f.renderer) | $($f.check) | $($f.detail -replace '\|', '/') | $diff |")
    }
}
if (-not $SkipSelfTest) {
    [void]$md.AppendLine().AppendLine('### Self-test: deliberately broken PDFs must fail').AppendLine()
    [void]$md.AppendLine("Every mutation must fail the parity check in every renderer; the visible ones ($($RasterMutations -join ', ')) must also fail the raster check. " +
        "Cell: raster / parity (caught or passed), with the blob size and share of the worst page.").AppendLine()
    [void]$md.AppendLine("| Mutation | $($Renderer -join ' | ') | What was changed |")
    [void]$md.AppendLine("|---|$(($Renderer | ForEach-Object { '---' }) -join '|')|---|")
    foreach ($group in $selfTest | Group-Object Mutation) {
        $cells = foreach ($r in $Renderer) {
            $row = $group.Group | Where-Object Renderer -eq $r
            $raster = if ($row.Raster) { 'caught' } elseif ($row.NeedRaster) { '**MISSED**' } else { 'passed' }
            $parity = if ($row.Parity) { 'caught' } else { '**MISSED**' }
            "$raster ($($row.RasterMetric)) / $parity ($($row.ParityMetric))"
        }
        [void]$md.AppendLine("| $($group.Name) | $($cells -join ' | ') | $($group.Group[0].Detail -replace '\|', '/') |")
    }
}
[void]$md.AppendLine().AppendLine("Timing: $(($timings.GetEnumerator() | ForEach-Object { "$($_.Key) $([Math]::Round($_.Value)) s" }) -join ', ').")
$utf8 = [Text.UTF8Encoding]::new($false)
[IO.File]::WriteAllText((Join-Path $OutputDir 'results.md'), $md.ToString(), $utf8)

# JUnit: one suite per check (pages, raster, parity, self-test), one case per renderer and document.
$junit = [xml]'<?xml version="1.0" encoding="utf-8"?><testsuites name="render-compare"/>'
function Add-Suite([string] $Name, [object[]] $Cases) {
    $suite = $junit.DocumentElement.AppendChild($junit.CreateElement('testsuite'))
    $suite.SetAttribute('name', $Name)
    $suite.SetAttribute('tests', $Cases.Count)
    $suite.SetAttribute('failures', @($Cases | Where-Object { -not $_.Ok }).Count)
    foreach ($c in $Cases) {
        $case = $suite.AppendChild($junit.CreateElement('testcase'))
        $case.SetAttribute('classname', $Name)
        $case.SetAttribute('name', $c.Name)
        if (-not $c.Ok) { $case.AppendChild($junit.CreateElement('failure')).SetAttribute('message', $c.Detail) }
        $case.AppendChild($junit.CreateElement('system-out')).InnerText = $c.Detail
    }
}
foreach ($check in 'pages', 'raster', 'parity') {
    $cases = foreach ($group in $results | Where-Object check -eq $check | Group-Object renderer, document) {
        $bad = @($group.Group | Where-Object status -ne 'pass')
        [pscustomobject]@{ Name = "$($group.Group[0].renderer)/$($group.Group[0].document)"; Ok = $bad.Count -eq 0
            Detail = (($(if ($bad.Count) { $bad } else { $group.Group }) | ForEach-Object detail) -join '; ') }
    }
    Add-Suite $check @($cases)
}
if (-not $SkipSelfTest) {
    Add-Suite 'self-test' @($selfTest | ForEach-Object { [pscustomobject]@{ Name = "$($_.Renderer)/$($_.Mutation)"; Ok = $_.Ok
                Detail = "$($_.Detail); raster $(if ($_.Raster) { 'caught' } else { 'passed' }) ($($_.RasterMetric)), parity $(if ($_.Parity) { 'caught' } else { 'passed' }) ($($_.ParityMetric))" } })
}
$junit.Save((Join-Path $OutputDir 'junit.xml'))

if ($env:GITHUB_STEP_SUMMARY) { Add-Content -Path $env:GITHUB_STEP_SUMMARY -Value $md.ToString() -Encoding utf8 }
Write-Host
Write-Host $md.ToString()
Write-Host "Reports: $OutputDir"

foreach ($f in $failures) {
    $message = "$($f.renderer) $($f.document) $($f.check): $($f.detail)"
    if ($env:GITHUB_ACTIONS -eq 'true') { Write-Host "::error title=Rendering comparison::$message" } else { Write-Host "FAIL $message" -ForegroundColor Red }
}
foreach ($s in $selfTestFailures) {
    $message = "self-test $($s.Renderer) $($s.Mutation): the broken PDF passed ($($s.Detail)); the tolerance is too loose"
    if ($env:GITHUB_ACTIONS -eq 'true') { Write-Host "::error title=Rendering comparison self-test::$message" } else { Write-Host "FAIL $message" -ForegroundColor Red }
}
exit $(if ($failures.Count -eq 0 -and $selfTestFailures.Count -eq 0) { 0 } else { 1 })
