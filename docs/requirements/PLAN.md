# Tenet — Build Plan (v1)

The ordered task list for building Tenet v1. Phases match REQUIREMENTS.md §6.

## How to use this plan

1. Work top to bottom: the first unchecked task. Do not skip ahead or batch tasks. Tasks that do not depend on each other's unmerged work may run in parallel as a **wave** (owner approval, 2026-11-25; AGENTS.md rule 1): one branch, worktree and review per task, merged one at a time in plan order within the wave (owner decision 2026-12-10, DECISIONS P2-24). Migration numbers are not fixed in this plan: a task that adds a migration takes the next number in merge order (T2.1 = 003, T2.5 = 004, and so on; owner decision 2026-12-10, DECISIONS P2-1).
2. Follow the skill for the kind of task (start with S-1, `tenet-implement-task`; SKILLS.md lists them all).
3. A task is done only when its "Done when" holds **and** the Definition of Done in AGENTS.md holds. Where a task has no "Done when", it is done when the SPEC.md sections it names are implemented and their tests pass.
4. Tick the box (`- [x]`) in the same commit as the task. Change nothing else in this file.
   - From task T0.10 onward, each task is committed on its own branch `task/T<phase>.<n>` and reaches `main` only after review by someone other than its author (R-REV). Security-sensitive tasks need the owner's review (R-REV-4).
   - A change a user can see also updates `CHANGELOG.md` in the same commit (R-VER-6).
5. A phase is closed only when its **Gate** passes. Do not start the next phase before that; stop and report to the owner.
6. If a task turns out to be wrong, too big, or blocked: stop and ask. Do not rewrite the plan yourself.

Task ids (`T2.4`) are used in commit messages and in `TODO` comments.

---

## Phase 0 — Spike (1 week)

Goal: scaffold the solution and remove the biggest technical risks before real code is written. Spike code lives in `spikes/` and is thrown away; findings are written to `docs/spikes/<topic>.md`.

