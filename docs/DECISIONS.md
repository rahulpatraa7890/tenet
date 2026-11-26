# Decision log

Every owner decision and every major change to Tenet's plan or documents, newest first. Updated in the same commit
as the change it records (RULES.md R-WORK-4). "Recorded in" names the document that now holds the decision.

Status: **Decided** = approved by the owner. **Proposed** = written into the documents on a branch, waiting for the
owner's approval before merge.

## Decided by the owner on 2026-11-25 ("merge docs and go"): P1–P24

These were proposed on branch `docs/v1-features` and approved by the owner when it was merged into `main`. Nothing is Proposed now.

| # | Decision | Recorded in |
|---|---|---|
| P1 | The six new features below are v1, with requirements FR-22 to FR-27 and plan tasks in the phase where each can be built; the estimate grows from 19 to about 21 weeks (Phases 2, 3 and 4 longer) | REQUIREMENTS §3, §4, §6; SPEC; ARCHITECTURE; PLAN |
| P2 | Redactor interface is `Redacted<string> Redact(string)` (a generic `Redact(T)` would need reflection, R-AOT-2); stores accept only records whose text fields are `Redacted<string>` | SPEC §6 |
| P3 | Redaction kinds and the rest of the rules written down (the colon and env rules are already Decided): 14 named kinds plus `extra`; CLI flags and query strings always; a quoted value without its closing quote is redacted to the end of the line; a private key block without END is redacted to the end of the text; URL passwords up to 128 characters | SPEC §8 |
| P4 | Residual risk: in code, an unquoted plain word of up to 15 letters after `password =` (e.g. `password = correcthorse`) is not redacted, so `token = refreshToken` stays readable | SPEC §8 |
| P5 | Config limits: files at most 64 KiB and 32 nesting levels; value ranges for every number; `redaction.extra_patterns` at most 100 patterns of 1000 characters, linear-time engine, no zero-width match, repetition total at most 1000; a repo config that is a link is refused; the user config may be a link | SPEC §5.1, §5.2 |
| P6 | `ISqliteConnectionFactory` is the database abstraction of R-ARCH-4. Hook connections use a 250 ms busy timeout; the library's own retry makes a locked statement wait about 1.5 s (measured in T1.4), so a hook takes the write lock once (`BEGIN IMMEDIATE`), stays inside 2 s and fails open. CLI verbs use 5000 ms | SPEC §5.7, §6 |
| P7 | Every timestamp in the database is ISO 8601 text in UTC (`"O"` format); rule files and packs use plain dates | SPEC §5.7 |
| P8 | `Hit.Line` is 1-based; ast-grep's 0-based lines are converted in the adapter | SPEC §1 |
| P9 | `sessions.status` is `active` or `ended`; `codex` dropped from `sessions.tool` (Codex is v2) | ARCHITECTURE §5 |
| P10 | Transcript reading: `isMeta` user lines are skipped; sub-agent (sidechain) user lines are not user messages but their edits are AI edits (T1.7 parser); `Edit` with `replace_all` is one AI edit; `NotebookEdit` recorded as a tool call, not an AI edit; `MultiEdit` not handled (not in the current hooks reference); a stored offset beyond the end of the file restarts reading at 0 with a warning (ingest, T1.8). History import reads only a transcript's first line to check its `cwd` before skipping it | SPEC §3.2, §7.1 |
| P11 | R-AOT-3 wording: typed (de)serialisation uses source generation; `JsonDocument` is allowed for tolerant reading | RULES R-AOT-3 |
| P12 | The process timeout is set on the `TimeoutProcessRunner` decorator, one per consumer, not per request | SPEC §6 |
| P13 | This decision log exists and is kept current (R-WORK-4) | RULES §12, AGENTS §1 |
| P14 | R-SEC-6 amended: on the developer's explicit command only, `tenet fix` may write source files inside the repository and `tenet rule export --out` may write the named pack file; never through a link | RULES R-SEC-6; SPEC §7.19, §7.20 |
| P15 | R-SEC-12 amended: per rule, message ≤ 500 plus fix ≤ 300 characters in the failure message; rule id plus a summary of ≤ 200 characters in the pre-edit note (≤ 2,000 in all); `summary` capped at 200 and `rationale` at 1,000 characters in rule files | RULES R-SEC-12; SPEC §5.3, §7.22 |
| P16 | R-LLM-5 and FR-18 generalised to "candidate examples": learned rules use their corrections, rules from words their confirmed examples, imported rules their pack tests. Validation, the conflict check and rule test files all use this set | RULES R-LLM-5; REQUIREMENTS FR-18; SPEC §7.5, §7.7 |
| P17 | Pre-edit warnings: the PreToolUse matcher widens to `Bash\|Edit\|Write`; the note goes only through `additionalContext` with no permission decision. Tenet never returns `allow`, because that would skip the user's permission prompt. If the channel does not reach the model, the owner decides | SPEC §3.1, §7.22; PLAN T4.16 |
| P18 | History import reads Claude Code's folder (`CLAUDE_CONFIG_DIR` or `~/.claude`) only for the repository's own project folders, through an injectable `IClaudeHome`. `tenet init` offers the import and prints the `tenet learn` command but never uses the network itself | SPEC §6, §7.18 |
| P19 | Rule import makes no LLM call and no network connection: one validation pass, one fix check without retry, backtest without C5; a failing rule is refused | SPEC §7.6, §7.20 |
| P20 | A fix is accepted only when the fixed "before" equals the correction's "after" (or a confirmed valid example) ignoring whitespace, parses with no error nodes, is no longer hit, and breaks no approved rule. `tenet fix` writes the replacement itself from ast-grep's JSON, skips links, and does not store violations | SPEC §7.19 |
| P21 | Scorecard counts only live AI edits (`ai_edits.source`); per rule, only edits to matching files after approval; shows counts and a 95 % exact Poisson interval on breaks per 100 edits (no new column needed); says one model breaks rules less often only when both have ≥ 50 edits and the intervals do not overlap; never ranks models overall | SPEC §7.21; ARCHITECTURE §5 |
| P22 | Rule from words: snippets capped at `learning.max_correction_lines`, statement ≤ 500 characters, needs a terminal, not with `--detach`; review marks it "from words"; it does not count as learned from real corrections in Phase 7 | SPEC §7.7, §7.17; REQUIREMENTS §6 |
| P23 | New security-sensitive folders, owner-reviewed (R-REV-4, CODEOWNERS): `src/Tenet.Checks/RulePacks/`, `src/Tenet.Checks/Fixes/`, `src/Tenet.Capture/History/`. R-VER-2 adds the rule pack format and `learned_from` kinds to the public contract; R-SEC-14's list and the T4.14 network test cover the new verbs; R-TEST-2 covers FR-1 to FR-27 | RULES R-REV-4, R-VER-2, R-SEC-14, R-TEST-2; ARCHITECTURE §7; `.github/CODEOWNERS`; PLAN T4.14 |
| P24 | Hook database writes: ast-grep and reads run outside transactions; writes are short `BEGIN IMMEDIATE` transactions (R-PERF-5). `tenet rule import` exits 0 when at least one candidate is stored, 1 when none, 2 when the pack cannot be read. Rule-from-words snippets also capped at 4,000 characters. `ai_edits.source` is created in migration 001 (T1.5) | SPEC §5.7, §7.17, §7.20; PLAN T1.5 |

