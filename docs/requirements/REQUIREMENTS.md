# Tenet — What You Need to Build It

## 1. To develop Tenet

| Need | Version / detail |
|---|---|
| .NET SDK | 10.0 LTS (C# 14) |
| Native AOT prerequisites | Windows: Visual Studio 2026 "Desktop development with C++" workload; macOS: Xcode command line tools; Linux: clang + zlib dev packages |
| IDE | Visual Studio 2026, Rider, or VS Code with C# Dev Kit |
| ast-grep | One pinned CLI version, recorded in `tools/ast-grep/VERSION` and bundled in releases. Upgraded deliberately, never "latest" |
| Git | 2.45 or newer |
| An LLM | API key for Anthropic, OpenAI or Google, **or** Ollama installed locally |
| Claude Code | To generate real transcripts for testing |
| Cursor | To test enforcement on a second tool |
| Two real projects | One TypeScript, one Python, to test on real corrections |
| GitHub account | Repo, CI, and (v2) PR comment reading |
| Code-signing identities | Windows code-signing certificate and Apple Developer ID (needed for Phase 6 releases) |

## 2. For a user of Tenet

- Git and a git repository
- The Tenet package: one download containing the `tenet` executable and the bundled `ast-grep` binary beside it (install via winget, Homebrew, GitHub Releases or `npx tenet`). No .NET runtime needed
- One LLM option (API key or Ollama). **API keys are read from environment variables only** (`ANTHROPIC_API_KEY`, `OPENAI_API_KEY`, `AZURE_OPENAI_API_KEY`, `GEMINI_API_KEY`). LLM settings (provider, endpoint, models) live in a **user config file outside the repo**, so a repository can never redirect LLM traffic. Any OpenAI-compatible gateway works, and proxies and private certificate authorities are supported. `.tenet/config.yml` is committed and never holds a key or an LLM setting
- Run `tenet init` in the project: creates `.tenet/`, the AGENTS.md block and the hooks

## 3. Scope: first version vs later

This table is the single source of truth for scope. ARCHITECTURE.md and TECH_STACK.md label v2 items to match it.

| Item | v1 | v2 or later |
|---|---|---|
| Capture: Claude Code transcripts, git commits | Yes | — |
| Capture: Cursor chat history, Codex, Gemini CLI, OpenCode | — | Yes |
| Capture: GitHub PR review comments, bug-fix → rule | — | Yes |
| Enforcement: Claude Code hooks, Cursor hooks, git pre-commit | Yes | — |
| Enforcement: CI (GitHub Action running `tenet check --changed`) | Yes | — |
| Check engines: ast-grep (including import patterns) | Yes | Roslyn, dependency-cruiser / import-linter |
| CLI, model profiles, handoff, feedback and suppression | Yes | — |
| Rule modes (off / shadow / warn / block), rule tests, conflict check at approval | Yes | — |
| `tenet doctor`, `tenet uninstall`, bypass guard | Yes | — |
| Trust model for untrusted repositories | Yes | — |
| Output formats | text, JSON, GitHub annotations | SARIF, JUnit, GitLab Code Quality |
| Hook adapters for Codex CLI, Gemini CLI, Copilot | — | Yes (first after v1) |
| Background watcher daemon | — | Yes (only needed for tools without hooks) |
| MCP server | — | Yes |
| Rule health | Per-rule false-alarm rate with automatic local demotion | Weekly review: conflicts with today's code, retire unused rules |
| Local dashboard (`tenet ui`) | — | Yes |
| Rule from words (`tenet learn --rule`), day-one rules from history (`tenet sync --history`) | Yes (owner, 2026-11-25) | — |
| Auto-fix: a fix per rule, shown to the model; `tenet fix` on the developer's command | Yes (owner, 2026-11-25) | — |
| Shared rule packs (`tenet rule export` / `import`) | Yes (owner, 2026-11-25) | — |
| Model scorecard (`tenet profiles --scorecard`), pre-edit rule warnings | Yes (owner, 2026-11-25) | — |
| Attribution from Git AI notes (`refs/notes/ai`) | — | Yes |

## 4. Functional requirements (first version)

Requirement *n* below is cited as **FR-n** in SPEC.md, PLAN.md and test names. Exact behaviour and acceptance tests are in SPEC.md.

1. **Capture** Claude Code sessions without the AI's cooperation. Capture is hook-driven: Claude Code's SessionStart, PostToolUse and Stop hooks pass the transcript path to `tenet hook`, which reads only the new lines since its last read. A git post-commit hook captures commits. `tenet sync` catches up anything missed. No daemon in v1.
2. **Record AI edits** from transcript tool calls (file, model, content).
3. **Tolerate format changes.** Transcript formats are internal to each tool and change without notice. Parsers skip unknown fields and unknown event kinds, log a warning, and never crash or block the AI tool.
4. **Detect silent corrections:** compare AI-written lines with the committed version. To keep noise out:
   - Use the AI's *final* version of each line in the session, not intermediate edits.
   - Ignore formatting-only differences (whitespace, quotes, line wrapping, import order).
   - Ignore commits where the committed lines equal the AI's final lines, including commits the AI made itself.
   - A change the AI makes after the user objects in chat is a chat correction, not a silent one.
   - Identify commits by patch content, so an amended, squashed or rebased commit is counted once.
5. **Detect chat corrections:** messages where the user rejects AI work and states a rule.
6. **Cluster** similar corrections. When a correction is found, a small model writes a one-line rule statement for it and either assigns it to an existing open or proposed cluster or starts a new one. Tenet proposes a rule when a cluster reaches **3 independent** corrections (configurable): corrections from different sessions (owner decision 2026-12-10, DECISIONS P2-4). Three edits in one sitting count as one.
7. **Generate a check** (ast-grep rule, including import patterns) and **validate** that it parses, runs, matches every correction's "before" code and none of the "after" code. When no valid rule can be written, the cluster is closed with that reason; "no rule" is a normal result.
8. **Backtest** every proposed rule on git history and current code; show catches and false alarms with commit links. Hits in today's code are listed in the proposal so the developer sees what already breaks the rule.
9. **Approval flow** in the CLI: approve, edit, reject. Nothing is enforced without approval. A candidate whose required code would break another approved rule cannot be approved until the conflict is resolved. Every rule file records where it came from, why it exists, who approved it and when.
10. **Run checks** after every AI edit (Claude Code + Cursor hooks), at pre-commit and in CI, in under 2 seconds. The same edit delivered twice (for example by two tools' hooks) is recorded once. Hooks and pre-commit report only hits on **lines the edit or the staged diff changed**, so a model is never blamed for old code in a file it touched. `tenet check --all` reports every hit.
11. **Explain failures** to the model: rule id, file, line, and what to write instead. The message is short enough for the AI tool to pass on in full (at most 10 violations and 8,000 characters).
12. **Feedback and suppression:**
    - `tenet wrong <violation-id> --reason mismatch|not-wanted` marks a reported violation as a false alarm, and says whether the pattern matched wrongly or the rule is not wanted in that place.
    - An inline comment `tenet-ignore: <rule-id> <reason>` suppresses one rule on the next line. The reason is required.
    - `tenet check --all` reports suppressions that no longer suppress anything, so stale ones get removed.
13. **Count violations per model** and show profiles (`tenet profiles`). Attribution:
    - Hook violations: the session's current model. Claude Code does not send the model with each edit, so Tenet takes it from the model-switch hook, else the session-start hook, else the transcript, else `unknown`.
    - Pre-commit and CI violations: attributed to a model only when the violating lines match a recorded AI edit; otherwise recorded as `unknown` and left out of profiles.
14. **Write the handoff** after every edit and every turn (owner decision 2026-12-15, DECISIONS W4-f T5.4-1), using plain code only (no LLM call):

    | Field | Where it comes from |
    |---|---|
    | Task | The user's latest request in the session |
    | Done steps, next step | The agent's own todo / plan list from its tool calls |
    | Half-done files | Files the AI edited that are not yet committed |
    | Rejected approaches | Chat corrections already found for this session (requirement 5) |
    | Model warnings | Every model's profile: one top section with a line per model that has breaks (DECISIONS W4-f T5.5-1) |

    `HANDOFF.md` is git-ignored by default and holds one section per session updated in the last 7 days, newest first, so parallel sessions do not overwrite each other. The AGENTS.md managed block changes **only when a rule is approved, edited or changes mode**, so the working tree stays clean.
15. **Redact secrets** before storing anything.
16. **`tenet init`** creates `.tenet/`, the AGENTS.md block, the Claude Code and Cursor hooks, and the git hooks. It respects an existing hook setup (`core.hooksPath`, husky, lefthook, the pre-commit framework) by adding to it, never replacing it. Every hook entry it writes sets its own 2-second timeout.
17. **Rule modes and rule health.**
    - Every rule has a mode: `off`, `shadow` (recorded, shown to nobody), `warn` (shown to the model and the developer, never blocks) or `block` (also blocks the commit and fails CI).
    - A newly approved rule starts in `warn` (configurable). Only a developer promotes a rule (`tenet rule mode`); Tenet never does.
    - Tenet tracks each rule's false-alarm rate over a recent window. A rule above the limit, with enough samples, is demoted one step on that developer's machine and listed in `tenet review`, where the developer can share the demotion or clear it; the rule file itself is edited by hand (DECISIONS W4-f T4.10-4).
18. **Rule tests.** On approval Tenet writes a test file for the rule from its examples: the corrections it was learned from, the confirmed examples of a rule from words, or an imported rule's tests (code it must match, code it must not). `tenet rule test` and CI run them. A rule cannot be saved while its tests fail.
19. **Untrusted repositories.** Everything in a repository is treated as data:
    - Repo config cannot set the LLM provider, endpoint, models, key source or any command.
    - Tenet's own git calls cannot be made to run code by the repository's git config.
    - Rule files cannot load code, libraries or other files, and their messages to the model are short plain text.
    - LLM calls offer the model no tools.
    - Only `tenet learn` uses the network. No telemetry, no update check.
20. **`tenet doctor`** checks the installation (git, ast-grep, configs, hooks, database, rule files, rule tests) and gives a fix hint for each problem. **`tenet uninstall`** removes everything `init` added to hook configs and git hooks, and leaves rule files in place.
21. **Bypass guard.** An agent hook denies an AI agent's `git commit` or `git push` that skips hooks (`--no-verify`). A developer can bypass a blocking rule with a stated reason, which is recorded and counts against the rule's health. CI cannot be bypassed.
22. **Rule from words.** `tenet learn --rule "<statement>"` turns a rule a developer states in words into a candidate: Tenet proposes code that breaks it and code that follows it, the developer confirms or edits those examples, and the candidate then goes through the same validation, backtest, conflict check and approval as a learned rule (FR-7, FR-8, FR-9). Nothing is enforced before approval.
23. **Day-one rules from history.** `tenet sync --history` reads the Claude Code transcripts that already exist for the repository and the commits of the last `learning.history_days` days, so `tenet learn` finds corrections and can propose rules on the first day. `tenet init` offers to run it. The independence rule (FR-6) and approval (FR-9) apply unchanged.
24. **Auto-fix.** A rule may carry a fix (an ast-grep rewrite). The fix is generated with the rule and validated: applied to every correction's "before" code, it must give that correction's "after" code (ignoring whitespace), which the rule no longer matches; for a rule from words or an imported rule, one of its valid examples. The failure message (FR-11) shows the fix. `tenet fix` applies fixes to the working tree only when a developer runs it; no hook ever changes a file.
25. **Shared rule packs.** `tenet rule export` writes approved rules and their tests to one file; `tenet rule import` reads such a file into another repository. Imported rules are untrusted data (FR-19): they are loaded with the same checks as rule files and become candidates that need approval, validation and a passing conflict check in the receiving repository. Import makes no network connection and no LLM call. The rule file records where it was imported from.
26. **Model scorecard.** `tenet profiles --scorecard` reports, for each model used in the repository, breaks per 100 AI edits, per rule and in total, shows each rate with its uncertainty, and compares two models only on AI edits a rule covered: it says fewer breaks were recorded for one than for the other only when both have enough such edits and the difference is clear, and names what can distort this.
27. **Pre-edit warnings.** Before an AI edit, the agent hook tells the model which rules in `warn` or `block` mode apply to the file it is about to edit, with each rule's one-line summary. The note never grants or denies permission; no check runs and nothing is blocked at that point.

## 5. Non-functional requirements

| Area | Target |
|---|---|
| Check speed | < 2 s (95th percentile) for up to 20 changed files, on a project of up to 5,000 source files with 50 approved rules |
| False alarms | **Per rule:** fewer than 1 in 10 reported violations are false alarms, over a 30-day window with at least 10 reported violations. A false alarm is a violation marked wrong, suppressed or bypassed (behaviour, not only explicit clicks) |
| Security | A hostile repository cannot make Tenet run code, leak the API key, or redirect LLM traffic (FR-19). Release binaries, including the bundled ast-grep, are signed and published with checksums |
| Network | Only `tenet learn` opens a network connection, and only to the LLM endpoint in the user config. No telemetry |
| Privacy | Local by default. What is sent to the LLM, and nothing else (SPEC.md §9 lists the exact inputs of each call): (a) the user message and the AI edit it refers to, to detect a chat correction; (b) to cluster a correction and write a rule: the correction diffs, a chat correction's statement from (a), the one-line statements of the open and proposed clusters, the cluster's language and statement, and, to write the check, the rule description returned by the previous call and, on a retry, Tenet's own reason why the last attempt failed; (c) the rule summary plus the matched code snippet, to judge a borderline backtest hit; (d) a rule a developer states in words, with the examples the developer gives, to write examples and the check (FR-22). Each request also carries Tenet's fixed instructions for that call. All of it is redacted first. Never whole transcripts or whole files. With Ollama on its default local endpoint (`http://localhost:11434/v1`) nothing leaves the machine; a custom `base_url` sends the inputs to that host (owner decision P6-6) |
| Platforms | Windows, macOS, Linux glibc and Linux musl (Alpine); Native AOT builds for x64 and arm64 |
| Startup time | Hook command starts in < 100 ms (Native AOT); measured in CI on all three operating systems |
| Reliability | If Tenet crashes, the AI tools keep working. See the table below |
| Concurrency | Hooks, the CLI and parallel sessions write the same database safely (SQLite WAL mode, busy timeout) |
| Cost | LLM calls only when learning, never when checking or writing the handoff |

**Behaviour when Tenet itself fails (crash, timeout, missing binary):**

| Enforcement point | On Tenet failure | On a rule violation |
|---|---|---|
| Claude Code / Cursor hooks | Fail open, with a warning | Report to the model |
| git pre-commit | Fail open, with a warning | Block the commit for `block`-mode rules; print only for `warn`-mode rules |
| CI | Fail closed (the job fails) | Fail the job for `block`-mode rules; annotate only for `warn`-mode rules |

## 6. Build plan

| Phase | Weeks | Deliverable |
|---|---|---|
| 0. Spike | 1 | .NET 10 solution scaffold; parse one Claude Code transcript; list its edits and the user's corrections. Prove the risky parts: Native AOT build with SQLite and YAML, calling ast-grep as a process, hook start under 100 ms, and whether a Cursor hook can return a failure message to the model |
| 1. Capture + store | 3 | Hook-driven capture, SQLite store, redaction, git commit capture, user and repo config, hardened git calls, model resolution, `tenet init`, `doctor`, `uninstall`; first Native AOT build |
| 2. Corrections | 3.5 | Silent corrections with the noise rules, chat corrections, clustering with the independence rule, history import (`tenet sync --history`) |
| 3. Rules | 4 | Rule generation (ast-grep), validation, backtesting, rule tests, conflict check, CLI approval, rule from words, fix generation, rule packs, day-one rules in `tenet init` |
| 4. Enforcement | 3.5 | Claude Code + Cursor hooks, pre-commit, CI Action, rule modes, rule health and demotion, changed-lines filtering, failure messages, feedback and suppression, bypass guard, fixes in messages and `tenet fix`, pre-edit warnings |
| 5. Profiles + handoff | 1 | Violation counts and attribution, HANDOFF.md, AGENTS.md block, model scorecard |
| 6. Packaging + release | 2 | Per-OS builds (glibc and musl) with bundled ast-grep, signing and notarization, checksums, third-party notices, security policy, privacy page, winget, Homebrew, npm wrapper, CI recipes |
| 7. Measured dogfood | 3 | Measure against the exit criteria below |

About 21 weeks for one developer working with AI help, including about 2 weeks for the six features added on 2026-11-25 (FR-22 to FR-27) in Phases 2 to 4. Weeks are estimates.

**Dogfood starts early.** From the end of Phase 2, Tenet runs on two of our own projects so real corrections pile up while Phases 3–6 are built. Phase 7 is the measured period.

**Phase 7 exit criteria:**

- At least 5 approved rules per project, each learned from real corrections (rules from words and imported rules do not count).
- No rule in `block` mode with a false-alarm rate above 1 in 10 (rules with fewer than 10 reported violations are listed as "not enough data", not counted as passing).
- Check speed target met.
- No AI session blocked by a Tenet failure.

## 7. Open decisions

- Final name check: GitHub, npm, domain availability for "Tenet".

Decided:

- `HANDOFF.md` is git-ignored by default (a config switch can commit it).
- Licence: **MIT** (owner, 2026-11-25).
- First language for checks: **TypeScript** (owner, 2026-11-25). The first rules, fixtures and dogfood checks target TypeScript; ast-grep's other built-in languages stay allowed in rule files.
- Cursor feedback: the Cursor adapter is built from Cursor's hooks documentation (the `stop` follow-up message as the dependable channel) and confirmed with a live Cursor capture in T4.8 before release; if that capture shows no channel reaches the model, Cursor enforcement falls back to pre-commit plus the rules in AGENTS.md (owner, 2026-11-25).