- [x] **T0.1** Create the git repo, `.gitignore`, `.editorconfig`, `Tenet.slnx`, `Directory.Build.props` (net10.0, C# 14, nullable, warnings as errors, `IsAotCompatible`), `Directory.Packages.props`. *Done when:* `dotnet build` passes with zero warnings on an empty solution.
- [x] **T0.2** Create the eight v1 `src/` projects (all in ARCHITECTURE.md §7 except `Tenet.Mcp`, which is v2) and one test project per `src/` project (eight, listed in ARCHITECTURE.md §7), with only the references allowed by R-ARCH-1. *Done when:* the solution builds with zero warnings and contains no sample or placeholder classes.
- [x] **T0.3** Write the architecture test (R-ARCH-8) that reads every `.csproj` and enforces R-ARCH-1 and R-ARCH-2. *Done when:* the test passes, and fails when a forbidden reference is added by hand.
- [x] **T0.4** CI workflow: build and test on Windows, macOS and Linux; AOT publish for all eight RIDs (including the two musl ones) on matching runners. *Done when:* the workflow is green on an empty `tenet --version`.
- [x] **T0.5** Spike: Native AOT with Microsoft.Data.Sqlite (WAL, static linking or side-by-side library), YamlDotNet static context, System.Text.Json source generation, a direct Anthropic Messages API call (`HttpClient` + source-generated JSON; see TECH_STACK.md) and Microsoft.Extensions.AI, including an OpenAI-compatible base URL and a proxy. *Done when:* a published AOT binary does all of them with zero warnings; findings written.
- [x] **T0.6** Spike: start time of an AOT `tenet hook` that opens the database and exits. *Done when:* measured under 100 ms on the dev machine; number written.
- [x] **T0.7** Spike: call the pinned ast-grep binary as a process with several rules and files, read its JSON; run it on a text snippet; run the example rule from ARCHITECTURE.md §8 against a small TypeScript fixture; confirm Tenet can run it without any repository `sgconfig.yml`. The binary is taken only from ast-grep's official release, at the version written to `tools/ast-grep/VERSION` (R-DEP-3). *Done when:* the rule matches the bad file and not the good one; if it does not, the example and SPEC are corrected.
- [x] **T0.8** Spike: confirm every **[verify]** item in SPEC.md against the official Claude Code and Cursor hook documentation **and real captured payloads**. Must cover: payload field names; the `timeout` field of a hook entry; where the model name is available (SessionStart, PostModelSwitch, transcript); the PreToolUse deny response; PostToolUse feedback; whether Cursor loads `.claude/settings.json` hooks; whether Cursor after-edit feedback and `stop` follow-up reach the model. *Done when:* findings and sample payloads (redacted) are saved, and SPEC.md §3–§4 and §7.9 are corrected where needed.
- [x] **T0.9** Spike: parse one real (redacted) Claude Code transcript; list its edits and the user's corrections by hand-check; note whether each AI message records its model. Save it as the first fixture. *Done when:* the fixture and a short format note are committed.
- [x] **T0.10** Dependency safety (R-DEP-1, R-DEP-2, R-DEP-4): turn on NuGet audit for direct and transitive packages (`NuGetAuditMode=all`) so a high or critical vulnerability fails the build; commit `packages.lock.json` for every project and restore in locked mode in CI; pin every GitHub Action in the workflows to a full commit hash and give each workflow the smallest permissions it needs. *Done when:* CI is green with locked restore and audit on, and a test branch that adds a package with a known vulnerability fails the build.
- [x] **T0.11** ast-grep checksum (R-DEP-3): commit the SHA-256 of each bundled ast-grep binary in `tools/ast-grep/CHECKSUMS` and check it in the build. *Done when:* the build fails when a binary's bytes are changed by hand.
- [x] **T0.12** Versioning base (R-VER-1, R-VER-6): one version property in `Directory.Build.props` that `tenet --version` prints; `CHANGELOG.md` with the standard headings and a first "Unreleased" section. *Done when:* a test proves `tenet --version` equals the build's version.
- [x] **T0.13** Review setup (R-REV): add a pull request template that lists the reviewer's checks (task "Done when", SPEC.md, RULES.md by id, build and tests run by the reviewer) and a `CODEOWNERS` file that names the owner for the security-sensitive paths in R-REV-4. *Done when:* both files are committed and this task itself went through a branch and a review.

**Gate 0:** all spikes have a findings file; every [verify] mark in SPEC.md is resolved; CI runs the dependency audit and locked restore; tasks from T0.10 on were reviewed before reaching `main`; the owner has decided the open items in REQUIREMENTS.md §7 that block Phase 1 (first check language; Cursor fallback; licence).

*Note (2026-11-25):* SPEC.md §7.22 added a new [verify] (FR-27) after Gate 0 closed; T4.16 resolves it.

---

## Phase 1 — Capture + store (3 weeks) — FR-1, FR-2, FR-3, FR-15, FR-16, FR-19, FR-20

- [x] **T1.1** Core primitives: `Result`, `ErrorCode`, `IClock`, `Redacted<T>`, domain records and status enums from SPEC.md §1.
- [x] **T1.2** `IProcessRunner` + `TimeoutProcessRunner` (argument list, timeout, cancellation).
- [x] **T1.3** `IRedactor` with every built-in kind in SPEC.md §8, one positive and one negative test per kind (FR-15).
- [x] **T1.4** SQLite connection factory (WAL, busy timeout, foreign keys) and the migration runner with `schema_version`.
- [x] **T1.5** Migration 001: tables for sessions, events, ai_edits (with `source`, `live` by default; ARCHITECTURE.md §5), commits. Stores: `ISessionStore`, `IEventStore`, `IAiEditStore`, `ICommitStore` (accept only `Redacted<T>`).
- [x] **T1.6** Config: `IUserConfig` (SPEC.md §5.1) and `IRepoConfig` (§5.2), loaded separately. Unknown key = error; an `llm` section, endpoint, key or command in repo config = error with an explanation (FR-19).
- [x] **T1.7** `ITranscriptParser` contract tests + `ClaudeCodeTranscriptParser` (offset-based, tolerant; FR-3).
- [x] **T1.8** Ingest pipeline: parse → redact → store, offset advanced in the same transaction; missing or lagging transcript handled per SPEC.md §7.1 (FR-1, FR-2).
- [x] **T1.9** `IGitClient` (log, show, diff, staged diff, patch-id) with the safe flags of SPEC.md §7.13 on every call. *Done when:* tests on a temp repo pass, including a hostile repo whose git config sets `core.fsmonitor`, an external diff and a textconv to a marker script, and none of them runs (FR-19).
- [x] **T1.10** Commit capture with `patch_id` de-duplication.
- [x] **T1.11** `IHookAdapter` contract tests + `ClaudeCodeHookAdapter` + `GitHookAdapter`; slim composition root; top-level fail-open handler; Tenet's own 2 s budget.
- [x] **T1.12** `IModelResolver` per SPEC.md §7.9 (model-switch, session-start, transcript, unknown).
- [x] **T1.13** Verbs: `tenet hook claude-code session-start|model-switch|post-tool-use|stop` (capture only), `tenet hook git post-commit`, `tenet sync`. Capture one real `PostModelSwitch` payload from an interactive `/model` switch and confirm SPEC.md §3.1 (deferred from T0.8).
- [x] **T1.14** Logging to `.tenet/logs/` (rolling file); no secrets in logs (test).
- [x] **T1.15** `tenet init` per SPEC.md §7.11: husky, lefthook, pre-commit framework, `core.hooksPath` and existing-script cases; every hook entry has a timeout; LF hook scripts; trust notice (FR-16).
- [x] **T1.16** `IDiagnostic` set and `tenet doctor` per SPEC.md §7.14 (checks for parts not built yet are added in their own phases) (FR-20).
- [x] **T1.17** `tenet uninstall` per SPEC.md §7.15. *Done when:* hook configs and git hooks are byte-for-byte as before `init` (FR-20).
- [x] **T1.18** Static rule checks (R-ARCH-9, R-CODE-11; owner, 2026-11-27): add Microsoft.CodeAnalysis.BannedApiAnalyzers (version in `Directory.Packages.props`, entry in `THIRD-PARTY-NOTICES`), `BannedSymbols.txt`, and in `.editorconfig` the per-file exemptions and the CA1304, CA1305, CA1309, CA1310 and CA1311 error settings; bring the existing code in line; add `BannedSymbols.txt` and `.editorconfig` to `CODEOWNERS`. Owner review (R-REV-4). *Done when:* the build is clean; a hand-made use of each banned API outside its exempted class fails the build; a culture-sensitive call fails the build; the proven rows are in the enforcement index (R-ENF-2).
- [x] **T1.19** Size limits and whole-file writes (R-SEC-16, R-SEC-17; owner, 2026-11-27): list every read of data Tenet does not own and every file write in the code so far; where SPEC.md names no limit or no write method for one, stop and ask the owner (S-11) before coding; bring the code in line; add a Release-build test that redacting 400 KB of each hostile redaction input fits the 2 s hook budget (SPEC.md §8, owner decision 2026-11-27). Owner review (R-REV-4). *Done when:* each read has a test with input just over its limit; each write has a test that a failure before the move leaves the old file byte for byte; both lists are in the task report.

**Gate 1:** acceptance rows FR-1, FR-2, FR-3, FR-15, FR-16, FR-20 pass, and the config and git parts of FR-19; AOT publish is warning-free; a real Claude Code session on this repo is captured end to end with no visible delay; the session's model is recorded.

---

## Phase 2 — Corrections (3.5 weeks) — FR-4, FR-5, FR-6, FR-23 (history import)

- [x] **T2.1** Next migration (numbered in merge order): corrections, clusters. Stores: `ICorrectionStore`, `IClusterStore`.
- [x] **T2.2** Final-AI-text builder: the AI's last version of each edited region in a session.
- [x] **T2.11** Fix (owner decision 2026-12-10, DECISIONS P2-2c): capture records Claude Code Edit `replace_all` (in the edit event payload); FinalAiTextBuilder replaces every occurrence when it is set. SPEC §7.1/§7.2 updated. *Done when:* a replace_all edit followed by an unchanged commit yields no hunk.
- [x] **T2.3** `INoiseFilter` chain with `IdenticalFilter`, `FormattingOnlyFilter`, `AiAuthoredFilter`, `SizeFilter`, `DuplicatePatchFilter`, each with its own fixture test.
- [x] **T2.4** `SilentGitCorrectionDetector` per SPEC.md §7.2 (FR-4).
- [x] **T2.10** Fix (owner decision 2026-12-10, DECISIONS P2-11; runs before T2.5): the user config requires `llm.base_url` for `azure-openai` as well as `openai-compatible` (SPEC.md §5.1), and the user config `tenet init` writes carries SPEC's comment for `base_url`; `CHANGELOG.md` entry. Owner review (R-REV-4: `src/Tenet.Core/Config/`, `src/Tenet.Cli/Init/`). *Done when:* a user config with `provider: azure-openai` and no `base_url` is a config error.
- [x] **T2.5** LLM plumbing in `Tenet.Agent`: `ChatClientFactory` (all providers in SPEC.md §5.1, including `openai-compatible`, proxy and custom CA), `NoLlmChatClient`, `RetryingChatClient`, `BudgetedChatClient`, prompt-file loader, structured-output validation, scripted fake for tests; migration for `llm_results` and `llm_usage`, the result cache, usage recording and stable-prefix prompt layout per SPEC.md §9.1. *Done when:* a test proves no request offers tools (FR-19), and a test proves a repeated input is answered from the cache with no request.
- [x] **T2.6** Call C1 and `ChatCorrectionDetector` per SPEC.md §7.3, with the C1 pre-filter of §9.1 (FR-5).
- [x] **T2.7** Call C2 and `IClusterer`; cluster lifecycle transitions; independent size per SPEC.md §7.4 (FR-6).
- [x] **T2.8** `tenet learn` (find + cluster only) and `--detach`, ending with the cost line of SPEC.md §9.1; Stop and post-commit hooks start it when `learning.auto` is on; one `learn` at a time through the `leases` table (next migration; SPEC.md §9).
- [x] **T2.9** `IHistoryImporter` and `tenet sync --history` per SPEC.md §7.18: the existing Claude Code transcripts of the repository (fixture home folder in tests) and the commits of the last `learning.history_days` days; a second run stores nothing new. Uses `IClaudeHome` (added in T1.13; fixture folder in tests), the repo config key `learning.history_days`; history edits are stored with `ai_edits.source = history` (FR-23).

**Gate 2:** acceptance rows FR-4, FR-5, FR-6 pass, and the history-import part of FR-23. **Dogfood starts here:** install the build on the two test projects and leave it running.

---

## Phase 3 — Rules (4 weeks) — FR-7, FR-8, FR-9, FR-18, FR-22, FR-23, FR-24 (generation), FR-25

- [x] **T3.1** `IRuleFileStore`: load, validate and save rule files per SPEC.md §5.3, including the data-only checks and the `mode` and `rationale` fields; `IRuleIndex` rebuilt from files (FR-19).
- [x] **T3.2** `ICheckEngine` contract tests + `AstGrepCheckEngine` (validate; run once with many rules; run on a snippet; JSON → hits; never loads repository ast-grep config).
- [x] **T3.3** Rule test files per SPEC.md §5.4, `IRuleTester`, `tenet rule test` (FR-18).
- [x] **T3.4** Next migration (numbered in merge order): rule_candidates. Store and lifecycle transitions.
- [x] **T3.5** Calls C3 and C4; `IRuleGenerator` with the validation ladder, bounded retries, effort escalation on retry (SPEC.md §9.1) and the `not_expressible` outcome per SPEC.md §7.5 (FR-7).
- [x] **T3.6** `IBacktester` per SPEC.md §7.6, call C5, evidence JSON (FR-8); `tenet backtest`.
- [x] **T3.6b** `tenet backtest <candidate-id>`: load the candidate, re-run the backtest and store `backtest_json` (needs T3.4; owner decision 2026-12-11, DECISIONS P3-6 (a)).
- [x] **T3.7** `tenet learn` runs the full chain to stored candidates.
- [x] **T3.8** `IRuleConflictChecker` per SPEC.md §7.7.
- [x] **T3.9** `tenet review`: approve / edit / reject per SPEC.md §7.7; approval writes the rule in the initial mode and its test file (FR-9, FR-18).
- [x] **T3.10** `IAgentsBlockWriter` per SPEC.md §5.5, rewritten only on rule change.
- [x] **T3.11** Rule from words: call C6, `IWordsRuleGenerator` and `tenet learn --rule`, with the example confirmation behind `IExampleConfirmation` (tests script it; DECISIONS P3-11); candidates with origin `words` go through SPEC.md §7.5, §7.6 and §7.7 (FR-22).
- [x] **T3.11b** The confirmation dialogue and edit in `$EDITOR` for `tenet learn --rule`, reusing T3.9's editor launcher (P3-9), and the wiring of the run (`WordsRuleService`) into `tenet learn --rule` (DECISIONS P3-11 (r)); until then `--rule` exits 2 (DECISIONS P3-11). The words rule's fix is validated as SPEC.md §7.19 step 2 says: the fixed code must equal a valid example of the candidate (DECISIONS W4-e).
- [x] **T3.12** Auto-fix generation: C4's `Fix`, the fix validation of SPEC.md §7.19, `check.fix` in rule files, fixes checked by rule tests; `IFixApplier` on snippets (FR-24).
- [x] **T3.13** Rule packs: `IRulePackStore`, `tenet rule export` and `tenet rule import` per SPEC.md §5.8 and §7.20; imported rules become candidates; import makes no LLM call; hostile-pack fixtures (FR-25). `rule export` and `rule import` were added to the network-test harness by T4.14, which merged second (DECISIONS W4-f T4.14-2, T4.14-7).
- [x] **T3.14** `tenet init` offers `tenet sync --history` and `tenet learn` (day-one rules, SPEC.md §7.18 step 4); end-to-end test from history to a proposal (FR-23).

**Gate 3:** acceptance rows FR-7, FR-8, FR-9, FR-18, FR-22, FR-23, FR-25 and the generation part of FR-24 pass; at least one real rule from the dogfood projects has been proposed and reviewed by the owner.

---

## Phase 4 — Enforcement (3.5 weeks) — FR-10, FR-11, FR-12, FR-17, FR-21, FR-24 (fixes in use), FR-27

- [x] **T4.1** Next migration (numbered in merge order): violations (with mode, content hash, reason and the statuses in ARCHITECTURE.md §5), rule_local_demotions. `IViolationStore`, `IRuleHealthStore` and status transitions.
- [x] **T4.2** `IHitFilter` chain: `ChangedLinesFilter`, `SuppressionFilter` (reason required).
- [x] **T4.3** `ICheckRunner` per SPEC.md §7.8: modes, idempotency, fixed detection, unused suppressions.
- [x] **T4.4** Failure message renderer per SPEC.md §4.3: model-facing and human-facing variants, size cap (FR-11).
- [x] **T4.5** `tenet check` with `--changed`, `--staged`, `--all`, `--files`, `--format text|json|github`, `--ci`; exit codes per SPEC.md §4; `--ci` also runs rule tests.
- [x] **T4.6** Checks in `tenet hook claude-code post-tool-use`; `tenet hook git pre-commit` with `TENET_BYPASS`.
- [x] **T4.7** Bypass guard: `tenet hook claude-code pre-tool-use` per SPEC.md §7.16 (FR-21). `tenet init` writes the PreToolUse matcher `Bash|PowerShell|Edit|Write` from the start, the edit branch returning nothing until T4.16; the guard also denies `tenet wrong`, `tenet rule mode`, `tenet review` and `tenet fix`, and the hook-skipping forms of T4.7-1, T4.7-5 and T4.7-7 (shell wrappers, `core.hooksPath` through `git -c`, `git config` or `GIT_CONFIG_*`, `HUSKY=0`, `LEFTHOOK=0`, `LEFTHOOK=false`, `--no-verify` at `git merge`, `rebase` and `am`) (DECISIONS W4-f T4.16-2, T4.6-1, T4.7-1 … T4.7-11).
- [ ] **T4.8** `CursorHookAdapter`, `tenet hook cursor after-edit` and `stop`, as decided at Gate 0; double-fire test. First capture real Cursor payloads (`afterFileEdit`, `postToolUse`, `stop`) and confirm the documented facts in SPEC.md §3.2, correcting SPEC where they differ.
- [x] **T4.9** `tenet wrong --reason`, `tenet rule mode` (FR-12, FR-17).
- [x] **T4.10** `IRuleHealthService`: health numbers, local demotion, listing in `tenet review` per SPEC.md §7.12 (FR-17).
- [ ] **T4.11** GitHub Action that runs `tenet check --changed --ci --format github`: a composite `action.yml` at the repository root, per SPEC.md §7.23 (DECISIONS W4-f).
- [ ] **T4.12** Benchmark fixture (5,000 files, 50 rules, 20 changed files), generated at test time; tests that the 2 s check target and the 100 ms hook start hold, run in CI on Windows, macOS and Linux as a `Category=Benchmark` job on `merge/queue` and `main` (SPEC.md §7.23; FR-10).
- [x] **T4.13** Cross-platform hook tests: PowerShell and bash invocation, paths with spaces, CRLF checkouts, LF hook scripts.
- [x] **T4.14** Network test harness (SPEC.md §7.23): the verbs that exist when it runs (`check`, hooks, `doctor`, `review`, `init`, `sync --history` and plain `sync`, `backtest`, `rule test`, `wrong`, `rule mode`, `fix`, `rule export`, `rule import`, `profiles`, `uninstall`) use no network, each with a checked effect (FR-19, R-SEC-14; DECISIONS T4.14-3 … T4.14-7). `profiles --scorecard` was added by T5.6; `handoff` (T5.4) is added to the harness by its own task (DECISIONS W4-f T4.14-2).
- [x] **T4.15** Fixes in failure messages (SPEC.md §4.3) and `tenet fix` with `--dry-run` per SPEC.md §7.19; a test proves no hook or CI run changes a file (FR-24). Adds `fix` to T4.14's network-test harness.
- [ ] **T4.16** Pre-edit warnings in `tenet hook claude-code pre-tool-use` per SPEC.md §7.22. First confirm the [verify] channel (`additionalContext`, no permission decision) against the hooks reference and a live payload (the agent may use headless `claude -p`, DECISIONS W4-f T4.16-1); if it does not reach the model, stop and ask the owner (S-11), never use `allow`. Adds the repo config key `hooks.pre_edit_warnings` (if T1.6 does not already accept it); fills the edit branch behind the `Bash|PowerShell|Edit|Write` matcher that T4.7 already writes, with `doctor` and `uninstall` (DECISIONS W4-f T4.16-2, T4.7-3); Cursor only if T4.8 showed a channel (FR-27).

**Gate 4:** acceptance rows FR-10, FR-11, FR-12, FR-17, FR-19, FR-21, FR-24 and FR-27 pass; fail-open and fail-closed behaviour proven by tests that kill ast-grep and corrupt the database.

---

## Phase 5 — Profiles + handoff (1 week) — FR-13, FR-14, FR-26

- [x] **T5.1** `IModelAttributor` strategies (session; AI-edit line match; unknown) per SPEC.md §7.9.
- [x] **T5.2** `model_profiles` query in `IModelProfileStore` (not a SQL view; DECISIONS W4-f T5.2-1) and `tenet profiles` (FR-13).
- [x] **T5.3** Next migration (numbered in merge order): handoffs. Handoff state builder from stored events (task, todo list, half-done files, rejected approaches).
- [ ] **T5.4** `IHandoffWriter` per SPEC.md §5.6 and §7.10; atomic write; multi-session sections; `tenet handoff` (FR-14). Adds `handoff` to T4.14's network-test harness (DECISIONS T4.14-7).
- [ ] **T5.5** Model warnings in the handoff from the profile.
- [x] **T5.6** `IModelScorecard` and `tenet profiles --scorecard` per SPEC.md §7.21; counts only live AI edits (FR-26). Adds `profiles --scorecard` to T4.14's network-test harness (DECISIONS T4.14-7).

**Gate 5:** acceptance rows FR-13, FR-14, FR-26 pass; a session stopped in Claude Code is continued in a second tool from the handoff alone.

---

## Phase 6 — Packaging + release (2 weeks)

- [ ] **T6.1** Release archives per RID (glibc and musl Linux) with the pinned ast-grep binary beside `tenet`, per SPEC.md §7.23; the version in `tools/ast-grep/VERSION` is embedded at build time and compared by `doctor` and after an ast-grep failure, not at every start (DECISIONS W4-f T6.1-2).
- [ ] **T6.2** Windows code signing and macOS signing and notarization, for `tenet` **and** the bundled ast-grep binary.
- [ ] **T6.3** SHA-256 checksum file published with every release; `THIRD-PARTY-NOTICES` (ast-grep and all NuGet packages); `LICENSE`; `SECURITY.md` with how to report a vulnerability.
- [ ] **T6.4** winget manifest, Homebrew tap, npm wrapper with one package per platform in `optionalDependencies`.
- [ ] **T6.5** User documentation in `docs/user/` (SPEC.md §7.23): install, `tenet init`, daily use, rule modes, `doctor`, uninstall, exit codes, and the versioning policy (the public contract and the deprecation promise of R-VER-2 … R-VER-5). Started once Gate 5 passes (DECISIONS W4-f T6.5-2).
- [x] **T6.6** `docs/PRIVACY.md`: one page on what leaves the machine (nothing, except the listed LLM inputs during `learn`), no telemetry, where data is stored.
- [ ] **T6.7** CI recipes in `docs/ci/` (SPEC.md §7.23): GitHub Action, plus a generic recipe for GitLab, Azure DevOps and others using `tenet check --changed --ci`.
- [ ] **T6.8** Clean-machine install test on Windows, macOS, glibc Linux and Alpine.

**Gate 6:** the release build has no known vulnerability of any severity (R-DEP-1) and every dependency is in `THIRD-PARTY-NOTICES` (R-DEP-5); `CHANGELOG.md` has the entry for this version; a fresh machine with only Git installs Tenet from each channel, verifies the checksum, and passes `tenet init` + `tenet doctor` + one captured session + one check + `tenet uninstall`.

---

## Phase 7 — Measured dogfood (3 weeks)

- [ ] **T7.1** Record weekly: approved rules per project, violations reported, false-alarm rate **per rule** (split by reason), local demotions, bypasses, check time (95th percentile), any session blocked by a Tenet failure.
- [ ] **T7.2** Fix what the numbers show; each fix starts with a failing test (R-TEST-7).
- [ ] **T7.3** Final report against the exit criteria in REQUIREMENTS.md §6.

**Gate 7 (v1 done):** every exit criterion in REQUIREMENTS.md §6 is met, or the owner has accepted the gap in writing.
