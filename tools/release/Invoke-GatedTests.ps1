<#
.SYNOPSIS
  Runs the gating test suites (Release) and retries failed tests once; the gate fails only for a test that also fails in the retry (FR.35).

.DESCRIPTION
  Per suite: dotnet test with a TRX logger. When it fails, the failed tests are read from the TRX and only those are run once more
  (dotnet test --no-build --filter "FullyQualifiedName=A|FullyQualifiedName=B..."; theory cases rerun with their method). A failure without
  any failed test in the TRX (build error, crashed test host) fails the gate at once. The summary lists every retried test and how it ended.

.PARAMETER Suites         Test projects, relative to the repo root.
.PARAMETER Configuration  Build configuration, default Release.
.PARAMETER ResultsDir     Where the TRX files go; default .test-results under the repo (git-ignored).
.PARAMETER BatchSize      Failed tests per retry command, to keep the command line short.
#>
param(
	[string[]]$Suites = @('code/TessynDesktop.Tests', 'code/Tessyn.Web.Tests'),
	[string]$Configuration = 'Release',
	[string]$ResultsDir,
	[ValidateRange(1, 200)][int]$BatchSize = 40
)

# Not 'Stop': in Windows PowerShell 5.1 a native command's stderr output would become a terminating error; exit codes are checked explicitly.
$ErrorActionPreference = 'Continue'
$repo = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
if (-not $ResultsDir) { $ResultsDir = Join-Path $repo '.test-results' }
$ResultsDir = [System.IO.Path]::GetFullPath($ResultsDir)
New-Item -ItemType Directory -Force $ResultsDir | Out-Null

# dotnet test filter syntax: these characters must be escaped with a backslash.
function ConvertTo-FilterValue([string]$Value) {
	[regex]::Replace($Value, '([\\()&|=!~])', '\$1')
}

# The failed tests of a TRX as "Namespace.Class.Method" (the method, so a theory reruns whole).
function Get-FailedTests([string]$TrxPath) {
	if (-not (Test-Path $TrxPath)) { return @() }
	$trx = [xml](Get-Content $TrxPath -Raw)
	$methods = @{}
	foreach ($definition in $trx.TestRun.TestDefinitions.UnitTest) {
		$methods[$definition.id] = "$($definition.TestMethod.className).$($definition.TestMethod.name)"
	}
	$failed = foreach ($result in $trx.TestRun.Results.UnitTestResult) {
		if ($result.outcome -notin 'Passed', 'NotExecuted') { $methods[$result.testId] }
	}
	@($failed | Where-Object { $_ } | Sort-Object -Unique)
}

# The distinct test methods a TRX actually executed (passed or failed; not skipped/not executed), same naming as Get-FailedTests.
function Get-ExecutedTests([string]$TrxPath) {
	if (-not (Test-Path $TrxPath)) { return @() }
	$trx = [xml](Get-Content $TrxPath -Raw)
	$methods = @{}
	foreach ($definition in $trx.TestRun.TestDefinitions.UnitTest) {
		$methods[$definition.id] = "$($definition.TestMethod.className).$($definition.TestMethod.name)"
	}
	$executed = foreach ($result in $trx.TestRun.Results.UnitTestResult) {
		if ($result.outcome -ne 'NotExecuted') { $methods[$result.testId] }
	}
	@($executed | Where-Object { $_ } | Sort-Object -Unique)
}

$summary = New-Object System.Collections.Generic.List[string]
$gateFailed = $false

foreach ($suite in $Suites) {
	$suitePath = if ([System.IO.Path]::IsPathRooted($suite)) { $suite } else { Join-Path $repo $suite }
	$name = Split-Path $suite -Leaf
	$trxName = "$name.trx"
	Write-Host "=== $name ($Configuration) ==="
	dotnet test $suitePath -c $Configuration --logger "trx;LogFileName=$trxName" --results-directory $ResultsDir
	if ($LASTEXITCODE -eq 0) {
		$summary.Add("$name : passed")
		continue
	}

	# @(...) everywhere: a function result with exactly one element is unrolled to a bare string, whose .Count is $null and whose [0..0] slice is its first character.
	$failed = @(Get-FailedTests (Join-Path $ResultsDir $trxName))
	if ($failed.Count -eq 0) {
		$summary.Add("$name : FAILED without a failed test in the results (build error or crashed test host), not retried")
		$gateFailed = $true
		continue
	}

	Write-Host "=== $name : retrying $($failed.Count) failed test(s) once ==="
	$stillFailing = New-Object System.Collections.Generic.List[string]
	for ($i = 0; $i -lt $failed.Count; $i += $BatchSize) {
		$batch = @($failed[$i..([Math]::Min($i + $BatchSize, $failed.Count) - 1)])
		$filter = ($batch | ForEach-Object { 'FullyQualifiedName=' + (ConvertTo-FilterValue $_) }) -join '|'
		$retryTrx = "$name.retry$([int]($i / $BatchSize) + 1).trx"
		dotnet test $suitePath -c $Configuration --no-build --filter $filter --logger "trx;LogFileName=$retryTrx" --results-directory $ResultsDir
		$retryExit = $LASTEXITCODE
		$retryFailed = @(Get-FailedTests (Join-Path $ResultsDir $retryTrx))
		$retryExecuted = @(Get-ExecutedTests (Join-Path $ResultsDir $retryTrx))
		if ($retryExit -ne 0 -and $retryFailed.Count -eq 0) {
			# The retry itself broke (no results): every test of the batch counts as failing.
			$retryFailed = $batch
		}
		# A retry that did not execute a test it was asked to retry (a filter that matches nothing exits 0) proves nothing: that test counts as failing.
		$notRun = @($batch | Where-Object { $retryExecuted -notcontains $_ })
		if ($notRun.Count -gt 0) {
			Write-Host "=== $name : the retry executed $($retryExecuted.Count) of $($batch.Count) retried test(s); not executed: $($notRun -join ', ') ==="
			$retryFailed = @($retryFailed + $notRun | Sort-Object -Unique)
		}
		foreach ($test in $retryFailed) { $stillFailing.Add($test) }
	}

	foreach ($test in $failed) {
		if ($stillFailing -contains $test) { $summary.Add("$name : RETRIED, FAILED AGAIN  $test") }
		else { $summary.Add("$name : retried, passed the second time  $test") }
	}
	if ($stillFailing.Count -gt 0) { $gateFailed = $true }
	else { $summary.Add("$name : passed after retry ($($failed.Count) flaky test(s) above)") }
}

Write-Host ''
Write-Host '=== Gate summary ==='
$summary | ForEach-Object { Write-Host $_ }
if ($gateFailed) {
	Write-Host 'GATE FAILED'
	exit 1
}
Write-Host 'GATE PASSED'
exit 0
