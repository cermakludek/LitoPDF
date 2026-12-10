#!/usr/bin/env pwsh
#Requires -Version 7.2
<#
.SYNOPSIS
    Exports the golden documents and checks them with external PDF validators (WI-07351).

.DESCRIPTION
    Runs the same checks locally (Windows, Linux, macOS) and in CI (job validate-pdf in
    .github/workflows/ci.yml). Every validator runs in a Docker container from a pinned image, so the
    versions are identical everywhere:

      qpdf --check            structure and stream encoding           gating
      qpdf --show-encryption  encrypted files: AES-256 revision 6     gating (files named <name>.password-<user password>.pdf
                              are opened with that password by qpdf and pdfcpu)
      pdfcpu validate relaxed ISO 32000 conformance                   gating
      pdfcpu validate strict  ISO 32000 conformance incl. versions    gating (switch -PdfcpuStrictGating)
      veraPDF                 PDF/A-2b, 2u, 2a, 3b, 3u, 3a, PDF/UA-1  gating (switch -VeraPdfGatingProfiles)
      Mustang                 Factur-X / ZUGFeRD (PDF/A-3, CII XML      gating, every PDF with factur-x.xml / xrechnung.xml
                              schema + Schematron, fx: XMP)
      ISDOC XSD               embedded invoice.isdoc vs. ISDOC 6.0.2    gating, every PDF with invoice.isdoc

    pdfcpu strict mode does not know that PDF/A-3 (ISO 19005-3 annex E) adds /AFRelationship to PDF 1.7. When that is its
    only complaint ($PdfcpuStrictKnown), strict mode checks a copy with the key renamed (same length, offsets unchanged),
    so the rest of the file is still checked and gates. The e-invoice checks read the PDF/A-3a export (the golden
    e-invoices are PDF/A-3a + PDF/UA-1 by default) and the PDF/A-3u export (suffix -pdfa3u). The ISDOC XSDs are vendored
    in scripts/validators/isdoc; the Mustang jar is downloaded once (CI caches the tool directory, keyed by this script).

    The golden documents are exported once without a PDF/A declaration (pdf/: qpdf, pdfcpu) and once per PDF/A level
    (pdf-a/2b, 2u, 2a, 3b, 3u, 3a: each checked by the veraPDF profile of its own level; qpdf and pdfcpu also check
    pdf-a/3u and pdf-a/3a). A file declares exactly one PDF/A part and level, so it is checked only against that profile.
    The level A exports are tagged and declare PDF/UA-1 as well (--conformance pdfa2a,pdfua1 and pdfa3a,pdfua1, WI-07356);
    the PDF/UA-1 profile checks pdf-a/3a.

    qpdf and pdfcpu are the projects' Linux x86_64 release binaries, downloaded once into the tool cache,
    verified against the SHA-256 pinned below and run inside a pinned Debian image without network.
    veraPDF runs from its official image, pinned by digest. The PDF/A "u" profiles and PDF/UA-1 also check
    that every font has a ToUnicode mapping (ISO 19005-2 6.2.11.7), so text extraction is covered too.

    Results in -OutputDir:
      results.md             document x check matrix (also appended to $GITHUB_STEP_SUMMARY in CI)
      junit.xml              one test suite per check, one test case per document
      verapdf-rules.md       failed veraPDF rules aggregated over the documents
      pdf/, pdf-a/<level>/   the exported documents, without and with each PDF/A level
      qpdf/, pdfcpu-*/       raw output of each run, one file per document
      verapdf/               raw veraPDF XML reports, one per profile

    Exit code 0 when every gating check passes, 1 otherwise.

.PARAMETER OutputDir
    Where the documents and reports go. Default: artifacts/pdf-validation in the repository (git-ignored).

.PARAMETER PdfDir
    Validate the PDF files in this directory instead of exporting the golden documents; every check, every veraPDF
    profile included, reads this directory (pass -VeraPdfGatingProfiles '' for files that are not PDF/A).

.PARAMETER Document
    Export only these golden documents (names from `LitoPDF.GoldenDocuments list`). Default: all.

.PARAMETER VeraPdfGatingProfiles
    GATING SWITCH for veraPDF: the profiles every document must pass. Default '2b','2u','2a','3b','3u','3a','ua1'
    (PDF/A, WI-07355; level A and PDF/UA-1, WI-07356).

