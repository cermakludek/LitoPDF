#!/usr/bin/env pwsh
<#
.SYNOPSIS
    Fails when a test run executed fewer tests than expected, e.g. because a test host crashed.

.DESCRIPTION
    Reads the trx files that `dotnet test --logger trx --results-directory <dir>` wrote (one per test assembly) and
    compares the number of executed tests of every assembly with the minimum for the profile in
    scripts/test-counts.json. A crashed test host makes `dotnet test` fail as well; this check also catches a run
    that ends early without an error, a missing assembly or a filter that selects too few tests.

    When an assembly has more tests than its minimum, the script says so: raise the number in test-counts.json in the
    commit that adds the tests.

.EXAMPLE
    pwsh scripts/check-test-counts.ps1 -ResultsDirectory TestResults -TestProfile linux
#>
param(
    [Parameter(Mandatory)] [string] $ResultsDirectory,
    [Parameter(Mandatory)] [ValidateSet('linux', 'windows')] [string] $TestProfile,
    [string] $Expected = (Join-Path $PSScriptRoot 'test-counts.json')
)

$ErrorActionPreference = 'Stop'

$minimums = (Get-Content $Expected -Raw | ConvertFrom-Json).$TestProfile
if ($null -eq $minimums) { throw "No test counts for the profile '$TestProfile' in $Expected." }

# executed tests per assembly (summed when an assembly has several trx files)
$actual = @{}
$aborted = @()
foreach ($file in Get-ChildItem -LiteralPath $ResultsDirectory -Filter *.trx -Recurse) {
    [xml] $trx = Get-Content -LiteralPath $file.FullName -Raw
    $definition = $trx.TestRun.TestDefinitions.UnitTest | Select-Object -First 1
    if ($null -eq $definition) { continue }

    $assembly = [System.IO.Path]::GetFileNameWithoutExtension($definition.storage)
    # trx file names are lower case on Windows; match the expected names case-insensitively
    $name = @($minimums.PSObject.Properties.Name) | Where-Object { $_ -ieq $assembly } | Select-Object -First 1
    if (-not $name) { $name = $assembly }

    $summary = $trx.TestRun.ResultSummary
    $actual[$name] = [int] $actual[$name] + [int] $summary.Counters.executed
    # a crashed test host leaves the outcome Failed with no failed test, and says so in a run info
    foreach ($info in @($summary.RunInfos.RunInfo)) {
        if ($info -and $info.Text -match 'test run was aborted|Test host process crashed') { $aborted += "$name ($($file.Name)): $(($info.Text -split "`n")[0].Trim())" }
    }
}

$failed = $false
foreach ($property in $minimums.PSObject.Properties) {
    $count = [int] $actual[$property.Name]
    $minimum = [int] $property.Value

    if ($count -lt $minimum) {
        Write-Host "::error::$($property.Name): $count tests executed, expected at least $minimum (did a test host crash?)"
        $failed = $true
    }
    elseif ($count -gt $minimum) {
        Write-Host "$($property.Name): $count tests executed (minimum $minimum; raise it in scripts/test-counts.json)"
    }
    else {
        Write-Host "$($property.Name): $count tests executed"
    }
}

foreach ($name in $actual.Keys | Where-Object { -not $minimums.PSObject.Properties[$_] }) {
    Write-Host "::warning::$name has no minimum in scripts/test-counts.json ($($actual[$name]) tests executed)"
}

foreach ($run in $aborted) {
    Write-Host "::error::The test run of $run"
    $failed = $true
}

if ($failed) { exit 1 }
