#!/usr/bin/env pwsh
#requires -Version 5.1
<#
.SYNOPSIS
    Runs the PKNAIL tests that execute inside Revit 2026 (PKNail.RevitTests).

.DESCRIPTION
    Builds the test project and the plugin into a folder OUTSIDE the repository, then lets
    ricaun.RevitTest start Revit 2026 and run the tests in it.

    Building outside the repo matters: the deployed add-in manifest points at
    PKNailForRevit\bin\Debug. Rebuilding that DLL makes the next Revit start ask
    "The publisher of this add-in could not be verified", and a Revit started by the test
    runner then waits on that question until the run times out after 10 minutes. This script
    leaves the DLL Revit loads (bin\Debug\net8.0-windows) alone, so that prompt is not triggered.

    The run counts as passed only if at least one test actually ran: a run in which the test
    runner finds no tests is reported as a failure.

    Preconditions:
      * Revit 2026 is installed and licensed on this machine.
      * The first time, Revit asks whether to load the signed ricaun.RevitTest add-in:
        choose "Always Load".

.PARAMETER Filter
    Optional dotnet-test filter, for example "FullyQualifiedName~DefaultMetric".

.EXAMPLE
    powershell -File code/PKNailProForRevit-2026/scripts/run-revit-tests.ps1
#>
[CmdletBinding()]
param(
    [string]$Filter = ''
)

$ErrorActionPreference = 'Stop'

$solutionDir = Split-Path -Parent $PSScriptRoot
$project = Join-Path $solutionDir 'PKNail.RevitTests\PKNail.RevitTests.csproj'
$artifacts = Join-Path $env:LOCALAPPDATA 'PKNail\revit-tests'

Write-Host "Building into $artifacts (the add-in DLL that Revit loads is not rebuilt)."
$testArgs = @('test', $project, '--artifacts-path', $artifacts, '--nologo',
              '--logger', 'console;verbosity=normal')
if ($Filter) { $testArgs += @('--filter', $Filter) }

$lines = New-Object System.Collections.Generic.List[string]
& dotnet @testArgs | ForEach-Object { $line = "$_"; $lines.Add($line); Write-Host $line }
$code = $LASTEXITCODE

# dotnet test exits 0 when the runner finds no tests, so count what actually ran.
$ran = 0
foreach ($line in $lines) {
    if ($line -match 'Total tests:\s*(\d+)' -or $line -match 'Test summary:\s*total:\s*(\d+)') {
        $ran = [Math]::Max($ran, [int]$Matches[1])
    }
}

if ($code -ne 0) {
    Write-Host "In-Revit tests FAILED (exit code $code)." -ForegroundColor Red
    exit $code
}
if ($ran -eq 0) {
    Write-Host 'In-Revit tests FAILED: no test ran. Close every Revit window and run again.' -ForegroundColor Red
    exit 1
}
Write-Host "In-Revit tests passed ($ran tests ran)." -ForegroundColor Green
exit 0