### The six features (P1)

| FR | Feature | What it does | Phase / tasks |
|---|---|---|---|
| FR-22 | Rule from words | `tenet learn --rule "<statement>"`: Tenet writes examples, the developer confirms them, then the check is written, validated and backtested; the developer approves | Phase 3, T3.11 |
| FR-23 | Day-one rules from history | `tenet sync --history` reads the existing Claude Code transcripts and recent commits of the repository, so `tenet learn` can propose rules on the first day | Phase 2, T2.9; Phase 3, T3.14 |
| FR-24 | Auto-fix | A rule can carry a fix (ast-grep rewrite) that must reproduce the developer's own correction; the failure message shows the concrete fix; `tenet fix` applies fixes on the developer's command only | Phase 3, T3.12; Phase 4, T4.15 |
| FR-25 | Shared rule packs | `tenet rule export` / `tenet rule import`; imported rules are untrusted data, checked offline, and become candidates that need approval in the receiving repository | Phase 3, T3.13 |
| FR-26 | Model scorecard | `tenet profiles --scorecard`: breaks per 100 live AI edits per model, with uncertainty; a comparison only when the data supports it | Phase 5, T5.6 |
| FR-27 | Pre-edit warnings | Before an AI edit, the agent hook tells the model which rules apply to the file it is about to edit; it never grants or denies permission | Phase 4, T4.16 |

