#!/usr/bin/env pwsh
#requires -Version 5.1
<#
.SYNOPSIS
    Runs the PKNAIL tests that execute inside Revit 2026 (PKNail.RevitTests).

.DESCRIPTION
    Builds the test project and the plugin into a folder OUTSIDE the repository, then lets
    ricaun.RevitTest start Revit 2026, run the tests in it and close it again.

    The tests must exercise the plugin that was just built, so two things are arranged:

      * The build goes OUTSIDE the repository. The deployed add-in manifest points at
        PKNailForRevit/bin/Debug/net8.0-windows; rebuilding that DLL makes the next Revit start
        ask "The publisher of this add-in could not be verified", and a Revit started by the
        test runner then waits on that question until the run times out after 10 minutes.

      * The deployed PKNAIL add-in manifest is moved aside for the duration of the run and put
        back afterwards. Otherwise Revit loads the deployed PKNailForRevit.dll at start-up and
        the tests silently run against that copy instead of the one just built. If a run is
        killed before it can put the manifest back, the next run restores it first.

    The run counts as passed only if at least one test actually ran: a run in which the test
    runner finds no tests is reported as a failure.

    Preconditions:
      * Revit 2026 is installed and licensed on this machine.
      * The first time, Revit asks whether to load the signed ricaun.RevitTest add-in:
        choose "Always Load".

.PARAMETER Filter
    Optional dotnet-test filter, for example "FullyQualifiedName~DefaultMetric".

.PARAMETER RecordGoldens
    Write the model state of every import to PKNail.RevitTests/Goldens instead of comparing with
    it. Use only when a change in the imported model is intended; review the resulting diff of
    the Goldens folder before committing it.

.EXAMPLE
    powershell -File code/PKNailProForRevit-2026/scripts/run-revit-tests.ps1
#>
[CmdletBinding()]
param(
    [string]$Filter = '',
    [switch]$RecordGoldens
)

$ErrorActionPreference = 'Stop'

$solutionDir = Split-Path -Parent $PSScriptRoot
$project = Join-Path $solutionDir 'PKNail.RevitTests/PKNail.RevitTests.csproj'
$artifacts = Join-Path $env:LOCALAPPDATA 'PKNail/revit-tests'

Write-Host "Building into $artifacts (the add-in DLL that Revit loads is not rebuilt)."
$testArgs = @('test', $project, '--artifacts-path', $artifacts, '--nologo',
              '--logger', 'console;verbosity=normal')
if ($Filter) { $testArgs += @('--filter', $Filter) }

$recordFlag = Join-Path $solutionDir 'PKNail.RevitTests/Goldens/.record'
if ($RecordGoldens) {
    New-Item -ItemType Directory -Force -Path (Split-Path -Parent $recordFlag) | Out-Null
    Set-Content -Path $recordFlag -Value 'recording' -Encoding ascii
    Write-Host 'RECORDING model states into PKNail.RevitTests/Goldens (nothing is compared).' -ForegroundColor Yellow
}
elseif (Test-Path $recordFlag) { Remove-Item $recordFlag -Force }

# The deployed add-in manifest(s) for PKNAIL: moved aside while the tests run (see .DESCRIPTION).
$manifests = @(
    (Join-Path $env:APPDATA 'Autodesk/Revit/Addins/2026/PKNailProForRevit.addin'),
    (Join-Path $env:ProgramData 'Autodesk/Revit/Addins/2026/PKNailProForRevit.addin')
)
function Restore-Manifests {
    foreach ($m in $manifests) {
        $aside = "$m.revit-tests-aside"
        if (Test-Path $aside) {
            if (Test-Path $m) { Remove-Item $aside -Force } else { Move-Item $aside $m -Force }
        }
    }
}
Restore-Manifests   # heal after a run that was killed

$lines = New-Object System.Collections.Generic.List[string]
$code = 1
try {
    foreach ($m in $manifests) {
        if (Test-Path $m) {
            Move-Item $m "$m.revit-tests-aside" -Force
            Write-Host "Deployed add-in manifest set aside for this run: $m"
        }
    }
    & dotnet @testArgs | ForEach-Object { $line = "$_"; $lines.Add($line); Write-Host $line }
    $code = $LASTEXITCODE
}
finally {
    Restore-Manifests
    if (Test-Path $recordFlag) { Remove-Item $recordFlag -Force }
}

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
    Write-Host 'In-Revit tests FAILED: no test ran.' -ForegroundColor Red
    exit 1
}
Write-Host "In-Revit tests passed ($ran tests ran)." -ForegroundColor Green
exit 0
