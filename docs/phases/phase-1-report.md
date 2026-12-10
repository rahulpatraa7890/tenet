# Phase 1 report — Capture + store

Date: 2026-12-10. Written per `.claude/skills/tenet-close-phase` (S-10) against `main` at `b1fe899` (merge of
`fix/single-file-sqlite`). All 19 tasks (T1.1 … T1.19) are ticked in `docs/requirements/PLAN.md` and merged into
`main`. Gate 1 is judged with the owner's decisions G1-a … G1-d (`docs/DECISIONS.md`, 2026-12-10).

**Gate 1 result: PASSED on all nine gate items**, with the limits stated under items 3, 5, 6 and 8. The reviews that git
cannot show are confirmed by the owner (S-10 step 3, below). The osx-arm64 AOT job of main run 48509733718, which
GitHub cancelled for lack of a runner, has been re-run (attempt 2, still queued when this was written; the same code
passed on all eight RIDs in run 48506559870). Phase 2 has not started; the owner approved wave 1 to start once this
report is merged (S-10 step 7).

## What was built

- Core primitives: `Result`, `ErrorCode`, `IClock`, `Redacted<T>`, domain records and status enums (T1.1);
  `IProcessRunner` with argument lists, timeout and cancellation (T1.2).
- Redaction of every built-in kind of SPEC §8 (14 kinds plus `extra`), linear time on hostile input (T1.3).
- SQLite storage: connection factory (WAL, busy timeout, foreign keys), migration runner with `schema_version`,
  migrations 001 (sessions, events, ai_edits, commits) and 002 (`transcript_missing_noted`), stores that accept only
  `Redacted<T>` input (T1.4, T1.5).
- User and repo config, loaded separately; unknown keys and any `llm` section, endpoint, key or command in the repo
  config are errors (T1.6).
- Claude Code transcript parser, offset-based and tolerant (T1.7); ingest pipeline parse → redact → store with the
  offset advanced in the same transaction (T1.8).
- Hardened `GitClient` (safe global options on every call, filter drivers blanked, `git config -z --list` per CI-a)
  (T1.9); commit capture with `patch_id` de-duplication (T1.10).
- Hook adapters for Claude Code and git, slim composition root, top-level fail-open handler and the 2 s budget
  (T1.11); model resolver per SPEC §7.9 (T1.12).
- Verbs: `tenet hook claude-code session-start|model-switch|post-tool-use|stop`, `tenet hook git post-commit`,
  `tenet sync` (T1.13); rolling redacting log in `.tenet/logs/` (T1.14); `tenet init` (T1.15); `tenet doctor` with the
  Phase 1 checks (T1.16); `tenet uninstall` (T1.17).
- Static rule checks: banned APIs and culture-sensitive calls fail the build (BannedApiAnalyzers, `BannedSymbols.txt`,
  `.editorconfig`) (T1.18); size limits on every read of untrusted data and whole-file writes (T1.19).
- Work outside the task list, each on its own branch and merged after review: the cross-platform CI fix and the
  non-UTF-8 filter-name fix (`fix/ci-cross-platform`, CI-a, a real FR-19 gap on Linux and macOS); the Gate 1 evidence
  tests (`fix/gate1-evidence-tests`, G1-a, G1-b); the Windows config-link fix (`fix/config-symlink-windows`); the
  missing-SQLite-library fix with an AOT smoke test on all eight RIDs (`fix/single-file-sqlite`, SF-a); the Phase 2
  decision documents (`docs/phase2-decisions`, P2-1 … P2-26; documents only).

## Verification at close (S-9, worktree on `b1fe899`, SDK 10.0.404, Windows x64, Debug unless stated)