## Proposed (T1.15 `tenet init`, waiting for the owner's review)

The documents were silent or not yet in step on these points; branch `task/T1.15` implements them as written here.

| # | Proposal | Would be recorded in |
|---|---|---|
| T1.15-a | JSON has no comments, so the Tenet marker of a tool hook entry is its fixed command `tenet hook <tool> <event>`; every line Tenet writes into a git hook script or a YAML hook config ends with `# tenet` | SPEC §7.11 |
| T1.15-b | `init` writes only the hook entries this build handles: Claude Code SessionStart, PostModelSwitch, PostToolUse (`Edit\|Write`) and Stop, each `"timeout": 2`. PreToolUse (`Bash`) is added by T4.7 and Cursor's `.cursor/hooks.json` by T4.8; until then such an entry would end in an "unknown event/tool" message on every call. SPEC §2 names Cursor hook config for `init` | SPEC §2, §7.11; PLAN T4.7, T4.8 |
| T1.15-c | Hook managers, first match wins: husky (`core.hooksPath` `.husky` or `.husky/_`, or a `.husky` folder with no hooks path), lefthook (YAML config gets a `tenet` command; a JSON or TOML config is reported, not edited), the pre-commit framework (a `repo: local` entry with `language: system` hooks), another `core.hooksPath` (only inside the repository; outside it, nothing is written and the lines to add are printed), else `.git/hooks`. Tenet prints `lefthook install` / `pre-commit install --hook-type …` when needed and never runs them | SPEC §7.11 |
| T1.15-d | An existing hook script whose `#!` line names something other than a POSIX shell (python, node, pwsh, …) is not changed; `init` reports it and exits 1 | SPEC §7.11 |
| T1.15-e | `init` refuses to write through a symbolic link, junction or other reparse point anywhere below the repository root (and below the git directory for `.git/hooks`, below the user config folder for the user config), and writes nothing outside the repository except `.git/hooks` and the user config (R-SEC-6). A `CLAUDE.md` that is a link (often to AGENTS.md) is left alone with a note | SPEC §7.11 |
| T1.15-f | `init` exits 0 when done, 1 when a part was refused or the folder is not in a git repository (the other parts are still done), 2 for an invalid repo config (nothing else written) or a usage error, 3 for an internal failure | SPEC §4 |
| T1.15-g | `init` writes the AGENTS.md block with an empty rule list until T3.10 lists approved rules; offering `tenet sync --history` and printing `tenet learn` (§7.18 step 4) come with T3.14, because `tenet sync` does not exist yet | PLAN T3.10, T3.14 |
| T1.15-h | Edits are insertions only, so T1.17 can restore byte for byte: JSON entries go right after a container's last item (or right after its opening bracket when empty); a hook script's line is inserted after the `#!` line (at the top when there is none) as one whole marked line; YAML lines are whole marked lines; a new `.claude/settings.json` is `{` + entries + `\n}\n`, a new hook script `#!/bin/sh\n` + one line | SPEC §7.15 |
| T1.15-i | New abstractions `IInitStep` (pipeline of init steps) and `IGitHookSetup` (Strategy per hook manager) in `Tenet.Core/Init/`; new `IGitClient.HooksLocationAsync` (hardened `git config --get core.hooksPath` and `git rev-parse --git-path hooks`) | SPEC §6 |
| T1.15-j | T1.17 must know what `init` created (and may delete) versus what it added to. Proposal: `init` appends each file and folder it creates to `.tenet/installed.yml` (git-ignored, `version: 1`, a list of repo-relative paths plus the user config path), and `uninstall` deletes a listed file only when, after removing Tenet's marked lines and entries, nothing but Tenet's own header (`#!/bin/sh\n`, `{\n}\n`) is left, and a listed folder only when empty. This is a new file format, so it waits for the owner | SPEC §5.7, §7.11, §7.15 |
| T1.15-k | From the T1.15 security review: a lefthook hook or `commands` mapping, or a pre-commit `repos` list, that uses a merge key (`<<`), an anchor or an alias is reported, not edited (a new key could change other nodes or hide merged commands); so is a YAML file with an explicit `...` end; a JSON settings file with a member name used twice in the root, under `hooks` or in any object below it is reported, not edited; a Claude Code entry that runs Tenet's command but differs from what Tenet writes (type, timeout, matcher, spacing) is reported and neither edited nor duplicated; a `.husky` folder without `core.hooksPath` gets a note that husky must be installed; an absolute hooks path into `.husky/_` is treated as husky | SPEC §7.11 |

