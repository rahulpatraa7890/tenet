# Spike T0.6 — start time of an AOT `tenet hook`

Date: 2026-11-25. Machine: Windows 11 x64 (dev machine), .NET SDK 10.0.404, Native AOT win-x64.
Code: `spikes/HookStartSpike` (throw-away) and `spikes/HookStartSpike/measure.ps1`.

## What was measured

`tenet-hook-spike hook claude-code post-tool-use` does what every real hook call must do before its own work:
parse the arguments with System.CommandLine, read the JSON payload on stdin (source-generated System.Text.Json),
open `.tenet/tenet.db` (`journal_mode=WAL`, `busy_timeout=5000`), check `schema_version`, exit 0.
Published with `-warnaserror`: **0 warnings**, 4.1 MB exe + `e_sqlite3.dll`.

Each run is timed from a separate process the way an AI tool runs a hook: start the process, write the payload to
stdin, close stdin, read stdout, wait for exit. 100 runs after one unmeasured first run.

## Result

| Binary | First run | Median | p95 | Max |
|---|---|---|---|---|
| hook spike (open DB, read schema) | 146.3 ms | **24.5 ms** | **34.2 ms** | 59.3 ms |
| `tenet --version` (baseline) | 37.9 ms | 19.9 ms | 27.7 ms | 43.7 ms |

**Target (< 100 ms) is met** for every launch after the first: p95 34 ms, worst of 100 runs 59 ms.

## The first launch

The 146 ms first run was split into its two causes:

| Case | First-call time |
|---|---|
| Warm exe, brand-new database (5 tries) | 48.3, 33.1, 31.6, 31.4, 29.4 ms |
| Brand-new copy of the exe, existing database (3 tries) | 239.5, 247.8, 289.2 ms |

Creating the database costs little. The slow first call is the **first launch of an executable file Windows has not
seen before** (Microsoft Defender / SmartScreen check); after that the file is cached and later launches are fast.
For users this happens once after each install or upgrade, not per session. Signing the binaries (T6.2) is the
usual way to keep that check short; it should be re-measured then.

## Consequences

- R-PERF-1's 100 ms start target is reachable with the slim composition root: argument parsing, JSON and SQLite open
  add only ~5 ms over a bare `--version`.
- A hook entry's 2 s timeout (§3.1) leaves ample room even for the one-off first launch.
- Not measured here: macOS and Linux (T4.12 adds the cross-OS CI timing test), a database with real data, and
  ingesting transcript lines.
