# Decision log

Every owner decision and every major change to Tenet's plan or documents, newest first. Updated in the same commit
as the change it records (RULES.md R-WORK-4). "Recorded in" names the document that now holds the decision.

Status: **Decided** = approved by the owner. **Proposed** = written into the documents on a branch, waiting for the
owner's approval before merge.

## Proposed (branch `docs/v1-features`, awaiting the owner)

| # | Decision | Recorded in |
|---|---|---|
| P1 | The six new features below are v1, with requirements FR-22 to FR-27 and plan tasks in the phase where each can be built | REQUIREMENTS §3, §4; SPEC; ARCHITECTURE; PLAN |
| P2 | Redactor interface is `Redacted<string> Redact(string)` (a generic `Redact(T)` would need reflection, R-AOT-2) | SPEC §6 |
| P3 | Redaction kinds and rules written down: 14 named kinds plus `extra`; colon form only for quoted values or a YAML key at line start; env values only for secret-ish upper-case key names; CLI flags and query strings always; a quoted value without its closing quote is redacted to the end of the line; a private key block without END is redacted to the end of the text; URL passwords up to 128 characters | SPEC §8 |
| P4 | Accepted residual risk: in code, an unquoted plain word of up to 15 letters after `password =` (e.g. `password = correcthorse`) is not redacted, so `token = refreshToken` stays readable | SPEC §8 |
| P5 | Config limits: files at most 64 KiB and 32 nesting levels; value ranges for every number; `redaction.extra_patterns` at most 100 patterns of 1000 characters, linear-time engine, no zero-width match, repetition total at most 1000; a repo config that is a link is refused; the user config may be a link | SPEC §5.1, §5.2 |
| P6 | `ISqliteConnectionFactory` is the database abstraction of R-ARCH-4; hook connections use a 250 ms busy timeout and fail open when the database is locked; CLI verbs use 5000 ms | SPEC §5.7, §6 |
| P7 | Every timestamp Tenet stores is ISO 8601 text in UTC (`"O"` format) | SPEC §5.7 |
| P8 | `Hit.Line` is 1-based; ast-grep's 0-based lines are converted in the adapter | SPEC §1 |
| P9 | `sessions.status` is `active` or `ended` | ARCHITECTURE §5 |
| P10 | Transcript reading: `isMeta` user lines are skipped; sub-agent (sidechain) user lines are not user messages, but their edits are AI edits; `MultiEdit` gives one AI edit per edit; a stored offset beyond the end of the file means the transcript was replaced, so reading restarts at 0 with a warning | SPEC §3.2, §7.1 |
| P11 | R-AOT-3 wording: typed (de)serialisation uses source generation; `JsonDocument` is allowed for tolerant reading | RULES R-AOT-3 |
| P12 | The process timeout is set on the `TimeoutProcessRunner` decorator, one per consumer, not per request | SPEC §6 |
| P13 | This decision log exists and is kept current (R-WORK-4) | RULES §12, AGENTS §1 |

### The six features (P1)

| FR | Feature | What it does | Phase / tasks |
|---|---|---|---|
| FR-22 | Rule from words | `tenet learn --rule "<statement>"`: Tenet writes examples, the check, validates and backtests it; the developer approves | Phase 3, T3.11 |
| FR-23 | Day-one rules from history | `tenet sync --history` reads the existing Claude Code transcripts and recent commits of the repository, so `tenet learn` can propose rules on the first day | Phase 2, T2.9; Phase 3, T3.14 |
| FR-24 | Auto-fix | A rule can carry a fix (ast-grep rewrite), validated like the rule; the failure message shows the fix; `tenet fix` applies fixes on the developer's command only | Phase 3, T3.12; Phase 4, T4.15 |
| FR-25 | Shared rule packs | `tenet rule export` / `tenet rule import`; imported rules are untrusted data and become candidates that need approval in the receiving repository | Phase 3, T3.13 |
| FR-26 | Model scorecard | `tenet profiles --scorecard`: breaks per 100 AI edits per model, with a recommendation only when the sample is large enough | Phase 5, T5.6 |
| FR-27 | Pre-edit warnings | Before an AI edit, the agent hook tells the model which rules apply to the file it is about to edit | Phase 4, T4.16 |

## Decided

| Date | Decision | By | Recorded in |
|---|---|---|---|
| 2026-11-25 | Add all six new features to v1 (none deferred to v2); documents first, then build in plan order | Owner | this branch |
| 2026-11-25 | Redactor: colon form redacted only for quoted values or a YAML key at line start; env values only for secret-ish key names | Owner | SPEC §8 (P3) |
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
| 2026-11-25 | Working-loop rules: plan, code, tests in order; tests after every step; progress saved to memory; push after every piece of work | Owner | RULES §12 |
| 2026-11-25 | .NET SDK pinned to 10.0.404 (`global.json`, `rollForward: disable`); VS 2026 Build Tools installed for local Native AOT | Owner | global.json, README |
