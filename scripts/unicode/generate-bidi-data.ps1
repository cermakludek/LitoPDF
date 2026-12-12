<#
.SYNOPSIS
    Generates the Unicode Bidirectional Algorithm data of LitoPDF from the Unicode Character Database (UCD).

.DESCRIPTION
    Downloads the pinned UCD files (checked by SHA-256, cached in artifacts/unicode-<version>) and writes
      - Source/LitoPDF/Drawing/Bidi/BidiData.Generated.cs: the Bidi_Class of every code point as a two-stage table
        (extracted/DerivedBidiClass.txt, including the defaults of unassigned code points from its @missing lines)
        and the paired brackets (BidiBrackets.txt: Bidi_Paired_Bracket, Bidi_Paired_Bracket_Type, plus the singleton
        canonical decompositions of brackets from UnicodeData.txt for rule BD16) and the Bidi_Mirroring_Glyph of
        BidiMirroring.txt (the ToUnicode text of a glyph mirrored by rule L4);
      - Source/LitoPDF.UnitTests/Resources/Unicode: the conformance tests BidiTest.txt and BidiCharacterTest.txt
        (gzip) and BidiMirroring.txt, read by the unit tests.
    The data files are under the Unicode License v3 (NOTICE.md). Run with PowerShell 7 from any directory:

        pwsh scripts/unicode/generate-bidi-data.ps1

    To move to a new Unicode version, change $Version and the hashes (the script prints the hash of a file that does not
    match), run it, run the unit tests (the conformance suites) and update the version in README.md and NOTICE.md.
#>
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$Version = '18.0.0'
$Files = [ordered]@{
    'extracted/DerivedBidiClass.txt' = 'D9E23222522551348EA1CCFBB4F62EFBF98982AFB95840F8959C08ED992C5607'
    'BidiBrackets.txt'               = '4B3B62E4A14B84EE752808C810C602534921C09A4A1BF78CFBEE566D66C125B3'
    'BidiMirroring.txt'              = 'CD54810EBF52F0E61A730C8B9CB25975DE6C85F6D788A559B416AFD548923FD6'
    'UnicodeData.txt'                = '0736451DE439AE7BAF1425136617DA495E09EE5AFBE6E394374DB7009EA08950'
    'BidiTest.txt'                   = '9AF2F882A4AB50912E388F069A673B94EACD82FA6D07D20A3FF7F3C759E905AA'
    'BidiCharacterTest.txt'          = '045B24D2C8AB066951BD32FE8C6B4DE34647F72B5B1C7DF0265F24AB53573E01'
}

$root = Resolve-Path (Join-Path $PSScriptRoot '../..')
$cache = Join-Path $root "artifacts/unicode-$Version"
New-Item -ItemType Directory -Force $cache | Out-Null

function Get-UcdFile([string] $name) {
    $path = Join-Path $cache (Split-Path $name -Leaf)

    if (-not (Test-Path $path)) {
        $url = "https://www.unicode.org/Public/$Version/ucd/$name"
        Write-Host "Downloading $url"
        Invoke-WebRequest $url -OutFile $path -UseBasicParsing
    }

    $hash = (Get-FileHash $path -Algorithm SHA256).Hash
    if ($hash -ne $Files[$name]) {
        Remove-Item $path
        throw "SHA-256 of $name is $hash, expected $($Files[$name])."
    }

    return $path
}

foreach ($name in $Files.Keys) { [void](Get-UcdFile $name) }

# the order of the enum LitoPDF.Drawing.Bidi.BidiClass
$classNames = @('L', 'R', 'AL', 'EN', 'ES', 'ET', 'AN', 'CS', 'NSM', 'BN', 'B', 'S', 'WS', 'ON',
    'LRE', 'LRO', 'RLE', 'RLO', 'PDF', 'LRI', 'RLI', 'FSI', 'PDI')
