# ISSUE.021: Reading session files on the UI thread freezes the daemon

**Status:** Fixed 2026-12-30 (approved in Focus item A11 of "Separating session output"). First seen 2026-11-26.
**Affects:** every daemon client (WPF, Tessyn Web): while it lasts, no request is answered.

## Symptom

The app stops responding, mostly after the daemon started and sometimes after a search in the session tree. Requests time out after 30 seconds. On 2026-11-26 the session "HSE-137 Stripe customer portal" opened with an empty Focus panel although it had open items, because `attention.list` had timed out.

## Evidence

- `%AppData%\TessynDesktop\diag\hang-*.txt`: all 20 dumps of December 2026 show the UI thread reading session files in `SessionActivityService`. 16 come from `tree.snapshot` (the full tree a client loads when it connects), 4 from `tree.search`. The dump of 2026-11-26 is a search.
- Longest stalls found in the daemon logs: 44 s (2026-11-26) and 25 s (between 2026-12-23 and 2026-12-29).

## Root cause

1. The daemon serves TDCP requests on its UI thread.
2. The tree, the recent list, the tags and the search ranking need the last activity of many sessions. `SessionActivityService` reads it from the end of each session file and caches it by file length and write time, but only in memory. After a daemon start the cache is empty, so the first such request reads hundreds of files.
3. Until those reads finish, the UI thread can't answer anything else.

## Fix

- `SessionActivityServiceExtensions.WarmAsync` loads the activity cache on the thread pool, four files at a time (`Constants.Remote.ActivityWarmParallelism`). `tree.snapshot`, `tree.workers`, `recent.list` and `tags.search` await it before they build their answer. The answer itself is still built on the UI thread, where it now only compares file stamps.
- `tree.search` ranks on the thread pool, and so does its file-scan fallback.

The first request after a start still has to read the files, so its own answer can take a while. Other requests are answered meanwhile.

## Tests

`RemoteActivityThreadTests`: for each of the five methods, the caller's thread never reads session activity cold.