## Decided

| Date | Decision | By | Recorded in |
|---|---|---|---|
| 2026-11-26 | T1.15-j: `.tenet/installed.yml` records what `init` created as yes/no flags for a fixed list (never free paths); uninstall treats it as untrusted, link-checks, deletes only files with nothing but Tenet content left; user config never listed; git-ignored | Owner | SPEC §7.11 |
| 2026-11-26 | Correction to the RedactEachString rule (T1.8 re-review found a leak: secrets stored as a JSON name + value were missed): each value is also redacted together with its property name; RedactedJson field names must be fixed identifiers | Owner | SPEC §6 |
| 2026-11-26 | `RedactedJson.RedactEachString`: tool-input JSON is redacted string by string after decoding (a YAML `password:` line inside a shell command would otherwise be missed, because JSON escapes its line break) | Owner | SPEC §6 |
| 2026-11-26 | Model resolution skips transcript lines whose model is `<synthetic>` (Claude Code's own notices; found in real transcripts by the T1.12 review). The resolver is a first-match list of single-source steps (`IModelResolver` = one step), close to Chain of responsibility | Owner | SPEC §7.9 |
| 2026-11-26 | T1.15 security review: Tenet's line goes right after the `#!` line of an existing hook script, never appended (appending switched off a failing hook in a reproduced attack); pre-commit line adds `|| exit $?`. R-SEC-15 wording covers the JSON marker (the exact command string); R-SEC-6 names `.gitignore` and the user config | Owner | SPEC §7.11; RULES R-SEC-6, R-SEC-15 |
| 2026-11-26 | T1.8 review: payload JSON built by a new `RedactedJson` builder from redacted fields, no second pass (it corrupted JSON on a URL followed by `@`); a missing transcript is logged once per session (sessions column, migration 002); AI edits outside the repo are not stored (tool-call event without path); before_hash over redacted text; payload shapes documented | Owner | SPEC §6, §7.1; ARCHITECTURE §5 |
| 2026-11-26 | Model resolution across hook calls (T1.12 blocked): the payload model wins only in its own model-switch or session-start call; otherwise the newest main-thread transcript model wins (sidechain and model-less lines skipped), then the stored model, then unknown. No schema change | Owner | SPEC §7.9 |
| 2026-11-25 | T1.14 review (REQUEST CHANGES): logging refuses links at `.tenet`, `.tenet/logs` and log files (writes nothing, deletes nothing); the logger catches its own failures (named exception in R-CODE-6); line breaks escaped; file-name date is local; Core references only Logging.Abstractions; `Serilog.Extensions.Logging` dropped | Owner | SPEC §5.9; TECH_STACK; RULES R-CODE-6 |
| 2026-11-25 | T1.9 security review (REQUEST CHANGES) found 3 more code-execution routes: filters via `.git/info/attributes` / `core.attributesFile`, submodule filters and external diffs, lazy fetch running `core.sshCommand` + network; plus SHA-256 repos failing, non-UTF-8 patch-id collisions, diff config changing patch ids, `i18n.logOutputEncoding`, `core.worktree`. Fix all; minimum git raised to **2.45** (was 2.40, which was also wrong for `--attr-source`) | Owner | SPEC §7.13, §7.14; RULES R-SEC-10; REQUIREMENTS §2; README |
| 2026-11-25 | T1.5 re-review: `sessions.transcript_path` stored as a plain fully qualified path (sync must reopen it); exact key formats written into SPEC §6; reads also return DatabaseBusy | Owner | SPEC §6 |
| 2026-11-25 | Hook rules from T1.11 and its review: every Claude Code event fails open with exit 1; event taken from the command word; unknown tool word, empty call or `--help` exit 0 with a clear message (never exit 2); the 2 s budget counts from program start and stops ~200 ms early; hook stdin capped at 64 MiB | Owner | SPEC §3.3, §4.2 |
| 2026-11-25 | Git hardening gap found by T1.9 on git 2.54: a repo clean filter (diffs) and a signature program (log/show) still ran code. Block both: `--no-show-signature` on log/show, `--attr-source=<empty tree>` on diffs (git ≥ 2.40); `IProcessRunner` gains optional standard input for `git patch-id` | Owner | SPEC §6, §7.13; RULES R-SEC-10 |
| 2026-11-25 | Migration 001 before it freezes (T1.5 review): events and ai_edits keyed by (session_id, line_offset, seq) so re-reads never duplicate; commits.patch_id NULL for merge and empty commits; keys and hashes are plain format-checked strings, free text stays Redacted; a locked database is a Result with ErrorCode.DatabaseBusy, and hooks fail open | Owner | ARCHITECTURE §5; SPEC §6, §7.1 |
| 2026-11-25 | Ingest saves events, AI edits and the new read offset together through one `ICaptureBatchStore` (one transaction), using the existing Repository pattern; no Unit-of-Work pattern. Raised by T1.5 for T1.8 | Owner | SPEC §6 |
| 2026-11-25 | Logging (T1.14 was blocked: no rolling rules in the documents): Serilog file sink, Serilog pinned to 4.3.0 (4.2.0 is not AOT-clean); one shared daily file `.tenet/logs/tenet-<date>.log` for CLI and hooks, also rolls at 1 MB, 7 files kept, level Information, UTC ISO 8601 timestamps, every message redacted, failures never reach the caller | Owner | SPEC §5.9, TECH_STACK |
| 2026-11-25 | P1–P24 above approved; `docs/v1-features` merged into `main` | Owner | all documents listed in P1–P24 |
| 2026-11-25 | Add all six new features to v1 (none deferred to v2); documents first, then build in plan order; keep a decision log of what was discussed and changed | Owner | REQUIREMENTS §3 (via P1), this file |
| 2026-11-25 | Redactor: colon form redacted only for quoted values or a YAML key at line start; env values only for secret-ish key names | Owner | SPEC §8 |
| 2026-11-25 | Parallel waves: independent tasks may run at the same time, each with its own agent, branch, worktree and review, merged one at a time in plan order | Owner | AGENTS rule 1, PLAN |
| 2026-11-25 | Approved folders for security-sensitive code; `.github/CODEOWNERS` names the owner for them | Owner | ARCHITECTURE §7 |
| 2026-11-25 | Professional repository layout: `docs/requirements/`, `docs/research/`, `docs/agents/`, `tests/Shared/`, `README.md` | Owner | ARCHITECTURE §7 |
| 2026-11-25 | First check language: TypeScript. Licence: MIT. Gate 0 closed by the owner (the GitHub Actions run not yet observed) | Owner | REQUIREMENTS §7, LICENSE, docs/phases/phase-0-report.md |
| 2026-11-25 | The ast-grep binary is fetched at build time from the official release and checked against committed SHA-256 values; binaries are not committed | Owner | ARCHITECTURE §7, tools/ast-grep |
| 2026-11-25 | Cursor: adapter built from Cursor's documentation, confirmed with a live capture in T4.8; `PostModelSwitch` live capture moved to T1.13 | Owner | SPEC §3, PLAN |
| 2026-11-25 | LLM cost pipeline minimum: C1 pre-filter, result cache, usage table, stable-prefix prompts, effort escalation | Owner | SPEC §9.1, docs/proposals/llm-cost-pipeline.md |
| 2026-11-25 | AGENTS.md block tells models that `tenet:` messages are the project's own rules (a model may otherwise ignore hook feedback) | Owner | SPEC §5.5 |
| 2026-11-25 | ast-grep always runs with Tenet's own `--config` (it otherwise reads the repository's `sgconfig.yml`) | Owner | SPEC §7.13 |
| 2026-11-25 | Claude is called through the Messages API directly (`HttpClient` + source-generated JSON), not the Anthropic C# SDK, which fails under Native AOT | Owner | TECH_STACK |
| 2026-11-25 | Owner rules added: R-DEP (dependency safety), R-REV (review by someone other than the author, owner review for security-sensitive code), R-VER (versioning) | Owner | RULES §13–§15 |
| 2026-11-25 | Document conflicts resolved: `IChatClient` lives in Microsoft.Extensions.AI and only `Tenet.Agent` uses it; rule test files are v1; one test project per source project | Owner | RULES, ARCHITECTURE, PLAN |
| 2026-11-25 | Working-loop rules: plan, code, tests in order; tests after every step; progress saved to memory | Owner | RULES §12 (R-WORK-1 … R-WORK-3) |
| 2026-11-25 | Push to GitHub after every piece of work: a standing request from the owner ("after every work or some time interval push to git"); R-GIT-2 and AGENTS rule 13 allow a push when the owner asks. Merging to `main` still needs the owner's word | Owner | this file |
| 2026-11-25 | .NET SDK pinned to 10.0.404 (`global.json`, `rollForward: disable`); VS 2026 Build Tools installed for local Native AOT | Owner | global.json, README |

