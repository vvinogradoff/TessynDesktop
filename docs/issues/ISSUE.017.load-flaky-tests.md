# ISSUE.017: Tests that fail only under full-suite or whole-PC load (flaky core, WPF unit and WPF E2E tests)

**Status:** Draft, awaiting the Architect. No fix is made before his approval.
**Affects:** `code\TessynDesktop.Tests` (5,817 tests on master `3b632bb`), `code\TessynDesktop.WPF.Tests` (3,203 tests), `code\TessynDesktop.WPF.E2E.Tests` (217-218 tests, `tools\e2e\Run-WpfE2E.ps1`). Related: the release gate `tools\release\Invoke-GatedTests.ps1` (FR.35).

## Summary

Three sessions (the supervisor session e17b5207, the "OpenRouter Model test" session 078e45b8, and their workers) hit the same family of failures on 2026-12-03 and 2026-12-04. Each full parallel run fails one to six tests, a different set every time. Every one of them passes when run alone or on rerun, and also on an unchanged baseline. No product defect was found behind any of them. The cost is real: each flake sends a worker or the supervisor into an investigation, a rerun and a "baseline noise" note. This draft lists the symptoms, the common causes, diagnostics and proposed remedies. Nothing is fixed yet.

## Symptoms

All "passes alone" entries: reported by the sessions, not re-run by the author of this draft (no tests were run).

| Suite | Test (class, method, file) | Failure | Frequency | Passes alone |
|---|---|---|---|---|
| Core | `ElevatedRunWrapperTests.Stop_TheStopFileKillsTheWholeTreeWithinSeconds_TC_ER_35` (`Services\ElevatedRuns\ElevatedRunWrapperTests.cs:203`) | Wall-clock assertion: the tree must die in under 8 s after the stop file (line 215); also needs the ping child to exist after a fixed 2 s wait | 1 run on 2026-12-04 | Yes |
| Core | `ElevatedRunWrapperTests`, the `TC_ER_33` group (`Verbatim_TheCommandRunsExactlyAsGiven_TC_ER_33` theory, two more `Verbatim_*_TC_ER_33` facts, lines 154-183) | Win32 Access denied while spawning PowerShell/cmd in a temp folder | Long-standing "baseline noise", several runs | Yes |
| Core | `PassThroughTests.TC_AM_48_*` (two methods, lines 32, 55) and `TC_AM_49_*` (two methods, lines 68, 96) (`ApiModels\Gateway\PassThroughTests.cs`) | `TC_AM_48` failed in 1 ms (so not a timeout: an early exception, cause not captured); `TC_AM_49` failed once (which method is not recorded) | 1 run each | Yes |
| Core | `SchedulerServiceTests.CronRearm_AfterFire_AdvancesFireAtUtcAndIncrementsFireCount` (`Services\SchedulerServiceTests.cs:324`) | `svc.Start()` then a fixed `Task.Delay(300)` (line 336) before asserting the re-armed `FireAtUtc` and `FireCount`; a starved thread pool misses the 300 ms window | 1 run (the "CronRearm" test of the reports) | Yes |
| Core | `SessionLastActivityScanOrderTests` (`Services\SessionLastActivityScanOrderTests.cs`) | Timing or file-stat-overlap assertion; the exact method is not recorded (`Task.Delay(100)` then `Assert.False(started.Task.IsCompleted)` at lines 143-144 is the likeliest candidate, reported, not verified) | 1 run | Yes |
| Core | `ClaudeSessionIndexUpkeepTests.X6_DeferredPasses_RetryTheLiveFile_AreBounded_AndNeverOverlap` (`Services\ClaudeSessionIndexUpkeepTests.cs:791`) | Timing: polls with 20-50 ms delays and a `quiet * 3` wait (lines 806-844). The release work already made the X6 tests timing-robust once (`af03f37`, on master); still flaky under load | 1 run | Yes |
| Core | `ApiRouteStreamingTests` (`ApiModels\Routing\ApiRouteStreamingTests.cs`, `IDisposable`, uses `Thread.Sleep(500)` at line 33 and `Task.Delay` 1500/300) | File-lock failures; 2 tests in the 5,625-test run reported in `.orch-work\20-settings.md` | 1 run | Yes (rerun) |
| WPF unit | `FocusCardTextViewTests.TC_FX_02_CtrlA_SelectsTheCardsTextOnly_AndCopyKeepsTheParagraphBreaks` (`FocusCardTextViewTests.cs:117`) | Copied text empty: `Clipboard.Clear()` / `Clipboard.GetText()` (lines 138-140) hit `CLIPBRD_E_CANT_OPEN` while the clipboard is busy or Windows is locked | Intermittent; see memory note `clipboard-tests-fail-when-locked` | Yes |
| WPF unit | Whole test host | Once, after 1,430 tests: `CLR: Assert failure ... Attempt to execute managed code after the .NET runtime thread state has been destroyed` (`ceemain.cpp`). Not reproduced with `--blame`; the full suite then passed (3,203 tests) | 1 time | n/a (full rerun passed) |
| WPF unit | Whole test run | One earlier run hung at 0% CPU (stale testhost, access denied on relaunch), `.orch-work\20-settings.md` | 1 time | Not reproduced |
| WPF E2E | Run `8d077dd4`, 211 of 217 passed: `TC_AM_81` | `IOException`: the transcript file was in use while the test read it | 1 | Yes (rerun `1470299b`) |
| WPF E2E | `TC_CX_40` | "The app did not start", with UI-thread stalls | 1 | Yes |
| WPF E2E | the Colours tab test | "The app did not open the session", after a 3.6 s UI stall | 1 | Yes |
| WPF E2E | `TC_PW_90` | Four paths did not render inline | 1 | Yes |
| WPF E2E | `HostProcessE2ETests` (`HostProcessE2ETests.cs`) | The host did not exit in time | 1 | Yes |
| WPF E2E | `ElevatedRunE2EEnvTests` (`ElevatedRunE2EEnvTests.cs`) | The outcome delivery was not there yet | 1 | Yes |
| WPF E2E | Run `ed10693c`, 216 of 218 passed: `WpfHtmlPreviewE2ETests.TC_LK_45_46_...` and `WpfInlineVideoE2ETests.A_file_without_a_frame_...` (`WpfHtmlPreviewE2ETests.cs`, `WpfInlineVideoE2ETests.cs`) | WebView2 render waits timed out | 1 each | Yes (both passed in `8d077dd4`) |
| WPF E2E | Earlier whole run, `.mm-work\A4-htmlopen.md` | Aborted after 141 passed: "Test host process crashed" right after `WpfSettingsE2ETests`; no failing test seen. Similar to the unit-test host crash above | 1 time | Not rerun |