$longNames = @{
    'Left_To_Right' = 'L'; 'Right_To_Left' = 'R'; 'Arabic_Letter' = 'AL'; 'European_Number' = 'EN'
    'European_Separator' = 'ES'; 'European_Terminator' = 'ET'; 'Arabic_Number' = 'AN'; 'Common_Separator' = 'CS'
    'Nonspacing_Mark' = 'NSM'; 'Boundary_Neutral' = 'BN'; 'Paragraph_Separator' = 'B'; 'Segment_Separator' = 'S'
    'White_Space' = 'WS'; 'Other_Neutral' = 'ON'; 'Left_To_Right_Embedding' = 'LRE'; 'Left_To_Right_Override' = 'LRO'
    'Right_To_Left_Embedding' = 'RLE'; 'Right_To_Left_Override' = 'RLO'; 'Pop_Directional_Format' = 'PDF'
    'Left_To_Right_Isolate' = 'LRI'; 'Right_To_Left_Isolate' = 'RLI'; 'First_Strong_Isolate' = 'FSI'
    'Pop_Directional_Isolate' = 'PDI'
}

function ClassIndex([string] $value) {
    $short = if ($longNames.ContainsKey($value)) { $longNames[$value] } else { $value }
    $index = [Array]::IndexOf($classNames, $short)
    if ($index -lt 0) { throw "Unknown Bidi_Class '$value'." }
    return [byte]$index
}

function ParseRange([string] $text) {
    $parts = $text.Trim() -split '\.\.'
    $first = [Convert]::ToInt32($parts[0], 16)
    $last = if ($parts.Count -gt 1) { [Convert]::ToInt32($parts[1], 16) } else { $first }
    return @($first, $last)
}

# --- Bidi_Class of every code point --------------------------------------------------------------------------------
$classes = [byte[]]::new(0x110000)   # 0 = L, the default of every code point not listed
$lines = Get-Content (Join-Path $cache 'DerivedBidiClass.txt')

# the defaults of unassigned code points first (later @missing lines override earlier ones), then the listed values
foreach ($line in $lines) {
    if ($line -match '^#\s*@missing:\s*([0-9A-F.]+)\s*;\s*(\w+)') {
        $range = ParseRange $Matches[1]
        [Array]::Fill($classes, (ClassIndex $Matches[2]), $range[0], $range[1] - $range[0] + 1)
    }
}

foreach ($line in $lines) {
    $data = ($line -split '#')[0].Trim()
    if ($data.Length -eq 0) { continue }
    $fields = $data -split ';'
    $range = ParseRange $fields[0]
    [Array]::Fill($classes, (ClassIndex $fields[1].Trim()), $range[0], $range[1] - $range[0] + 1)
}

$blockShift = 7
$blockSize = 1 -shl $blockShift
$blockCount = 0x110000 / $blockSize
$blockIndex = [int[]]::new($blockCount)
$uniqueBlocks = [System.Collections.Generic.List[byte[]]]::new()
$known = @{}

for ($block = 0; $block -lt $blockCount; $block++) {
    $slice = [byte[]]::new($blockSize)
    [Array]::Copy($classes, $block * $blockSize, $slice, 0, $blockSize)
    $key = [Convert]::ToBase64String($slice)

    if (-not $known.ContainsKey($key)) {
        $known[$key] = $uniqueBlocks.Count
        $uniqueBlocks.Add($slice)
    }

    $blockIndex[$block] = $known[$key]
}

if ($uniqueBlocks.Count -gt 65535) { throw 'Too many distinct blocks.' }

# --- Paired brackets ---------------------------------------------------------------------------------------------
$brackets = [System.Collections.Generic.List[object]]::new()
foreach ($line in Get-Content (Join-Path $cache 'BidiBrackets.txt')) {
    $data = ($line -split '#')[0].Trim()
    if ($data.Length -eq 0) { continue }
    $fields = $data -split ';'
    $brackets.Add([pscustomobject]@{
            CodePoint = [Convert]::ToInt32($fields[0].Trim(), 16)
            Paired    = [Convert]::ToInt32($fields[1].Trim(), 16)
            Type      = if ($fields[2].Trim() -eq 'o') { 1 } else { 2 }
        })
}