## Change history of the documents

| Date | Branch / commit | Change |
|---|---|---|
| 2026-11-25 | `docs/v1-features` b17df4b | First draft: FR-22 to FR-27 across REQUIREMENTS, SPEC, ARCHITECTURE, PLAN; pending decisions P2–P13 written in; R-WORK-4 and this file |
| 2026-11-25 | `docs/v1-features` 5be3894 | Fresh-context review: REQUEST CHANGES (5 blocking, 16 should-fix). Fixed: pre-edit note never uses `allow` (P17); import makes no LLM call (P19); R-SEC-6 and R-SEC-12 amended (P14, P15); fix validation must reproduce the correction (P20); candidate examples (P16); scorecard method (P21); history-import scope (P18); rule-from-words limits (P22); security folders and contract (P23); MultiEdit dropped (P10); weeks, gates, network test, config keys; this log corrected (Decided vs Proposed, push rule) |
| 2026-11-25 | merge into `main` | Owner approved all proposals ("merge docs and go"); P1–P24 moved to Decided; also: ARCHITECTURE §7 security folders and SPEC §8 no longer say "proposed" |
| 2026-11-25 | `docs/v1-features` 7ee9d09, d489cf8 | Re-review: APPROVE WITH COMMENTS. Fixed: leftover "cluster" wording (§5.4, §7.5, C3, FR-18 row), C6 row in TECH_STACK, FR-26 no longer "ranks", Phase 4 weeks (3.5; total 21), fix validation for imported rules, short hook transactions, Poisson interval, import exit codes, snippet character cap, sibling-folder check, `NotebookEdit` wording; P24 added |
