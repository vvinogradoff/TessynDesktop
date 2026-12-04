<#
.SYNOPSIS
  Runs a test project and reruns the failed tests once (ISSUE.017, remedy 7). A test that fails only under whole-PC load passes on the rerun.

.DESCRIPTION
  A thin wrapper over tools\release\Invoke-GatedTests.ps1, which owns the logic: dotnet test with a TRX logger, read the failed tests from the TRX,
  rerun only those once with --no-build --filter, and fail only for a test that fails again (a failure without a failed test in the TRX, such as a
  build error or a crashed test host, fails at once). The wrapper only chooses the suites and Debug as the default configuration for day-to-day use.
  The exit code is the gate's: 0 when every failure passed on the rerun, 1 otherwise.

.PARAMETER Suites         Test projects, relative to the repo root. Default: the core suite.
.PARAMETER Configuration  Build configuration, default Debug (day to day; the release gate uses Release).
.PARAMETER ResultsDir     Where the TRX files go; default .test-results under the repo (git-ignored).
.PARAMETER BatchSize      Failed tests per rerun command.

.EXAMPLE
  powershell -File tools\test\Invoke-TestsWithRerun.ps1 -Suites code/TessynDesktop.WPF.Tests
#>
param(
	[string[]]$Suites = @('code/TessynDesktop.Tests'),
	[string]$Configuration = 'Debug',
	[string]$ResultsDir,
	[ValidateRange(1, 200)][int]$BatchSize = 40
)

$gate = Join-Path $PSScriptRoot '..\release\Invoke-GatedTests.ps1'
if (-not (Test-Path $gate)) {
	Write-Host "The gate script was not found: $gate"
	exit 2
}

$arguments = @{ Suites = $Suites; Configuration = $Configuration; BatchSize = $BatchSize }
if ($ResultsDir) { $arguments.ResultsDir = $ResultsDir }
& $gate @arguments
exit $LASTEXITCODE