Other sessions were active on the PC during the E2E runs, and so was Ollama (observed at the rerun request: about 30 % CPU, 14 `claude`, 10 `dotnet` and 20 `node` processes, and Ollama).

### Already resolved (not part of the open set)

- 14 junction and attachment "access denied" tests in the core suite: `f107ebb` (on master; the core suite passed 5,619 of 5,619 on the focus-guard merge `e5b8fd4`).
- 2 `Tessyn.Web.Tests` AuthHardening tests: `3d742cc` (on master; `Tessyn.Web.Tests` passed 187 of 187 on `e5b8fd4`).

## Common causes

1. **Process-spawn races and Access denied under parallel load.** `ElevatedRunWrapperTests` starts real `cmd`/`powershell` children in per-test temp folders. With thousands of tests in parallel, a Win32 Access denied on spawn points to an outside actor holding the freshly written file or folder: Windows Defender real-time scanning, or a shard/file lock. Cause not proven; see Diagnostics.
2. **Wall-clock timing assertions.** Fixed sleeps followed by an assertion (`Task.Delay(300)` in `CronRearm_...`, `Task.Delay(2000)` and `< 8 s` in `TC_ER_35`, `Task.Delay(100)` in the scan-order tests, `quiet * 3` in `X6_...`). When the thread pool or CPU is saturated the work simply has not run yet. The upkeep tests use `Task.Delay` and `Stopwatch`, not `TimeProvider`; whether the code under test accepts a `TimeProvider` was not verified per class.
3. **File locks on files being written.** `TC_AM_81` reads a transcript while the app still writes it; `ApiRouteStreamingTests` hit locks on temp files. A reader opened without `FileShare.ReadWrite`, or a delete racing a still-open writer, fails only when timing is unlucky.
4. **WebView2 render waits under CPU and GPU contention.** The E2E render tests wait for a DOM state with a fixed deadline. A busy PC (other sessions, Ollama using GPU and CPU) delays WebView2 init and first paint beyond it. UI-thread stalls of 3.6 s were seen in the logs of the failing runs.
5. **Clipboard contention.** The WPF `Clipboard` is a process-wide OS resource. `CLIPBRD_E_CANT_OPEN` comes from another process holding it or from a locked Windows session (LogonUI). Environmental; the test cannot tell this from a product bug.
6. **STA thread teardown in WPF tests.** Likely cause of the `ceemain.cpp` assert (reported, not proven): a WPF object (`HwndSource`, `Dispatcher`, a `Window`) created on an STA test thread that is not shut down before the thread ends, so finalizers or queued dispatcher work run managed code after the thread state is destroyed. Did not reproduce under `--blame`.

## Diagnostics to run