| Check | Command | Result |
|---|---|---|
| Build | `dotnet build` | `Build succeeded. 0 Warning(s) 0 Error(s)` |
| Tests, run 1 | `dotnet test --no-build` | **1 failed**, 2,134 passed, 25 skipped (exit 1). Hooks 130/0/0, Profiles 84/0/0, Handoff 20/0/0, Capture 188 passed/0 failed/4 skipped, Cli 569/**1**/10, Core 1,143/0/11; Agent and Checks: "No test is available". The failure: `DoctorTests.FR20_HotDatabase_IsAWarning_AndNotOneByteChanges(kind: "journal")` — see open problem 5 |
| Failed test re-run | `dotnet test tests/Tenet.Cli.Tests --no-build --filter "FullyQualifiedName~FR20_HotDatabase_IsAWarning_AndNotOneByteChanges"`, three times | 2/2 passed each time |
| Tests, run 2 | `dotnet test --no-build` | **0 failed**, 2,135 passed, 25 skipped (exit 0). Hooks 130/0/0, Profiles 84/0/0, Handoff 20/0/0, Capture 188/0/4, Cli 570/0/10, Core 1,143/0/11; Agent and Checks: "No test is available" (no tests until Phases 2–4) |
| Release-only test | `dotnet test tests/Tenet.Core.Tests -c Release --filter "FullyQualifiedName~RedactorHookBudgetTests"` | 91 passed, 0 failed (T1.19: 400 KB of each hostile input within the 2 s hook budget; compiled only in Release, which is why CI's Core count is 91 higher than the local Debug count) |
| Architecture tests | `dotnet test tests/Tenet.Core.Tests --no-build --filter "FullyQualifiedName~Architecture"` | 221 passed, 0 failed, 0 skipped (includes the R-ARCH-8 project-reference test and the T1.18 banned-API probe build) |
| AOT publish | `dotnet publish src/Tenet.Cli -c Release -r win-x64 /p:PublishAot=true -warnaserror` (vswhere on `PATH`) | succeeded, so 0 warnings; `tenet.exe` 9,347,584 bytes plus `e_sqlite3.dll` 1,978,880 bytes; `tenet.exe --version` prints `0.1.0` |
| Package audit | `dotnet list package --vulnerable --include-transitive` | all 16 projects: "has no vulnerable packages given the current sources" |
| Main CI, run 48509733718 on `b1fe899` | `gh run watch` / `gh run view` | conclusion **failure**, but no build or test failed: build and test **success** on windows-latest, ubuntu-22.04 and macos-latest (each including the separate `Category=HookProcess` step, 4 passed); AOT publish **success** for win-x64, win-arm64, osx-x64, linux-x64, linux-arm64, linux-musl-x64, linux-musl-arm64; AOT publish osx-arm64 **cancelled** after 15 minutes in the queue ("The job was not acquired by Runner of type hosted even after multiple attempts"; macOS arm64 capacity), so it never ran. Counts (passed/failed/skipped): Windows Core 1,243/0/2, Cli 574/0/2, Capture 191/0/1; Linux and macOS Core 1,234/0/11, Cli 573/0/3, Capture 190/0/2; Hooks 130, Profiles 84, Handoff 20 on all three. The same source tree (`git diff --stat 9db6f6d b1fe899` lists 7 files, all documents) passed every job, osx-arm64 included, in run 48506559870 on the branch tip `9db6f6d`. Main runs on `fc7262e` (48498087396) and `8489fe5` (48500644314) were all green. The cancelled job has been re-run (attempt 2, queued at the time of writing; result not seen here) |

The 25 local skips are all tests that need a symbolic link (this machine may not create one), a FIFO, `/dev/zero` or
the Unix file mode. The Windows-only short-name and verbatim-path tests ran. No test was newly skipped.

Rules review of the diff (S-9 step 5): the only change is this report. No code, no package, no public-contract change,
so no `CHANGELOG.md` entry.

## Gate 1, item by item

Gate text (PLAN.md): *acceptance rows FR-1, FR-2, FR-3, FR-15, FR-16, FR-20 pass, and the config and git parts of
FR-19; AOT publish is warning-free; a real Claude Code session on this repo is captured end to end with no visible
delay; the session's model is recorded.*

| # | Gate item (SPEC §10 row) | Status | Evidence |
|---|---|---|---|
| 1 | FR-1, FR-2: a fixture transcript fed through the hook in three chunks yields the same events and AI edits as one full read; no duplicates; a missing or lagging transcript causes no error | **MET** | Process level (G1-b): `HookProcessTests.FR01_TenetHookProcess_WithAValidTranscript_ExitsZero_AndCapturesTheExpectedRows` runs the real `tenet hook claude-code` three times (session-start, post-tool-use, stop) as the transcript grows, each exit 0 with no output, 5 events and 2 AI edits stored once, offset at the end. Chunks = one read: `TranscriptIngestTests.FR01_FR02_TranscriptFedInThreeChunks_StoresWhatOneFullReadStores`, `ClaudeCodeTranscriptParserTests.FR01_RealFixtureInThreeChunks_EqualsOneFullRead`, `ITranscriptParserContractTests.FR01_ChunkedReads_AtEveryCutPoint_EqualOneFullRead`. No duplicates: `FR01_TwoParallelIngests_OfOneSession_StoreEachLineOnce`, `HookCaptureTests.FR01_TwoHookCalls_StoreEachLineOnce`. Missing / lagging: `FR01_MissingTranscript_IsLoggedOncePerSession_AndIsNoError`, `FR01_LaggingTranscript_HalfWrittenLastLine_WaitsForTheNextCall_WithoutAnError`. 67 distinct `FR01_` and 12 `FR02_` tests; all passed locally and in CI (Windows, Linux) |
| 2 | FR-3: unknown fields, an unknown event kind and one corrupt line are ingested with warnings and exit 0 | **MET** | Process level (G1-b): `HookProcessTests.FR03_TenetHookProcess_WithCorruptLinesInTheTranscript_ExitsZero_StoresTheGoodLines_AndLogsTheRest`, `FR03_TenetHookProcess_WithAnEntirelyCorruptTranscript_ExitsZero_AndKeepsWorking`. Parser: `ITranscriptParserContractTests.FR03_UnknownFields_AreIgnored`, `FR03_UnknownLineKind_IsSkippedWithAWarning_AndParsingContinues`, `FR03_CorruptLine_IsSkippedWithAWarning_AndParsingContinues`, `ClaudeCodeTranscriptParserTests.FR03_FormatDrift_IsReadWithTwoWarnings`. Real session: 19 lines skipped as `UnknownLineKind` and logged, hooks exit 0 (item 8) |
| 3 | FR-15: every built-in secret kind is redacted in the database, logs, rule test files and LLM requests of an end-to-end test | **MET as scoped by G1-a** (database and logs; rule test files and LLM requests do not exist before Phase 3) | `EndToEndRedactionTests.FR15_EverySecretKind_ThroughCapture_ReachesNeitherTheDatabaseNorTheLogs`: a fake secret of every `RedactionKind` through the capture hooks; no value in any column of any table, any file under `.tenet/` or the hooks' output. Per kind: `RedactorTests` and related (88 distinct `FR15_` tests). Real session: a secret-pattern scan of `tenet.db*` and the logs found 0 hits (coordinator). The rule-test-file and LLM-request parts stay open until Phases 3 and 2 |
| 4 | FR-16: `init` keeps husky, lefthook, the pre-commit framework, `core.hooksPath` and an existing script; every hook entry has a timeout; a second run changes nothing | **MET** | `GitHookManagerTests.FR16_Husky_TenetIsAddedToTheHuskyScripts`, `FR16_Lefthook_TenetCommandIsAddedAndTheRestKept`, `FR16_PreCommitFramework_LocalTenetHooksAreAddedAndTheRestKept`, `FR16_CoreHooksPathInsideTheRepository_ScriptsThereAreAddedTo`; `InitTests.FR16_ExistingPreCommitScript_IsKeptAndTenetGoesRightAfterTheInterpreterLine`, `FR16_SettingsJsonWritten_HasEveryEntryWithItsTimeout`, `FR16_RunTwice_SecondRunChangesNothing`. 71 distinct `FR16_` tests; one (`GuardedFilesTests.FR16_Write_ToAFileLink_…`) skipped locally (no link), runs in CI. Real use: `tenet init` + `tenet doctor` all `ok` in the clone and in a throw-away repository |
| 5 | FR-20, Phase 1 parts (G1-c): `doctor` reports an edited hook entry and a forbidden config key with a fix hint; `uninstall` restores hook configs and git hooks byte for byte | **MET, with the limit stated** | Limit: only `FR20_ForbiddenKeyInRepoConfig_Fails_WithTheReasonAndAFixHint` asserts the fix hint (`Fix:`). `FR20_EditedClaudeCodeEntry_Fails` and `FR20_AlteredMarkedLineInAGitHook_Fails` assert the failure and its text but not the hint, although the code prints one (`src/Tenet.Cli/Doctor/ClaudeCodeHooksDiagnostic.cs` line 59: "Fix it by hand, or remove it and run `tenet init` again."); open problem 9. By construction every failed or warning result carries a hint: `DiagnosticResultTests.FR20_AProblem_NeedsAFixHint` shows `DiagnosticResult.Fail` and `Warn` refuse an empty hint. Tests: `DoctorTests.FR20_EditedClaudeCodeEntry_Fails`, `FR20_ForbiddenKeyInRepoConfig_Fails_WithTheReasonAndAFixHint`, `FR20_AlteredMarkedLineInAGitHook_Fails`; `UninstallRoundTripTests.FR20_ExistingGitHookScripts_AreRestoredByteForByte`, `FR20_Lefthook_ConfigIsRestoredByteForByte`, `FR20_PreCommitFramework_ConfigIsRestoredByteForByte`, `FR20_ExistingClaudeSettings_AreRestoredByteForByte`, `FR20_UninstallTwice_SecondRunChangesNothing`. 171 distinct `FR20_` tests. "Missing ast-grep" and "failing rule test" are deferred by T1.16-a to T3.x / T6.1 and are **not** judged here. One local failure in run 1 was a test defect, not the behaviour (open problem 5) |
| 6 | FR-19, config and git parts: a repo config with an `llm` section is rejected; a hostile repo's `core.fsmonitor`, external diff and textconv run during no Tenet verb | **MET by construction; verb-level test missing** | Config: `YamlRepoConfigTests.FR19_HostileLlmEndpoint_IsRejectedWithAnExplanation`, `FR19_EndpointKeyOrCommand_IsRejectedWithAnExplanation`, `FR19_ForbiddenKeyBehindAnAlias_IsRejected`, `FR19_RejectionMessage_DoesNotEchoTheValue`. Git: `HostileRepositoryTests.FR19_HostileRepository_GitClientRunsNoneOfItsScripts`, the liveness test `FR19_HostileFixtureIsLive_PlainGitRunsTheMarkerScripts`, `HostileFilterNameTests` (including the non-UTF-8 filter name, CI-a), `HostileSubmoduleTests`, `HostilePartialCloneTests`, `GitClientCommandLineTests`. Limit: "during any Tenet verb" rests on construction — every git call goes through `GitClient` / `GitIndex` (one hardened builder) and `Process.Start` is banned outside `SystemProcessRunner` (RS0030, T1.18, proven by the probe build). No test runs a whole verb (`tenet sync`, `tenet hook git post-commit`) inside the hostile fixture |
| 7 | AOT publish is warning-free | **MET** | Local win-x64 publish with `-warnaserror` succeeded on `b1fe899` (above). CI run 48509733718: 7 of 8 RIDs succeeded with `-warnaserror` and the smoke test (`.github/scripts/aot-smoke.sh` opens a database with the published binary); osx-arm64 was cancelled before it started (runner capacity). For osx-arm64 the evidence is run 48506559870 on `9db6f6d`, whose code is identical to `b1fe899`: all 8 RIDs green |
| 8 | A real Claude Code session on this repo is captured end to end with no visible delay | **MET, with the limits stated** | Per G1-d in a separate clone, `D:\tenet-gate1` (clone of `main` at `fc7262e`), AOT win-x64 `tenet.exe` + `e_sqlite3.dll`, after `tenet init`; `tenet doctor` all ok. Read-only query of `.tenet/tenet.db` (node 24 `node:sqlite`, `readOnly: true`), re-run for this report: session `ebd8acde…` claude-code, status `ended`, events user_msg 1, tool_call 2, ai_msg 1, **no** `ai_edits` row (Claude edited with Bash `sed`; open problem 1); session `0d967232…` claude-code, status `ended`, events user_msg 1, tool_call 1, edit 1, ai_msg 1, one `ai_edits` row (file `README.md`, `before_hash` set, `after_text` `<!-- Gate 1 clone -->`, source `live`). Both offsets end where the Stop hook ran; the transcript lines written after it are Claude Code bookkeeping only (`stop_hook_summary`, `turn_duration`, `cost-state`, `last-prompt`, `data-flow-records`, `api-request-route`), which a later `tenet sync` reads. No commit was made in the session (`commits` 0). Delay: the session was run by the coordinator, who reported no delay; no stopwatch measurement was made in it. Measured for this report with the AOT build of `b1fe899` in a throw-away repository after `tenet init`: post-tool-use 64–165 ms, stop 80 ms; 20 session-start calls, each a new session reading a 33.7 KB transcript: min 211, median 244, p95 460, max 522 ms. Every call exit 0, well inside the 2 s budget of SPEC §3.3; first launches include the Windows Defender check (Phase 0 open problem 4) |
| 9 | The session's model is recorded | **MET** | Both real sessions: `model = claude-opus-5-5` in `sessions` and in the `ai_edits` row. Tests: `HookCaptureTests.FR01_FR02_FR13_PostToolUse_IngestsTheTranscript_AndTakesTheModelFromIt`, `HookProcessTests.FR01_…` (asserts the model), `SessionModelResolverTests` |

### Phase-level checks (S-10 steps 1–3)

| Check | Status | Evidence |
|---|---|---|
| Every Phase 1 task ticked | **MET** | PLAN.md: T1.1 … T1.19 all `[x]` |
| Every task merged into `main` | **MET** | Merge commits on `main`: T1.1 `950883f` + `7b689a9`, T1.2 `34259d6`, T1.3 `9a6dcf3`, T1.4 `7ab5da4`, T1.5 `6e245ca`, T1.6 `4bdaf2d`, T1.7 `9dfb0fd` + `a297988`, T1.8 `d1fc05b`, T1.9 `57e0b3d`, T1.10 `b35b705`, T1.11 `e40840d`, T1.12 `b693817`, T1.13 `6cf04b4`, T1.14 `97d4ea2`, T1.15 `492fce5`, T1.16 `37c1f38`, T1.17 `3e7ee68`, T1.18 `fe6ba2e`, T1.19 `82caac8` |
| Reviewed by someone other than the author; owner review for R-REV-4 tasks | **MET by the owner's confirmation** (git alone cannot show it) | Owner, 2026-12-10, relayed by the coordinator: "Yes, I confirm" that T1.3, T1.4, T1.6, T1.7 and T1.10 were each reviewed by someone other than the author before merging; the owner states this closes S-10 step 3. Owner review (R-REV-4): asked "did you personally review or approve the security-sensitive tasks (T1.3 redaction, T1.6 config, T1.11 hook adapters, plus the git hardening, the T1.19 limits, and the symlink and single-file fixes)?", the owner answered on 2026-12-10, through the coordinator, "Yes, I approved them". That answer covers only what the question named: T1.3, T1.6, T1.11, the git hardening (T1.9), T1.19, `fix/config-symlink-windows` and `fix/single-file-sqlite`. Owner approval of T1.15 and T1.18 rests on their DECISIONS records instead: T1.15 "approved at merge" (DECISIONS line 168), T1.18 "approved at review" (DECISIONS line 75). The CI workflow change of `fix/gate1-evidence-tests` (the separate `Category=HookProcess` step) is covered only by owner decision G1-b, which says how that step works, not by an explicit owner review of the workflow change. With these, owner review is MET by the owner's confirmation and records. The rest of this cell is what git and DECISIONS show on their own. Every merge commit has the same git author, so git cannot show who reviewed. Commits that answer a review exist for T1.1 (`task/T1.1-review`, "address T1.1 review findings"), T1.2 ("harden process runners after review"), T1.5, T1.8, T1.9, T1.13, T1.16, T1.17, T1.18, T1.19. `docs/DECISIONS.md` records reviews: T1.5 review and re-review (owner), T1.11 review, T1.8 re-review, T1.9 security review (REQUEST CHANGES), T1.12 review, T1.13 re-review and final review, T1.14 review (REQUEST CHANGES), T1.15 security review and re-review ("approved at merge"), T1.16 security review ("approved at review"), T1.17 review, T1.18 ("approved at review", owner), T1.19 review (owner, S2/S3), CI-a (owner). No review record was found in git or DECISIONS for T1.3, T1.4, T1.6, T1.7 and T1.10; those five are covered by the owner's confirmation above |

## Open problems

1. **Shell-made AI edits are not captured.** SPEC makes only Edit / Write tool calls into AI edits, so an edit Claude
   makes through Bash (`sed`, `echo >`, a script) is a `tool_call` event with no `ai_edits` row, as in real session 1.
   Phase 2's correction detection will not see those edits. A known v1 limitation; a change needs a SPEC decision.
2. **`e_sqlite3` ships beside the executable** (SF-a). `tenet` alone fails: a hook fails open naming the library,
   `doctor` reports it, other verbs exit 3. The first real session attempt (13:18) failed open with
   `TypeInitializationException` because only `tenet.exe` was copied; that led to the fix. T6.1 must put the library
   in every release archive; the CI smoke test (`.github/scripts/aot-smoke.sh`) guards it until then.
3. **Unix-only tests never run locally.** On this Windows machine 25 tests skip: symbolic-link tests (no permission
   to create links), FIFO tests, `/dev/zero`, the Unix file-mode test. They run only in CI on Linux and macOS (and the
   link tests on the Windows runner). A red CI run is the only signal for them.
4. **Timing tests are sensitive to load.** Main CI failed on `59e0132` (T1.19 tick) with
   `SqliteConnectionFactoryTests.Write_WhileAnotherConnectionHoldsTheWriteLock_FailsWithinTheBusyTimeout` on macOS
   (10 s), and earlier flaky-timing fixes were needed (`fix/flaky-timing-tests`, `-2`, `fix/flaky-redactor-timing`).
   The hook-process tests are isolated (G1-b); the busy-timeout test is not.
5. **New flaky test found at close.** `DoctorTests.FR20_HotDatabase_IsAWarning_AndNotOneByteChanges` asserts that
   the doctor output does not contain `999` (`HotDatabase.VersionInWal`), but the output contains the random
   temporary folder name (here `tests-init-c7e00a072cfe419992045f198f0048cc`), which holds `999` by chance. The
   behaviour is right; the assertion is too broad. It failed once in run 1 and passed in three re-runs. Being fixed
   on branch `fix/flaky-hot-database-test`; not fixed here (report only).
6. **Two main CI runs after T1.19 were red** (`59e0132`, `67e867b`): the Windows link-measurement failure in
   `ConfigLinkTests.UserConfigThatIsASymlink_IsRead`, fixed by `fix/config-symlink-windows`, and the macOS timing
   failure (problem 4). Main was green on `fc7262e` and `8489fe5`; on `b1fe899` only the osx-arm64 AOT job did not
   run (cancelled, no runner). Branch protection for green CI (R-REV-6) is still not on.
7. **FR-19 "during any Tenet verb"** is proven by construction, not by a verb-level hostile-repository test (gate
   item 6). Such a test would be cheap insurance; T4.14 is the network counterpart.
8. **FR-15 is open for rule test files and LLM requests** until Phases 3 and 2 build them.
9. **FR-20 fix hint is asserted for one broken fixture only** (gate item 5). The doctor tests for an edited Claude
   Code hook entry and an altered git hook line do not assert the fix hint the code prints. A test to add on a `fix/`
   branch.

## Differences from the documents (all recorded or approved)

- Gate 1 is judged with G1-a … G1-d: FR-15 on the database and logs only; FR-1 and FR-3 by process-level tests; FR-20
  on its Phase 1 parts (T1.16-a); the real session in a clone, not in `D:\tenet` (`tenet init` writes AGENTS.md,
  which AGENTS.md §7 protects).
- T1.18 and T1.19 were added to Phase 1 by the owner on 2026-11-27 (DECISIONS).
- Work outside the task list (CI fix, Gate 1 evidence tests, the Windows link fix, the SQLite-library fix, Phase 2
  documents) went through branches and review and is recorded in DECISIONS (CI-a, G1, SF-a, P2-1 … P2-26).
- The native SQLite library stays beside the executable (SF-a), as the T0.5 spike chose; static linking was not
  chosen. TECH_STACK.md and SPEC §2 updated.
- Migration 002 (`transcript_missing_noted`) exists, so Phase 2 migrations are numbered in merge order (P2-1).

## Next

The owner approved (2026-12-10) starting Phase 2 (Corrections) wave 1 once this report is merged into `main`; not
before.