# BD16 compares brackets under canonical equivalence: a bracket whose canonical decomposition is one other bracket
$bracketSet = @{}
foreach ($bracket in $brackets) { $bracketSet[$bracket.CodePoint] = $true }
$canonical = @{}
foreach ($line in Get-Content (Join-Path $cache 'UnicodeData.txt')) {
    $fields = $line -split ';'
    $codePoint = [Convert]::ToInt32($fields[0], 16)
    if (-not $bracketSet.ContainsKey($codePoint) -or $fields[5] -eq '' -or $fields[5].StartsWith('<')) { continue }
    $decomposition = $fields[5].Trim() -split ' '
    if ($decomposition.Count -eq 1) { $canonical[$codePoint] = [Convert]::ToInt32($decomposition[0], 16) }
}

$brackets = $brackets | Sort-Object CodePoint

# --- Bidi_Mirroring_Glyph (rule L4) ----------------------------------------------------------------------------------
$mirrors = [System.Collections.Generic.List[object]]::new()
foreach ($line in Get-Content (Join-Path $cache 'BidiMirroring.txt')) {
    $data = ($line -split '#')[0].Trim()
    if ($data.Length -eq 0) { continue }
    $fields = $data -split ';'
    $mirrors.Add([pscustomobject]@{ CodePoint = [Convert]::ToInt32($fields[0].Trim(), 16); Mirror = [Convert]::ToInt32($fields[1].Trim(), 16) })
}
$mirrors = $mirrors | Sort-Object CodePoint

# --- C# --------------------------------------------------------------------------------------------------------------
function Format-Values($values, [int] $perLine) {
    $builder = [System.Text.StringBuilder]::new()
    for ($i = 0; $i -lt $values.Count; $i++) {
        if ($i % $perLine -eq 0) { [void]$builder.Append("            ") }
        [void]$builder.Append($values[$i]).Append(',')
        if ($i % $perLine -eq $perLine - 1 -or $i -eq $values.Count - 1) { [void]$builder.Append("`n") } else { [void]$builder.Append(' ') }
    }
    return $builder.ToString().TrimEnd("`n")
}

$stage2 = [System.Collections.Generic.List[byte]]::new()
foreach ($block in $uniqueBlocks) { $stage2.AddRange($block) }

$hexBrackets = $brackets | ForEach-Object { '0x{0:X4}' -f $_.CodePoint }
$hexPaired = $brackets | ForEach-Object { '0x{0:X4}' -f $_.Paired }
$hexCanonical = $brackets | ForEach-Object { '0x{0:X4}' -f $(if ($canonical.ContainsKey($_.CodePoint)) { $canonical[$_.CodePoint] } else { $_.CodePoint }) }
$types = $brackets | ForEach-Object { $_.Type }
$hexMirrored = $mirrors | ForEach-Object { '0x{0:X4}' -f $_.CodePoint }
$hexMirrors = $mirrors | ForEach-Object { '0x{0:X4}' -f $_.Mirror }

$code = @"
// <auto-generated>
// Generated by scripts/unicode/generate-bidi-data.ps1 from the Unicode Character Database $Version
// (extracted/DerivedBidiClass.txt, BidiBrackets.txt, BidiMirroring.txt, UnicodeData.txt). Do not edit; run the script instead.
// The Unicode data is under the Unicode License v3, see NOTICE.md.
// </auto-generated>

namespace LitoPDF.Drawing.Bidi
{
    internal static partial class BidiData
    {
        /// <summary>The version of the Unicode Character Database the tables come from.</summary>
        public const string UnicodeVersion = "$Version";