.PARAMETER PdfcpuStrictGating
    Make pdfcpu strict mode gating; on by default (LitoPDF's writer writes %PDF-1.7). Turn it off with
    -PdfcpuStrictGating:$false for SkiaSharp output, which writes a %PDF-1.4 header while using /Tabs (a PDF 1.5 key).

.PARAMETER ToolCache
    Where the downloaded validator binaries are kept. Default: artifacts/validator-tools (git-ignored).

.EXAMPLE
    pwsh scripts/validate-pdfs.ps1
.EXAMPLE
    pwsh scripts/validate-pdfs.ps1 -Document small,acceptance-protocol
#>
[CmdletBinding()]
param(
    [string] $OutputDir,
    [string] $PdfDir,
    [string[]] $Document = @(),
    # GATING SWITCH (veraPDF): PDF/A since WI-07355; level A and PDF/UA-1 since WI-07356.
    [string[]] $VeraPdfGatingProfiles = @('2b', '2u', '2a', '3b', '3u', '3a', 'ua1'),
    [switch] $PdfcpuStrictGating = $true,
    [string] $ToolCache
)

Set-StrictMode -Version 3.0
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false

# ---------------------------------------------------------------------------------------------------------
# Pinned tools. Update a version together with its checksum or digest (and the sources log).
# ---------------------------------------------------------------------------------------------------------
$BaseImage = 'debian:trixie-slim@sha256:8aa5a7bf5a1955bddbe7d74fcdd0b91ab30e74362a8b73af672b0481b35b44a0'
$VeraPdfImage = 'verapdf/cli:v1.30.4@sha256:33c75662a7e35b4984b1debb67b6be92aaa7831137d3b78f555f67662f8e2733'
$Qpdf = @{
    Name    = 'qpdf-12.4.3'
    Url     = 'https://github.com/qpdf/qpdf/releases/download/v12.4.3/qpdf-12.4.3-bin-linux-x86_64.zip'
    Sha256  = '03de273657212297dd27d1c7d827e30b181a96dac7f0ce8466f20b38455c1781'
    Archive = 'qpdf-12.4.3-bin-linux-x86_64.zip'
}
$Pdfcpu = @{
    Name    = 'pdfcpu-0.16.4'
    Url     = 'https://github.com/pdfcpu/pdfcpu/releases/download/v0.16.4/pdfcpu_0.16.4_Linux_x86_64.tar.xz'
    Sha256  = '3271fdd66f4ec32f5a6282f85630f83b92e98d4db7e407cc0f56d9b543f63ecd'
    Archive = 'pdfcpu_0.16.4_Linux_x86_64.tar.xz'
}
# E-invoices (WI-07357): Mustang (Apache-2.0) validates Factur-X / ZUGFeRD PDFs (PDF/A-3 with its bundled veraPDF, the
# embedded CII XML against the XSD and the EN 16931 / Factur-X Schematron, the fx: XMP metadata); it runs from the
# Maven Central jar in a pinned Java image without network. The embedded ISDOC XML is checked against the ISDOC 6.0.2
# XSD (vendored from the official distribution) by .NET's XSD 1.0 validator in this script.
$JavaImage = 'eclipse-temurin:21-jre@sha256:deee19a121792ea973a52def16ed7c845f981a594df0d6a2720023b0d1ea256b'
$Mustang = @{
    Name    = 'mustang-cli-2.27.0'
    Url     = 'https://repo1.maven.org/maven2/org/mustangproject/Mustang-CLI/2.27.0/Mustang-CLI-2.27.0.jar'
    Sha256  = 'b1e6b4acc5ff0ea9458d3c57f21291f2614560a10e9ac9bb47df826b5b7641b0'
    Archive = 'Mustang-CLI-2.27.0.jar'
}
# The ISDOC schemas are vendored in scripts/validators/isdoc (their licence allows redistribution with the notice, see
# NOTICE.md there), so CI does not depend on isdoc.cz; the files are checked against these SHA-256 before use.
$IsdocSchemaDir = Join-Path $PSScriptRoot 'validators/isdoc'
$IsdocSchemas = @{
    'isdoc-invoice-6.0.2.xsd'        = 'fb5de36fe7b5517acb8aa0c7950d91f8e28910e63b8cdcaaf7db0b0f4f0420bb'
    'isdoc-commondocument-6.0.2.xsd' = 'd8cb0e1fba301e247ba580cc955cff5b6a7d2cf161f7a10cacbe8855b63b42e8'
}
# The golden e-invoices and the check each must get; a golden e-invoice whose XML is not found fails that check.
$GoldenEInvoices = @{ 'factur-x-invoice' = 'mustang'; 'isdoc-invoice' = 'isdoc-xsd' }
# pdfcpu strict failures that are wrong for PDF/A-3: ISO 19005-3 annex E adds /AFRelationship to PDF 1.7 (and a PDF/A-3
# file must declare %PDF-1.n, 6.1.2), while pdfcpu's strict mode knows the key only from PDF 2.0. On such a failure strict
# mode checks a copy with the key renamed to a name of the same length (offsets stay valid), and that result gates.
$PdfcpuStrictKnown = @(@{ Pattern = 'entry=AFRelationship: unsupported in version 1.7'; From = '/AFRelationship'; To = '/XFRelationship' })
# veraPDF profiles checked on every document (flavour ids of the veraPDF CLI).
$VeraPdfProfiles = [ordered]@{
    '2b'  = 'PDF/A-2b'
    '2u'  = 'PDF/A-2u'
    '2a'  = 'PDF/A-2a'
    '3b'  = 'PDF/A-3b'
    '3u'  = 'PDF/A-3u'
    '3a'  = 'PDF/A-3a'
    'ua1' = 'PDF/UA-1'
}
# The PDF/A profiles; the golden documents are exported once per level (LitoPDF.GoldenDocuments --conformance pdfa<level>).
$PdfAProfiles = @('2b', '2u', '2a', '3b', '3u', '3a')

# Accept "2b,2u" as well as an array (pwsh -File passes a single string).
$Document = @($Document | ForEach-Object { $_ -split '[,\s]+' } | Where-Object { $_ })
$VeraPdfGatingProfiles = @($VeraPdfGatingProfiles | ForEach-Object { $_ -split '[,\s]+' } | Where-Object { $_ })
foreach ($veraProfile in $VeraPdfGatingProfiles) {
    if (-not $VeraPdfProfiles.Contains($veraProfile)) { throw "Unknown veraPDF profile '$veraProfile'; use one of $($VeraPdfProfiles.Keys -join ', ')." }
}

$RepoRoot = Split-Path -Parent $PSScriptRoot
if (-not $OutputDir) { $OutputDir = Join-Path $RepoRoot 'artifacts/pdf-validation' }
if (-not $ToolCache) { $ToolCache = Join-Path $RepoRoot 'artifacts/validator-tools' }
$OutputDir = [IO.Path]::GetFullPath($OutputDir)
$ToolCache = [IO.Path]::GetFullPath($ToolCache)

function Write-Step([string] $Text) { Write-Host "==> $Text" -ForegroundColor Cyan }

# Runs docker with the given arguments; stdout and stderr are decoded as UTF-8 and saved to files.
function Invoke-Docker {
    param([string[]] $Arguments, [string] $StdoutFile, [string] $StderrFile)
    $info = [Diagnostics.ProcessStartInfo]::new('docker')
    foreach ($argument in $Arguments) { $info.ArgumentList.Add($argument) }
    $info.RedirectStandardOutput = $true
    $info.RedirectStandardError = $true
    $info.StandardOutputEncoding = [Text.Encoding]::UTF8
    $info.StandardErrorEncoding = [Text.Encoding]::UTF8
    $info.UseShellExecute = $false
    $process = [Diagnostics.Process]::Start($info)
    $stdout = $process.StandardOutput.ReadToEndAsync()
    $stderr = $process.StandardError.ReadToEndAsync()
    $process.WaitForExit()
    $utf8 = [Text.UTF8Encoding]::new($false)
    if ($StdoutFile) { [IO.File]::WriteAllText($StdoutFile, $stdout.Result, $utf8) }
    if ($StderrFile) { [IO.File]::WriteAllText($StderrFile, $stderr.Result, $utf8) }
    [pscustomobject]@{ ExitCode = $process.ExitCode; Stdout = $stdout.Result; Stderr = $stderr.Result }
}

function Get-VerifiedTool([hashtable] $Tool) {
    $directory = Join-Path $ToolCache $Tool.Name
    $archive = Join-Path $ToolCache $Tool.Archive
    if (-not (Test-Path $archive)) {
        Write-Host "    downloading $($Tool.Url)"
        $partial = "$archive.partial"
        Invoke-WebRequest -Uri $Tool.Url -OutFile $partial -UseBasicParsing
        Move-Item -Force $partial $archive
    }
    $hash = (Get-FileHash -Algorithm SHA256 $archive).Hash.ToLowerInvariant()
    if ($hash -ne $Tool.Sha256) {
        Remove-Item -Force $archive
        throw "SHA-256 mismatch for $($Tool.Archive): expected $($Tool.Sha256), got $hash. The archive was deleted."
    }
    if (-not (Test-Path (Join-Path $directory '.verified'))) {
        if (Test-Path $directory) { Remove-Item -Recurse -Force $directory }
        New-Item -ItemType Directory -Force $directory | Out-Null
        if ($Tool.Archive.EndsWith('.jar')) {
            Copy-Item $archive (Join-Path $directory $Tool.Archive)
        }
        elseif ($Tool.Archive.EndsWith('.zip')) {
            Expand-Archive -Path $archive -DestinationPath $directory
        }
        else {
            tar -xJf $archive -C $directory
            if ($LASTEXITCODE -ne 0) { throw "tar failed to extract $archive (it needs xz support: install xz-utils on Linux)." }
        }
        Repair-SymlinkPlaceholders $directory
        if (-not $IsWindows) {
            Get-ChildItem -Recurse -File $directory | ForEach-Object { chmod 'a+rx' $_.FullName }
        }
        Set-Content -Path (Join-Path $directory '.verified') -Value $Tool.Sha256
    }
    $directory
}

# Expand-Archive writes a symbolic link of the zip as a small text file holding the link target
# (qpdf ships lib/libqpdf.so.30 -> libqpdf.so.30.4.3). Replace such placeholders with a copy of the target.
function Repair-SymlinkPlaceholders([string] $Directory) {
    Get-ChildItem -Recurse -File $Directory | Where-Object Length -lt 256 | ForEach-Object {
        $target = (Get-Content -Raw $_.FullName).Trim()
        if ($target -match '^[\w.+-]+$') {
            $targetPath = Join-Path $_.DirectoryName $target
            if (Test-Path -PathType Leaf $targetPath) { Copy-Item -Force $targetPath $_.FullName }
        }
    }
}

$results = [Collections.Generic.List[object]]::new()
function Add-Result([string] $Check, [string] $Doc, [bool] $Gating, [string] $Status, [string] $Detail, [string] $Log) {
    $results.Add([pscustomobject]@{ Check = $Check; Document = $Doc; Gating = $Gating; Status = $Status; Detail = $Detail; Log = $Log })
}

# ---------------------------------------------------------------------------------------------------------
# 1. Golden documents
# ---------------------------------------------------------------------------------------------------------
# The output directory is recreated on every run; refuse to delete a directory this script did not create.
if ($PdfDir -and [IO.Path]::GetFullPath($PdfDir).StartsWith($OutputDir, [StringComparison]::OrdinalIgnoreCase)) {
    throw "-PdfDir must not be inside -OutputDir ($OutputDir), which is deleted at the start of every run."
}
$marker = Join-Path $OutputDir '.pdf-validation'
if ((Test-Path $OutputDir) -and (Get-ChildItem -Force $OutputDir | Select-Object -First 1) -and -not (Test-Path $marker)) {
    throw "$OutputDir is not empty and was not created by this script; choose another -OutputDir."
}
if (Test-Path $OutputDir) { Remove-Item -Recurse -Force $OutputDir }
New-Item -ItemType Directory -Force $OutputDir | Out-Null
Set-Content -Path $marker -Value 'Created by scripts/validate-pdfs.ps1; deleted and recreated on every run.'

# Which directory each check reads. The golden documents are exported once without a PDF/A declaration (pdf/,
# checked by qpdf and pdfcpu) and once per PDF/A level (pdf-a/<level>/, each checked
# by the veraPDF profile of its own level, since a file declaring PDF/A-2u is not a PDF/A-3u file); qpdf and pdfcpu
# check the PDF/A-3u export as well. With -PdfDir every check reads that directory.
$structureSets = [ordered]@{}                # check-name suffix -> directory
$veraSources = @{}                           # veraPDF profile -> directory
if ($PdfDir) {
    $PdfDir = [IO.Path]::GetFullPath($PdfDir)
    Write-Step "Validating existing PDF files in $PdfDir"
    $structureSets[''] = $PdfDir
    foreach ($veraProfile in $VeraPdfProfiles.Keys) { $veraSources[$veraProfile] = $PdfDir }
}
else {
    $PdfDir = Join-Path $OutputDir 'pdf'
    $project = Join-Path $RepoRoot 'Source/LitoPDF.GoldenDocuments'
    $exports = [ordered]@{ $PdfDir = 'none' }
    # level A is tagged; its exports declare PDF/UA-1 too, so one file is checked against both standards
    foreach ($level in $PdfAProfiles) { $exports[(Join-Path $OutputDir "pdf-a/$level")] = if ($level.EndsWith('a')) { "pdfa$level,pdfua1" } else { "pdfa$level" } }
    $build = @()
    foreach ($directory in $exports.Keys) {
        Write-Step "Exporting the golden documents (conformance $($exports[$directory]))"
        dotnet run -c Release -p:RestoreLockedMode=true --project $project @build -- export $directory @Document --conformance $exports[$directory]
        if ($LASTEXITCODE -ne 0) { throw "Export of the golden documents failed (exit code $LASTEXITCODE)." }
        $build = @('--no-build')
    }
    $structureSets[''] = $PdfDir
    $structureSets['-pdfa3u'] = Join-Path $OutputDir 'pdf-a/3u'
    $structureSets['-pdfa3a'] = Join-Path $OutputDir 'pdf-a/3a'
    foreach ($veraProfile in $VeraPdfProfiles.Keys) {
        $veraSources[$veraProfile] = if ($PdfAProfiles -contains $veraProfile) { Join-Path $OutputDir "pdf-a/$veraProfile" }
            elseif ($veraProfile -eq 'ua1') { Join-Path $OutputDir 'pdf-a/3a' } else { $PdfDir }
    }
}
$pdfs = @(Get-ChildItem -File -Path $PdfDir -Filter '*.pdf' | Sort-Object Name)
if ($pdfs.Count -eq 0) { throw "No PDF files in $PdfDir." }

# ---------------------------------------------------------------------------------------------------------
# 2. Tools
# ---------------------------------------------------------------------------------------------------------
Write-Step 'Preparing the validators'
docker version --format '    Docker {{.Server.Version}} ({{.Server.Os}}/{{.Server.Arch}})'
if ($LASTEXITCODE -ne 0) { throw 'Docker is not available. Start Docker (Docker Desktop on Windows/macOS) and retry.' }
foreach ($image in $BaseImage, $VeraPdfImage, $JavaImage) {
    docker pull --quiet --platform linux/amd64 $image | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "docker pull $image failed." }
    Write-Host "    $image"
}
New-Item -ItemType Directory -Force $ToolCache | Out-Null
$qpdfDir = Get-VerifiedTool $Qpdf
$pdfcpuDir = Get-VerifiedTool $Pdfcpu
$mustangDir = Get-VerifiedTool $Mustang
foreach ($schema in $IsdocSchemas.Keys) {
    $hash = (Get-FileHash -Algorithm SHA256 (Join-Path $IsdocSchemaDir $schema)).Hash.ToLowerInvariant()
    if ($hash -ne $IsdocSchemas[$schema]) { throw "SHA-256 mismatch for the vendored $schema`: expected $($IsdocSchemas[$schema]), got $hash." }
}
$pdfcpuBinary = '/tools/pdfcpu/' + (Get-ChildItem -Recurse -File -Path $pdfcpuDir -Filter 'pdfcpu' | Select-Object -First 1 |
        ForEach-Object { [IO.Path]::GetRelativePath($pdfcpuDir, $_.FullName).Replace('\', '/') })

# The binaries and images are linux/amd64; on arm64 hosts Docker emulates them. Each run sees one directory as /pdf.
function Get-Sandbox([string] $Directory) { @('run', '--rm', '--platform', 'linux/amd64', '--network', 'none', '-v', "${Directory}:/pdf:ro") }
function Get-ToolRun([string] $Directory) {
    (Get-Sandbox $Directory) + @('-v', "${qpdfDir}:/tools/qpdf:ro", '-v', "${pdfcpuDir}:/tools/pdfcpu:ro",
        '-e', 'LD_LIBRARY_PATH=/tools/qpdf/lib', $BaseImage)
}
$toolRun = Get-ToolRun $PdfDir
$qpdfVersion = (Invoke-Docker ($toolRun + @('/tools/qpdf/bin/qpdf', '--version'))).Stdout.Split("`n")[0].Trim()
$pdfcpuVersion = (((Invoke-Docker ($toolRun + @($pdfcpuBinary, 'version', '-c', 'disable'))).Stdout.Split("`n") |
        Where-Object { $_ -match 'version' } | Select-Object -First 1) -replace '^\s*version:\s*', '').Trim()
Write-Host "    $qpdfVersion; pdfcpu $pdfcpuVersion"

# ---------------------------------------------------------------------------------------------------------
# 3. qpdf and pdfcpu, one run per document and export
# ---------------------------------------------------------------------------------------------------------
foreach ($suffix in $structureSets.Keys) {
    $setDir = $structureSets[$suffix]
    $toolRun = Get-ToolRun $setDir
    $qpdfCheck = "qpdf$suffix"
    $pdfcpuModes = @(
        @{ Check = "pdfcpu-relaxed$suffix"; Mode = 'relaxed'; Gating = $true },
        @{ Check = "pdfcpu-strict$suffix"; Mode = 'strict'; Gating = [bool]$PdfcpuStrictGating }
    )
    foreach ($check in @($qpdfCheck) + $pdfcpuModes.Check) { New-Item -ItemType Directory -Force (Join-Path $OutputDir $check) | Out-Null }

    foreach ($pdf in @(Get-ChildItem -File -Path $setDir -Filter '*.pdf' | Sort-Object Name)) {
        $name = $pdf.BaseName
        Write-Step "qpdf / pdfcpu$(if ($suffix) { " ($($suffix.TrimStart('-')))" }): $($pdf.Name)"

        # An encrypted file with a user password names it: <name>.password-<user password>.pdf (WI-07357).
        $password = if ($pdf.Name -match '\.password-([^.]+)\.pdf$') { $Matches[1] } else { $null }
        $qpdfPassword = if ($password) { @("--password=$password") } else { @() }
        $pdfcpuPassword = if ($password) { @('--upw', $password) } else { @() }

        # qpdf exit codes: 0 ok, 2 errors, 3 warnings only. Warnings fail too.
        $log = "$qpdfCheck/$name.txt"
        $run = Invoke-Docker ($toolRun + @('/tools/qpdf/bin/qpdf') + $qpdfPassword + @('--check', "/pdf/$($pdf.Name)"))
        $qpdfOutput = $run.Stdout + $run.Stderr
        [IO.File]::WriteAllText((Join-Path $OutputDir $log), $qpdfOutput)
        $problems = @($qpdfOutput.Split("`n") | Where-Object { $_ -cmatch 'WARNING|ERROR|qpdf:' } | ForEach-Object Trim)
        if ($run.ExitCode -eq 0 -and $problems.Count -eq 0) { Add-Result $qpdfCheck $name $true 'pass' 'No syntax or stream encoding errors' $log }
        else { Add-Result $qpdfCheck $name $true 'fail' "exit $($run.ExitCode): $($problems | Select-Object -First 3)" $log }

        # Encryption (WI-07357): LitoPDF writes only AES-256, standard security handler revision 6.
        if ($run.ExitCode -eq 0 -and $qpdfOutput -notmatch 'File is not encrypted') {
            $encryptionCheck = "qpdf-encryption$suffix"
            New-Item -ItemType Directory -Force (Join-Path $OutputDir $encryptionCheck) | Out-Null
            $log = "$encryptionCheck/$name.txt"
            $run = Invoke-Docker ($toolRun + @('/tools/qpdf/bin/qpdf') + $qpdfPassword + @('--show-encryption', "/pdf/$($pdf.Name)"))
            $text = $run.Stdout + $run.Stderr
            [IO.File]::WriteAllText((Join-Path $OutputDir $log), $text)
            if ($run.ExitCode -eq 0 -and $text -match 'R = 6' -and $text -match 'stream encryption method: AESv3' -and $text -match 'string encryption method: AESv3') {
                Add-Result $encryptionCheck $name $true 'pass' 'AES-256, revision 6' $log
            }
            else { Add-Result $encryptionCheck $name $true 'fail' "exit $($run.ExitCode): not AES-256 revision 6" $log }
        }

        foreach ($mode in $pdfcpuModes) {
            $log = "$($mode.Check)/$name.txt"
            $run = Invoke-Docker ($toolRun + @($pdfcpuBinary, 'validate', '-c', 'disable', '--offline') + $pdfcpuPassword + @('-m', $mode.Mode, "/pdf/$($pdf.Name)"))
            $text = $run.Stdout + $run.Stderr
            [IO.File]::WriteAllText((Join-Path $OutputDir $log), $text)
            if ($run.ExitCode -eq 0 -and $text -match 'validation ok') { Add-Result $mode.Check $name $mode.Gating 'pass' 'validation ok' $log }
            else {
                $masked = @()
                if ($mode.Mode -eq 'strict') {
                    $bytes = $null
                    while ($known = $PdfcpuStrictKnown | Where-Object { $text.Contains($_.Pattern) -and $masked -notcontains $_.From } | Select-Object -First 1) {
                        $bytes ??= [IO.File]::ReadAllBytes($pdf.FullName)
                        $bytes = [Text.Encoding]::Latin1.GetBytes([Text.Encoding]::Latin1.GetString($bytes).Replace($known.From, $known.To))
                        $masked += $known.From
                        $maskedDir = Join-Path $OutputDir "pdfcpu-masked$suffix"
                        New-Item -ItemType Directory -Force $maskedDir | Out-Null
                        [IO.File]::WriteAllBytes((Join-Path $maskedDir $pdf.Name), $bytes)
                        $run = Invoke-Docker ((Get-ToolRun $maskedDir) + @($pdfcpuBinary, 'validate', '-c', 'disable', '--offline', '-m', 'strict', "/pdf/$($pdf.Name)"))
                        $text = $run.Stdout + $run.Stderr
                        Add-Content -Path (Join-Path $OutputDir $log) -Value "`n--- again with $($known.From) renamed to $($known.To) (a PDF 1.7 key of PDF/A-3) ---`n$text"
                    }
                }
                if ($masked.Count -gt 0 -and $run.ExitCode -eq 0 -and $text -match 'validation ok') {
                    Add-Result $mode.Check $name $mode.Gating 'pass' "validation ok with $($masked -join ', ') masked (allowed in PDF 1.7 by ISO 19005-3)" $log
                }
                else {
                    $message = ($text.Split("`n") | Where-Object { $_ -match 'error' } | Select-Object -First 1)
                    if ($message) { $message = ($message -replace '^.*?validation error', 'validation error').Trim() }
                    Add-Result $mode.Check $name $mode.Gating 'fail' "exit $($run.ExitCode): $message" $log
                }
            }
        }
    }
}

# ---------------------------------------------------------------------------------------------------------
# 4. veraPDF, one run per profile over all documents of its directory
# ---------------------------------------------------------------------------------------------------------
$veraDir = Join-Path $OutputDir 'verapdf'
New-Item -ItemType Directory -Force $veraDir | Out-Null
$veraVersion = (Invoke-Docker @('run', '--rm', '--platform', 'linux/amd64', '--network', 'none', $VeraPdfImage, '--version')).Stdout.Split("`n")[0].Trim()
Write-Host "    $veraVersion"
$ruleRows = [Collections.Generic.List[object]]::new()

# The jobs of a veraPDF XML report by document name (without .pdf); empty when there is no readable report.
function Read-VeraPdfJobs($Run, [string] $VeraProfile) {
    $jobs = @{}
    if ($Run.Stdout -notmatch '<report') { return $jobs }
    try {
        $report = [xml]$Run.Stdout
        foreach ($job in $report.SelectNodes('/report/jobs/job')) { $jobs[[IO.Path]::GetFileNameWithoutExtension($job.SelectSingleNode('item/name').InnerText)] = $job }
    }
    catch { Write-Warning "veraPDF $VeraProfile report (exit $($Run.ExitCode)) could not be parsed: $_" }
    $jobs
}

# The message of a job's task exception (a file veraPDF could not process).
function Get-VeraPdfTaskError($Job) {
    $exception = $Job.SelectSingleNode('taskException')
    $message = $exception.SelectSingleNode('exceptionMessage')
    if ($message) { $message.InnerText.Trim() } else { $exception.InnerText.Trim() }
}

foreach ($veraProfile in $VeraPdfProfiles.Keys) {
    $check = "verapdf-$veraProfile"
    $gating = $VeraPdfGatingProfiles -contains $veraProfile
    $source = $veraSources[$veraProfile]
    $sourcePdfs = @(Get-ChildItem -File -Path $source -Filter '*.pdf' | Sort-Object Name)
    Write-Step "veraPDF $($VeraPdfProfiles[$veraProfile])$(if (-not $gating) { ' (non-gating)' }): $([IO.Path]::GetRelativePath($OutputDir, $source))"
    $log = "verapdf/$check.xml"
    $xmlFile = Join-Path $OutputDir $log
    # Exit codes: 0 all compliant, 1 some file not compliant, 9 an unexpected exception while processing some file
    # (that file's job has a taskException instead of a validation report, the others are reported as usual), anything
    # else a failure of veraPDF itself. The report is read whatever the exit code, so one file cannot fail the others.
    $run = Invoke-Docker ((Get-Sandbox $source) + @($VeraPdfImage, '--flavour', $veraProfile, '--format', 'xml',
            '--maxfailuresdisplayed', '10') + ($sourcePdfs | ForEach-Object { "/pdf/$($_.Name)" })) $xmlFile (Join-Path $veraDir "$check.stderr.txt")
    $jobs = Read-VeraPdfJobs $run $veraProfile
    $logs = @{}

    # veraPDF 1.30 occasionally throws for one file of a batch ("WARNING: <file> doesn't appear to be a valid PDF.",
    # exit 9) although the same file validates alone every time. A file left without a validation report is
    # validated once more on its own; a file with a report (compliant or not) is never run again, so rule failures
    # stay failures, and a file that has no report the second time is an error (gating).
    $retried = @{}
    foreach ($pdf in $sourcePdfs | Where-Object { -not ($jobs[$_.BaseName] -and $jobs[$_.BaseName].SelectSingleNode('validationReport')) }) {
        $name = $pdf.BaseName
        $job = $jobs[$name]
        $first = if ($job -and $job.SelectSingleNode('taskException')) { Get-VeraPdfTaskError $job } else { "veraPDF exit $($run.ExitCode)" }
        Write-Warning "veraPDF $veraProfile`: no validation report for $($pdf.Name) ($first); validating it once more on its own"
        $retryLog = "verapdf/$check.retry-$name.xml"
        $retry = Invoke-Docker ((Get-Sandbox $source) + @($VeraPdfImage, '--flavour', $veraProfile, '--format', 'xml',
                '--maxfailuresdisplayed', '10', "/pdf/$($pdf.Name)")) (Join-Path $OutputDir $retryLog) (Join-Path $veraDir "$check.retry-$name.stderr.txt")
        $retryJob = (Read-VeraPdfJobs $retry $veraProfile)[$name]
        $retried[$name] = "retried alone after: $first"
        $logs[$name] = $retryLog
        if ($retryJob) { $jobs[$name] = $retryJob } else { $retried[$name] += "; retry: veraPDF exit $($retry.ExitCode)" }
    }

    foreach ($pdf in $sourcePdfs) {
        $name = $pdf.BaseName
        $job = $jobs[$name]
        $log = if ($logs[$name]) { $logs[$name] } else { "verapdf/$check.xml" }
        $note = if ($retried[$name]) { " ($($retried[$name]))" } else { '' }
        $validation = if ($job) { $job.SelectSingleNode('validationReport') } else { $null }
        if (-not $validation) {
            $reason = if ($job -and $job.SelectSingleNode('taskException')) { Get-VeraPdfTaskError $job } else { 'no job in the report' }
            Add-Result $check $name $gating 'error' "no validation report: $reason$note" $log
            continue
        }
        $failedRules = @($validation.SelectNodes('details/rule[@status="failed"]'))
        foreach ($rule in $failedRules) {
            $ruleRows.Add([pscustomobject]@{
                    Profile = $VeraPdfProfiles[$veraProfile]; Rule = "$($rule.clause)-$($rule.testNumber)"
                    Description = $rule.SelectSingleNode('description').InnerText.Trim(); Document = $name; Checks = [long]$rule.failedChecks
                })
        }
        if ($validation.isCompliant -eq 'true') { Add-Result $check $name $gating 'pass' "compliant$note" $log }
        else {
            $summary = ($failedRules | ForEach-Object { "$($_.clause)-$($_.testNumber)" } | Sort-Object) -join ', '
            Add-Result $check $name $gating 'fail' "$($failedRules.Count) failed rules: $summary$note" $log
        }
    }
}

# ---------------------------------------------------------------------------------------------------------
# 5. E-invoices: every PDF with an embedded Factur-X / ZUGFeRD XML goes to Mustang, every embedded ISDOC to its XSD
# ---------------------------------------------------------------------------------------------------------
# The golden e-invoices are PDF/A-3a + PDF/UA-1 by default (pdf-a/3a, checks 'mustang', 'isdoc-xsd') and are checked as
# PDF/A-3u as well (pdf-a/3u, checks with the suffix '-pdfa3u'); with -PdfDir that one directory.
$eInvoiceSets = [ordered]@{}
if ($structureSets.Contains('-pdfa3a')) { $eInvoiceSets[''] = $structureSets['-pdfa3a']; $eInvoiceSets['-pdfa3u'] = $structureSets['-pdfa3u'] }
else { $eInvoiceSets[''] = $PdfDir }
$mustangVersion = (Invoke-Docker @('run', '--rm', '--platform', 'linux/amd64', '--network', 'none', '-v', "${mustangDir}:/tools/mustang:ro", $JavaImage,
        'java', '-jar', "/tools/mustang/$($Mustang.Archive)", '--help')).Stdout.Split("`n")[0].Trim()
Write-Host "    $mustangVersion; ISDOC 6.0.2 XSD (vendored)"

# Validates an ISDOC document against the XSD of its root element (Invoice or CommonDocument); returns the messages.
function Test-IsdocSchema([string] $Path) {
    $root = $null
    $reader = [Xml.XmlReader]::Create($Path, [Xml.XmlReaderSettings]@{ DtdProcessing = 'Prohibit' })
    try { [void]$reader.MoveToContent(); $root = $reader.LocalName; $version = $reader.GetAttribute('version') } finally { $reader.Dispose() }
    $schemaFile = switch ($root) { 'Invoice' { 'isdoc-invoice-6.0.2.xsd' } 'CommonDocument' { 'isdoc-commondocument-6.0.2.xsd' } default { $null } }
    if (-not $schemaFile) { return @("root element '$root' is neither Invoice nor CommonDocument") }
    $messages = [Collections.Generic.List[string]]::new()
    if ($version -ne '6.0.2') { $messages.Add("version '$version' is not 6.0.2") }
    $schemas = [Xml.Schema.XmlSchemaSet]::new()
    [void]$schemas.Add('http://isdoc.cz/namespace/2013', (Join-Path $IsdocSchemaDir $schemaFile))
    $schemas.Compile()
    $settings = [Xml.XmlReaderSettings]::new()
    $settings.DtdProcessing = 'Prohibit'
    $settings.ValidationType = 'Schema'
    $settings.Schemas = $schemas
    $settings.ValidationFlags = $settings.ValidationFlags -bor [Xml.Schema.XmlSchemaValidationFlags]::ReportValidationWarnings
    $settings.add_ValidationEventHandler({ param($sender, $e) $messages.Add("$($e.Severity) line $($e.Exception.LineNumber): $($e.Message)") })
    $reader = [Xml.XmlReader]::Create($Path, $settings)
    try { while ($reader.Read()) { } } catch [Xml.XmlException] { $messages.Add("not well-formed: $($_.Exception.Message)") } finally { $reader.Dispose() }
    , $messages.ToArray()
}

foreach ($suffix in $eInvoiceSets.Keys) {
    $eInvoiceSource = $eInvoiceSets[$suffix]
    $mustangCheck = "mustang$suffix"
    $isdocCheck = "isdoc-xsd$suffix"
    $isdocOut = Join-Path $OutputDir $isdocCheck
    $mustangOut = Join-Path $OutputDir $mustangCheck
    New-Item -ItemType Directory -Force $isdocOut, $mustangOut | Out-Null
    $toolRun = Get-ToolRun $eInvoiceSource
    $found = @{}
    foreach ($pdf in @(Get-ChildItem -File -Path $eInvoiceSource -Filter '*.pdf' | Sort-Object Name)) {
        $name = $pdf.BaseName
        $list = Invoke-Docker ($toolRun + @('/tools/qpdf/bin/qpdf', '--list-attachments', "/pdf/$($pdf.Name)"))
        $attachments = @($list.Stdout.Split("`n") | ForEach-Object { if ($_ -match '^(\S.*?) -> \d+,\d+\s*$') { $Matches[1] } })

        if ($attachments | Where-Object { $_ -in 'factur-x.xml', 'xrechnung.xml', 'zugferd-invoice.xml' }) {
            $found[$name] = 'mustang'
            Write-Step "Mustang$(if ($suffix) { " ($($suffix.TrimStart('-')))" }): $($pdf.Name)"
            $log = "$mustangCheck/$name.xml"
            # exit code 0 valid; the report's last <summary status="..."/> is the overall result (PDF/A, XML schema, Schematron, XMP)
            $run = Invoke-Docker @('run', '--rm', '--platform', 'linux/amd64', '--network', 'none', '-w', '/tmp',
                '-v', "${eInvoiceSource}:/pdf:ro", '-v', "${mustangDir}:/tools/mustang:ro", $JavaImage,
                'java', '-jar', "/tools/mustang/$($Mustang.Archive)", '--action', 'validate', '--source', "/pdf/$($pdf.Name)",
                '--fail-on-warnings', '--disable-file-logging') (Join-Path $OutputDir $log) (Join-Path $mustangOut "$name.stderr.txt")
            $status = ([regex]::Matches($run.Stdout, '<summary status="(\w+)"\s*/>') | Select-Object -Last 1 | ForEach-Object { $_.Groups[1].Value })
            if ($run.ExitCode -eq 0 -and $status -eq 'valid') { Add-Result $mustangCheck $name $true 'pass' 'valid (PDF/A-3, XML schema and Schematron, XMP)' $log }
            else {
                $errors = @([regex]::Matches($run.Stdout, '<error[^>]*>([^<]*)</error>') | ForEach-Object { $_.Groups[1].Value.Trim() } | Select-Object -First 3)
                Add-Result $mustangCheck $name $true 'fail' "exit $($run.ExitCode), status '$status': $($errors -join '; ')" $log
            }
        }

        if ($attachments -contains 'invoice.isdoc') {
            $found[$name] = 'isdoc-xsd'
            Write-Step "ISDOC XSD$(if ($suffix) { " ($($suffix.TrimStart('-')))" }): $($pdf.Name)"
            $log = "$isdocCheck/$name.txt"
            $xmlFile = Join-Path $isdocOut "$name.isdoc"
            # qpdf writes the attachment bytes unchanged into the output directory
            $extract = (Get-Sandbox $eInvoiceSource) + @('-v', "${isdocOut}:/out", '-v', "${qpdfDir}:/tools/qpdf:ro", '-e', 'LD_LIBRARY_PATH=/tools/qpdf/lib',
                $BaseImage, 'sh', '-c', "/tools/qpdf/bin/qpdf --show-attachment=invoice.isdoc '/pdf/$($pdf.Name)' > '/out/$name.isdoc'")
            $run = Invoke-Docker $extract
            if ($run.ExitCode -ne 0 -or -not (Test-Path $xmlFile)) { Add-Result $isdocCheck $name $true 'error' "qpdf could not extract invoice.isdoc: $($run.Stderr.Trim())" $log; continue }
            $messages = Test-IsdocSchema $xmlFile
            [IO.File]::WriteAllText((Join-Path $OutputDir $log), ($(if ($messages.Count) { $messages -join "`n" } else { 'valid' })), [Text.UTF8Encoding]::new($false))
            if ($messages.Count -eq 0) { Add-Result $isdocCheck $name $true 'pass' 'invoice.isdoc valid against the ISDOC 6.0.2 XSD' $log }
            else { Add-Result $isdocCheck $name $true 'fail' "$($messages.Count) message(s): $($messages | Select-Object -First 2)" $log }
        }
    }
    foreach ($golden in $GoldenEInvoices.Keys) {
        if ((Test-Path (Join-Path $eInvoiceSource "$golden.pdf")) -and $found[$golden] -ne $GoldenEInvoices[$golden]) {
            Add-Result ($GoldenEInvoices[$golden] + $suffix) $golden $true 'fail' 'the golden e-invoice has no embedded e-invoice XML' ''
        }
    }
}

# ---------------------------------------------------------------------------------------------------------
# 6. Reports
# ---------------------------------------------------------------------------------------------------------
$checks = @($results | ForEach-Object Check | Select-Object -Unique)
function Format-Cell($result) {
    if (-not $result) { return '-' }
    switch ($result.Status) {
        'pass' { 'pass' }
        default { if ($result.Gating) { "**$($result.Status.ToUpperInvariant())**" } else { "$($result.Status) (non-gating)" } }
    }
}
$gatingFailures = @($results | Where-Object { $_.Gating -and $_.Status -ne 'pass' })
$md = [Text.StringBuilder]::new()
[void]$md.AppendLine('## PDF validation of the golden documents').AppendLine()
[void]$md.AppendLine("Tools: $qpdfVersion; pdfcpu $pdfcpuVersion; $veraVersion.").AppendLine()
$gatingList = @($results | Where-Object Gating | ForEach-Object Check | Select-Object -Unique)
[void]$md.AppendLine("Gating checks: $($gatingList -join ', '). Result: $(if ($gatingFailures.Count -eq 0) { 'all gating checks pass' } else { "**$($gatingFailures.Count) gating failure(s)**" }).").AppendLine()
[void]$md.AppendLine("| Document | $($checks -join ' | ') |")
[void]$md.AppendLine("|---|$(($checks | ForEach-Object { '---' }) -join '|')|")
foreach ($pdf in $pdfs) {
    $cells = $checks | ForEach-Object { $c = $_; Format-Cell ($results | Where-Object { $_.Check -eq $c -and $_.Document -eq $pdf.BaseName } | Select-Object -First 1) }
    [void]$md.AppendLine("| $($pdf.BaseName) | $($cells -join ' | ') |")
}
# Failures in detail; non-gating veraPDF failures are summarised by rule below instead.
$failures = @($results | Where-Object { $_.Status -ne 'pass' -and ($_.Gating -or $_.Status -eq 'error' -or $_.Check -notlike 'verapdf-*') })
if ($failures.Count -gt 0) {
    [void]$md.AppendLine().AppendLine('| Document | Check | Gating | Detail |').AppendLine('|---|---|---|---|')
    foreach ($f in $failures) { [void]$md.AppendLine("| $($f.Document) | $($f.Check) | $(if ($f.Gating) { 'yes' } else { 'no' }) | $($f.Detail -replace '\|', '/') |") }
}

$rules = [Text.StringBuilder]::new()
[void]$rules.AppendLine('### veraPDF: failed rules').AppendLine()
if ($ruleRows.Count -eq 0) { [void]$rules.AppendLine('No failed rules.') }
else {
    [void]$rules.AppendLine('| Profile | Rule (clause-test) | Documents | Failed checks | Description |').AppendLine('|---|---|---|---|---|')
    $ruleRows | Group-Object Profile, Rule | Sort-Object { $_.Group[0].Profile }, { -$_.Count }, Name | ForEach-Object {
        $first = $_.Group[0]
        $checksTotal = ($_.Group | Measure-Object Checks -Sum).Sum
        [void]$rules.AppendLine("| $($first.Profile) | $($first.Rule) | $($_.Count) | $checksTotal | $($first.Description -replace '\s+', ' ' -replace '\|', '/') |")
    }
}
[void]$md.AppendLine().Append($rules.ToString())
$utf8 = [Text.UTF8Encoding]::new($false)
[IO.File]::WriteAllText((Join-Path $OutputDir 'results.md'), $md.ToString(), $utf8)
[IO.File]::WriteAllText((Join-Path $OutputDir 'verapdf-rules.md'), $rules.ToString(), $utf8)

# JUnit: a failing gating check is a <failure>, a failing non-gating check is <skipped> with the reason.
$junit = [xml]'<?xml version="1.0" encoding="utf-8"?><testsuites name="pdf-validation"/>'
foreach ($check in $checks) {
    $suiteResults = @($results | Where-Object Check -eq $check)
    $suite = $junit.DocumentElement.AppendChild($junit.CreateElement('testsuite'))
    $suite.SetAttribute('name', $check)
    $suite.SetAttribute('tests', $suiteResults.Count)
    $suite.SetAttribute('failures', @($suiteResults | Where-Object { $_.Gating -and $_.Status -eq 'fail' }).Count)
    $suite.SetAttribute('errors', @($suiteResults | Where-Object { $_.Gating -and $_.Status -eq 'error' }).Count)
    $suite.SetAttribute('skipped', @($suiteResults | Where-Object { -not $_.Gating -and $_.Status -ne 'pass' }).Count)
    foreach ($r in $suiteResults) {
        $case = $suite.AppendChild($junit.CreateElement('testcase'))
        $case.SetAttribute('classname', $check)
        $case.SetAttribute('name', $r.Document)
        if ($r.Status -ne 'pass') {
            $kind = if (-not $r.Gating) { 'skipped' } elseif ($r.Status -eq 'error') { 'error' } else { 'failure' }
            $node = $case.AppendChild($junit.CreateElement($kind))
            $node.SetAttribute('message', $(if ($r.Gating) { $r.Detail } else { "non-gating: $($r.Detail)" }))
        }
        $out = $case.AppendChild($junit.CreateElement('system-out'))
        $out.InnerText = "log: $($r.Log)"
    }
}
$junit.Save((Join-Path $OutputDir 'junit.xml'))

if ($env:GITHUB_STEP_SUMMARY) { Add-Content -Path $env:GITHUB_STEP_SUMMARY -Value $md.ToString() -Encoding utf8 }
Write-Host
Write-Host $md.ToString()
Write-Host "Reports: $OutputDir"

foreach ($f in $gatingFailures) {
    $message = "$($f.Check) $($f.Document): $($f.Detail)"
    if ($env:GITHUB_ACTIONS -eq 'true') { Write-Host "::error title=PDF validation::$message" } else { Write-Host "FAIL $message" -ForegroundColor Red }
}
exit $(if ($gatingFailures.Count -eq 0) { 0 } else { 1 })