- **Defender (TC_ER_33).** Right after a failure, read the Windows Defender Operational event log (`Microsoft-Windows-Windows Defender/Operational`) for the failure time: scans or detections touching `%TEMP%` or the test temp roots. Also check whether Defender has real-time protection on for those folders.
- **Spawn failures.** Log the exact Win32 error, the process path and whether the working folder or script exists at the failure moment (today only "Access denied" is recorded). Capture the failing test's own output, not just the summary line.
- **Timing flakes.** Rerun the whole suite with `--blame` and the TRX logger; compare each flaky test's duration in a failing run with its solo duration. Run the full suite once with `MaxParallelThreads` lowered; if the failures vanish, the cause is load.
- **TC_AM_48 failing in 1 ms.** A 1 ms failure is an exception, not a timeout. Rerun with the full stack trace in the TRX.
- **Host crash.** Run with `--blame-crash --blame-crash-dump-type full` and keep the dump; look for live `Dispatcher` or `HwndSource` objects on finished STA threads.
- **E2E.** For each failure, read `%APPDATA%\TessynDesktop\elevated-runs\<id>\output.log` for the UI-stall lines and note what else ran on the PC (other sessions, Ollama).

## Proposed remedies

Each is a proposal for the Architect; none is applied.

| # | Remedy | Fixes |
|---|---|---|
| 1 | An xUnit collection with parallelisation off for the process-spawning classes (`[Collection("ProcessSpawn")]` with `DisableParallelization`) | `ElevatedRunWrapperTests` (`TC_ER_33`, `TC_ER_35`), other tests that spawn real processes |
| 2 | Poll with a deadline instead of fixed sleeps (wait for the condition, generous upper bound); use a fake clock (`TimeProvider`) where the code under test already takes one | `CronRearm_...`, `SessionLastActivityScanOrderTests`, `X6_DeferredPasses_...`, the sleep in `ApiRouteStreamingTests`, the `Task.Delay(2000)` in `TC_ER_35` |
| 3 | In tests that read files being written, open with `FileShare.ReadWrite` and retry briefly on `IOException`; make temp-file cleanup tolerate locks | `TC_AM_81` (E2E), `ApiRouteStreamingTests` |
| 4 | E2E render waits on an explicit signal (a log line or an event from the app) with a longer deadline under load, instead of DOM polling | `WpfHtmlPreviewE2ETests.TC_LK_45_46_...`, `WpfInlineVideoE2ETests.A_file_without_a_frame_...`, `TC_PW_90`, `TC_CX_40`, Colours tab test, `HostProcessE2ETests`, `ElevatedRunE2EEnvTests` |
| 5 | Clipboard tests mark themselves inconclusive (skip) when the clipboard cannot be opened, with a short retry first | `FocusCardTextViewTests.TC_FX_02_...` |
| 6 | Shut the Dispatcher down (`InvokeShutdown`, then join the thread) in WPF view tests before the STA thread ends | the `ceemain.cpp` host crash; the aborted E2E run, if the same cause |
| 7 | A local "rerun the failed tests once" wrapper, the same logic as the release gate | Any remaining one-off flake in day-to-day runs |
| 8 | A Defender exclusion for the test temp folders, only if the Defender diagnostic confirms the cause | `TC_ER_33` Access denied |

**What mitigates this today.** `tools\release\Invoke-GatedTests.ps1` runs each gating suite once; when it fails it reads the failed tests from the TRX and reruns only those once (`dotnet test --no-build --filter "FullyQualifiedName=A|FullyQualifiedName=B..."`, in batches; theory cases rerun by method). The gate fails only for a test that also fails in the retry. A failure with no failed test in the TRX (build error, crashed test host) fails at once, not retried, so the host crash above would fail a release gate run. A retried test that the filter did not execute counts as failing. Day-to-day runs and the WPF E2E script have no such retry.

## Status

Draft, awaiting the Architect. No fix is made before his approval. Verified by the supervisor session (e17b5207) on 2026-12-03/04: the commits `f107ebb`, `3d742cc` and `af03f37` are on master; the E2E logs of runs `8d077dd4`, `1470299b` and `ed10693c` were read; `TC_AM_48` and `TC_ER_35` passed alone twice each, `TC_FX_02` passed alone, the six E2E failures of `8d077dd4` all passed on rerun `1470299b` (and on the unchanged baseline), and the WPF suite passed 3,203 of 3,203 after the host crash. Reported by the "OpenRouter Model test" session, not re-run here: `TC_AM_49`, `CronRearm_...` and `SessionLastActivityScanOrderTests` passing alone. Still open: the exact failing method of `TC_AM_48`/`TC_AM_49` (two methods each) and of `SessionLastActivityScanOrderTests`.

## References

- Runs: WPF E2E `8d077dd4` (211/217), rerun `1470299b` (all 6 passed), `ed10693c` (216/218); logs in `%APPDATA%\TessynDesktop\elevated-runs\<id>\output.log`.
- Commits: `3b632bb` (master at the time), `f107ebb` (junction/attachment access-denied tests), `3d742cc` (AuthHardening tests), `af03f37` (X6 timing robustness).
- Reports: `.orch-work\20-settings.md` (ApiRouteStreaming file locks, 0% CPU WPF test hang), `.mm-work\A4-htmlopen.md` (aborted E2E run, host crash).
- Release gate: `tools\release\Invoke-GatedTests.ps1` (FR.35).
- Related: `docs\issues\ISSUE.016.idle-memory-and-cpu-code-index-and-session-cache.md` (format model only).