        private const int BlockShift = $blockShift;
        private const int BlockMask = $($blockSize - 1);

        /// <summary>For each block of $blockSize code points, the index of its distinct block in <see cref="BlockClasses"/>.</summary>
        private static System.ReadOnlySpan<ushort> BlockIndex => new ushort[]
        {
$(Format-Values $blockIndex 32)
        };

        /// <summary>The <see cref="BidiClass"/> of every code point of the $($uniqueBlocks.Count) distinct blocks.</summary>
        private static System.ReadOnlySpan<byte> BlockClasses => new byte[]
        {
$(Format-Values $stage2 64)
        };

        /// <summary>Code points with a Bidi_Paired_Bracket, ascending.</summary>
        private static System.ReadOnlySpan<int> BracketCodePoints => new int[]
        {
$(Format-Values @($hexBrackets) 16)
        };

        /// <summary>The Bidi_Paired_Bracket of each code point of <see cref="BracketCodePoints"/>.</summary>
        private static System.ReadOnlySpan<int> PairedBrackets => new int[]
        {
$(Format-Values @($hexPaired) 16)
        };

        /// <summary>Each bracket's canonical equivalent among the brackets (its singleton decomposition), else itself.</summary>
        private static System.ReadOnlySpan<int> CanonicalBrackets => new int[]
        {
$(Format-Values @($hexCanonical) 16)
        };

        /// <summary>The Bidi_Paired_Bracket_Type of each code point of <see cref="BracketCodePoints"/>: 1 open, 2 close.</summary>
        private static System.ReadOnlySpan<byte> BracketTypes => new byte[]
        {
$(Format-Values @($types) 64)
        };

        /// <summary>Code points with a Bidi_Mirroring_Glyph (BidiMirroring.txt), ascending.</summary>
        private static System.ReadOnlySpan<int> MirroredCodePoints => new int[]
        {
$(Format-Values @($hexMirrored) 16)
        };

        /// <summary>The Bidi_Mirroring_Glyph of each code point of <see cref="MirroredCodePoints"/>.</summary>
        private static System.ReadOnlySpan<int> MirrorGlyphs => new int[]
        {
$(Format-Values @($hexMirrors) 16)
        };
    }
}
"@

$target = Join-Path $root 'Source/LitoPDF/Drawing/Bidi/BidiData.Generated.cs'
New-Item -ItemType Directory -Force (Split-Path $target) | Out-Null
[System.IO.File]::WriteAllText($target, ($code -replace "`r`n", "`n"), [System.Text.UTF8Encoding]::new($false))
Write-Host "$target ($($uniqueBlocks.Count) distinct blocks, $($stage2.Count + 2 * $blockIndex.Count) bytes of class data, $($brackets.Count) brackets, $($mirrors.Count) mirrored characters)"

# --- conformance test data for the unit tests ---------------------------------------------------------------------------
$resources = Join-Path $root 'Source/LitoPDF.UnitTests/Resources/Unicode'
New-Item -ItemType Directory -Force $resources | Out-Null

foreach ($name in 'BidiTest.txt', 'BidiCharacterTest.txt') {
    $source = Join-Path $cache $name
    $target = Join-Path $resources "$name.gz"
    $sourceStream = [System.IO.File]::OpenRead($source)
    $output = [System.IO.File]::Create($target)
    $gzip = [System.IO.Compression.GZipStream]::new($output, [System.IO.Compression.CompressionLevel]::SmallestSize)
    try { $sourceStream.CopyTo($gzip) } finally { $gzip.Dispose(); $output.Dispose(); $sourceStream.Dispose() }
    Write-Host "$target ($((Get-Item $target).Length) bytes)"
}

Copy-Item (Join-Path $cache 'BidiMirroring.txt') (Join-Path $resources 'BidiMirroring.txt') -Force
Write-Host (Join-Path $resources 'BidiMirroring.txt')
