#!/usr/bin/env pwsh
<#
.SYNOPSIS
    Runs the LitoPDF benchmarks on Linux in Docker (mcr.microsoft.com/dotnet/sdk:10.0), the platform of the CI gate.

.DESCRIPTION
    The repository is mounted read-only and copied into the container without bin/obj, so the Windows build output
    is not touched. Results go to benchmarks/results/linux/results.json. With -UpdateBaseline the results are written
    into benchmarks/baseline.json (allocations, informative times and peak memory; thresholds and targets kept).
    Times measured in Docker Desktop on a notebook are indicative only; allocations match a Linux CI runner.

.EXAMPLE
    pwsh scripts/benchmarks-linux.ps1                  # CI mode, compare with the baseline
    pwsh scripts/benchmarks-linux.ps1 -UpdateBaseline  # CI mode, then refresh benchmarks/baseline.json
    pwsh scripts/benchmarks-linux.ps1 -Full            # BenchmarkDotNet default job (slower)
    pwsh scripts/benchmarks-linux.ps1 -Cpus 1 -OutName linux-1cpu   # one CPU for the container, like production
#>
param(
    [switch] $UpdateBaseline,
    [switch] $Full,
    [int] $TimeoutMinutes = 40,
    # Limits the container to this many CPUs (docker --cpus), e.g. 1 like the production App Service plan; 0 = no limit.
    [double] $Cpus = 0,
    # Folder under benchmarks/results for this run (e.g. linux-before).
    [string] $OutName = 'linux',
    # Named Docker volume that caches the NuGet packages between runs; empty = none.
    [string] $NuGetVolume = 'litopdf-nuget',
    [string] $Image = 'mcr.microsoft.com/dotnet/sdk:10.0'
)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$out = Join-Path $root "benchmarks/results/$OutName"
New-Item -ItemType Directory -Force $out | Out-Null

$commit = (git -C $root rev-parse HEAD 2>$null)
$mode = if ($Full) { '' } else { '--ci' }
$name = "litopdf-bench-$PID"
$script = @"
set -e
mkdir -p /work
cd /repo && tar -c --exclude='*/bin' --exclude='*/obj' --exclude='benchmarks/results' Source benchmarks | tar -x -C /work
cd /work/Source
dotnet restore LitoPDF.Benchmarks/LitoPDF.Benchmarks.csproj --locked-mode
dotnet build LitoPDF.Benchmarks/LitoPDF.Benchmarks.csproj -c Release --no-restore -v q
dotnet LitoPDF.Benchmarks/bin/Release/net10.0/LitoPDF.Benchmarks.dll run $mode --out /out
"@ -replace "`r", ''
# Passed as a file: a multi-line command line does not survive Start-Process quoting.
[System.IO.File]::WriteAllText((Join-Path $out 'run.sh'), $script + "`n")

$arguments = @('run', '--rm', '--name', $name)
if ($NuGetVolume) { $arguments += @('-v', "${NuGetVolume}:/root/.nuget/packages") }
if ($Cpus -gt 0) { $arguments += @('--cpus', $Cpus.ToString([System.Globalization.CultureInfo]::InvariantCulture)) }
$arguments += @(
    '-v', "${root}:/repo:ro", '-v', "${out}:/out",
    '-e', "LITOPDF_COMMIT=$commit", '-e', 'DOTNET_CLI_TELEMETRY_OPTOUT=1', '-e', 'DOTNET_NOLOGO=1',
    $Image, 'bash', '/out/run.sh')

$process = Start-Process docker -ArgumentList $arguments -NoNewWindow -PassThru
if (-not $process.WaitForExit($TimeoutMinutes * 60 * 1000)) {
    docker kill $name | Out-Null
    throw "Benchmarks in Docker did not finish in $TimeoutMinutes minutes; container $name killed."
}
if ($process.ExitCode -ne 0) { throw "Benchmarks in Docker failed (exit $($process.ExitCode))." }

$gate = @('run', '--project', (Join-Path $root 'Source/LitoPDF.Benchmarks'), '-c', 'Release', '--',
    'gate', '--results', (Join-Path $out 'results.json'), '--baseline', (Join-Path $root 'benchmarks/baseline.json'))
if ($UpdateBaseline) { $gate += '--update-baseline' }
dotnet @gate
exit $LASTEXITCODE
