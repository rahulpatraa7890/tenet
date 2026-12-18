# Tenet — Architecture

Built on .NET 10 (C# 14), shipped as one Native AOT executable with a bundled ast-grep binary beside it. See TECH_STACK.md.

Tenet learns your project's rules from AI coding sessions and git history, turns them into executable checks, and enforces them on every AI model's edits.

**One line:** an agent that learns the rules (the teacher) + a tool that enforces them (the referee).

> Diagrams are in Mermaid. They render on GitHub, in VS Code (Markdown Preview Mermaid Support extension) and in most markdown viewers.

> Scope: items marked **(v2)** are not in the first version. REQUIREMENTS.md §3 is the single source of truth for scope.

---

## 1. System overview

```mermaid
flowchart LR
    subgraph SOURCES["Sources (read-only)"]
        CC["Claude Code<br/>~/.claude/projects/*.jsonl"]
        GIT["Git repo<br/>commits, diffs, notes"]
        CU["Cursor chat history (v2)<br/>workspaceStorage SQLite"]
        CX["Codex / others (v2)<br/>~/.codex/sessions"]
        GH["GitHub PRs (v2)<br/>review comments"]
    end

    subgraph TOOL["Tenet tool — plain code, deterministic"]
        CAP["1. Capture<br/>hook-driven ingest + parsers"]
        RED["Secret redactor"]
        STORE[("Local store<br/>.tenet/tenet.db (SQLite)")]
        RUN["4. Check runner<br/>ast-grep + import patterns"]
        PROF["5. Model profiles<br/>break counts per model"]
        HAND["6. Handoff writer<br/>HANDOFF.md + AGENTS.md block"]
    end

    subgraph AGENT["Tenet agent — LLM, runs on demand"]
        FIND["2. Correction finder<br/>chat + silent git corrections"]
        GEN["3. Check generator<br/>rule → ast-grep YAML"]
        BT["Backtester<br/>replays rule on git history"]
        BUG["Bug-fix → rule (v2)"]
    end

    subgraph RULES["In the repo (committed)"]
        RULEF[".tenet/rules/*.yml<br/>approved checks"]
        AGM["AGENTS.md<br/>managed rules block"]
    end

    subgraph HOOKS["Enforcement points"]
        HCC["Claude Code hooks<br/>SessionStart / PreToolUse /<br/>PostToolUse / Stop"]
        HCU["Cursor hooks"]
        PRE["git pre-commit / post-commit"]
        CI["CI / GitHub Action"]
        MCP["MCP server (v2)<br/>any agent can query"]
    end

    DEV(["Developer<br/>approves rules,<br/>marks false alarms"])

    CC --> CAP
    GIT --> CAP
    CU -.-> CAP
    CX -.-> CAP
    GH -.-> CAP
    HCC -- "transcript path" --> CAP
    PRE -- "new commit" --> CAP
    CAP --> RED --> STORE
    STORE --> FIND --> GEN --> BT
    BUG -.-> GEN
    BT -- "proposal + evidence" --> DEV
    DEV -- "approve" --> RULEF
    RULEF --> AGM
    RULEF --> RUN
    HCC --> RUN
    HCU --> RUN
    PRE --> RUN
    CI --> RUN
    RUN -- "fail: rule + reason<br/>back to the model" --> HCC
    RUN --> PROF --> STORE
    DEV -- "tenet wrong" --> PROF
    STORE --> HAND
    PROF --> HAND
    MCP -.-> STORE
```

**Key design rule:** the LLM only *proposes and builds* rules. Plain code *enforces* them. Checks never call an LLM, so they are fast, free and give the same answer every time.

**No daemon in v1.** Capture is driven by hooks: each Claude Code hook call passes the transcript path, and `tenet hook` reads only the lines added since its last read (it stores the byte offset). A git post-commit hook records commits. `tenet sync` catches up anything missed. A background watcher daemon is v2, needed only for tools that have no hooks.

---

## 2. The learning loop (correction → enforced check)

```mermaid
sequenceDiagram
    autonumber
    participant Dev as Developer
    participant AI as AI model (any)
    participant Cap as Capture
    participant Ag as Tenet agent
    participant Rules as .tenet/rules
    participant Run as Check runner

    AI->>Dev: Writes db.query() inside routes/orders.ts
    Dev->>Dev: Moves it to orderRepository before committing (silent correction)
    Cap->>Cap: Diff: AI's final lines vs committed lines (formatting-only changes ignored)
    Cap->>Ag: Cluster reaches 3 corrections
    Ag->>Ag: Infer rule: "routes/ must not import the DB client"
    Ag->>Ag: Generate ast-grep rule, check that it parses and runs
    Ag->>Ag: Backtest on git history: would catch 7 past cases, 0 hits in today's code
    Ag->>Dev: Proposal + evidence (commit links)
    Dev->>Rules: Approve
    Note over AI,Run: Later, in any tool, any model
    AI->>Run: Edits routes/payments.ts (hook fires)
    Run-->>AI: FAIL: rule "db-via-repository" — use the repository layer
    AI->>AI: Fixes the code
    Run->>Run: Records: model X broke this rule once
```

---

## 3. The handoff loop (session dies → next model continues)

```mermaid
flowchart TD
    A["Session running in Claude Code"] -->|every edit and every turn| B["PostToolUse and Stop hooks update progress:<br/>task, files touched, todo steps done"]
    B --> C[".tenet/HANDOFF.md always current"]
    A -->|subscription ends / rate limit| D["Session stops suddenly"]
    D --> E["Nothing lost: handoff was written continuously"]
    E --> F["Open Cursor / Codex"]
    F --> G["Agent reads AGENTS.md → points to HANDOFF.md"]
    G --> H["Handoff includes:<br/>• where work stopped, half-done files<br/>• next step<br/>• rejected approaches<br/>• model warnings: one top section with a line per model, so THIS model finds its own"]
    H --> I["First edits run through the check runner"]
    I -->|rule broken| J["Caught immediately, model fixes it"]
    I -->|all pass| K["Work continues safely"]
```

The handoff is written by plain code, with no LLM call. Each field has a concrete source:

| Field | Source |
|---|---|
| Task | The user's latest request in the session |
| Done steps, next step | The agent's own todo / plan list from its tool calls |
| Half-done files | Files the AI edited that are not yet committed |
| Rejected approaches | Chat corrections already found for this session |
| Model warnings | Every model's profile: one top section with a line per model that has breaks (SPEC.md §5.6; DECISIONS W4-f T5.5-1) |

`HANDOFF.md` is git-ignored by default and has one section per session updated in the last 7 days, newest first, so two parallel sessions do not overwrite each other. The `AGENTS.md` managed block is rewritten only when a rule is approved, edited or changes mode, so normal work never leaves the tree dirty.

---

## 4. Components

| # | Component | Type | Version | Responsibility | Runs when |
|---|---|---|---|---|---|
| 1 | Capture | Tool | v1 | Reads new transcript lines and new commits; parses sessions into a common event format; records AI edits (from tool calls). Parsers skip unknown fields and event kinds with a warning | On every Claude Code hook call, on post-commit, on `tenet sync` |
| 2 | Correction finder | Agent | v1 | Finds chat corrections ("no, do it this way") and silent corrections (AI's final lines vs committed code, noise filtered); assigns each to a cluster | After a session ends or a commit lands |
| 3 | Check generator | Agent | v1 | Turns a rule into an ast-grep YAML rule (including import patterns) and a one-line note; the rule's test file is written at approval (FR-18) | When a cluster reaches the threshold (default 3) |
| — | Backtester | Agent + tool | v1 | Runs the candidate check on past commits and today's code; reports catches, false alarms and existing hits | Before every proposal |
| 4 | Check runner | Tool | v1 | Runs approved checks on changed files; in hooks and pre-commit keeps only hits on changed lines; honours `tenet-ignore` comments (reason required); applies each rule's mode (off / shadow / warn / block); records the same content only once; returns rule id, file, line and how to fix | After every AI edit, pre-commit, CI |
| 5 | Model profiles | Tool | v1 | Counts rule breaks per model per rule; resolves the session's current model; records `tenet wrong` feedback | After every check run |
| — | Rule health | Tool | v1 | Tracks each rule's false-alarm rate; demotes a rule one step locally when it is above the limit; lists it in `tenet review`. Never promotes | After every check run except in CI, after `tenet wrong`, at the start of `tenet review` (SPEC.md §7.12; DECISIONS W4-f T4.10-1) |
| — | Rule tests + conflict check | Tool | v1 | Writes a test file per rule at approval and runs it; refuses a candidate whose required code breaks another rule | At approval, on `tenet rule test`, in CI |
| — | Bypass guard | Tool | v1 | Denies an AI agent's `git commit` / `git push` that skips hooks; records developer bypasses with their reason | Before the agent runs a shell command |
| — | Rule from words | Agent + tool | v1 | Turns a rule a developer states in words into confirmed examples, a check and a candidate (FR-22) | `tenet learn --rule` |
| — | History importer | Tool | v1 | Ingests the existing transcripts and recent commits of a repository so rules can be learned on day one (FR-23) | `tenet sync --history`, offered by `tenet init` |
| — | Auto-fix | Agent + tool | v1 | Generates and validates a fix per rule; shows it in failure messages; applies fixes only on `tenet fix` (FR-24) | With rule generation; on `tenet fix` |
| — | Rule packs | Tool | v1 | Exports approved rules; imports packs as candidates that need approval (FR-25) | `tenet rule export` / `import` |
| — | Model scorecard | Tool | v1 | Breaks per 100 AI edits per model, with a comparison when the sample is large enough and never an overall ranking (FR-26; SPEC.md §7.21; DECISIONS W4-f T5.6-3) | `tenet profiles --scorecard` |
| — | Pre-edit warnings | Tool | v1 | Tells the model which rules apply to a file before it edits it; never blocks (FR-27) | Agent pre-tool-use hook |
| — | Doctor / uninstall | Tool | v1 | Checks the installation with a fix hint per problem; removes everything `init` added | By the developer |
| 6 | Handoff writer | Tool | v1 | Keeps HANDOFF.md current; rewrites the AGENTS.md managed block when rules change; adds model-specific warnings | HANDOFF.md after every edit and every turn (PostToolUse and Stop); AGENTS.md on rule change |
| 7 | Rule review | Agent + tool | v2 | Flags rules that conflict with today's code; suggests retiring unused ones (never deletes silently) | Weekly / on demand |
| — | Watcher daemon | Tool | v2 | Watches transcript folders of tools that have no hooks | Always (background) |
| — | MCP server | Tool | v2 | Lets any agent ask: rules for this file, check this file, get handoff | On request |
| — | CLI | Tool | v1 | `tenet init`, `doctor`, `uninstall`, `sync`, `learn`, `review`, `backtest`, `check`, `wrong`, `rule mode`, `rule test`, `rule export`, `rule import`, `fix`, `profiles`, `handoff`, `hook` (full list in SPEC.md §2) | By the developer; `learn` also starts detached after a session ends or a commit lands |

**Attribution of violations.** In a hook the model is the session's current model. Claude Code does not send the model with each edit, so it is taken from the model-switch hook, else the session-start hook, else the transcript, else `unknown` (SPEC.md §7.9). At pre-commit and in CI, a violation is attributed to a model only when the violating lines match a recorded AI edit; otherwise it is stored as `unknown` and left out of profiles. Git AI notes are not used in v1, and in CI the model is always `unknown` (SPEC.md §7.9; DECISIONS W4-f T5.1-2, T5.1-3).

**When Tenet itself fails.** Hooks and pre-commit fail open with a warning; CI fails closed. See REQUIREMENTS.md §5.

---

## 5. Data model (SQLite: `.tenet/tenet.db`)

| Table | Key fields | Purpose |
|---|---|---|
| `schema_version` | version, applied_at | Drives migrations when Tenet is upgraded |
| `sessions` | id, tool (claude-code / cursor), model, transcript_path, read_offset, started_at, ended_at, status (active / ended), transcript_missing_noted (0 / 1; migration 002) | One AI session, how far its transcript has been read, and whether a missing transcript was already logged (SPEC.md §7.1 step 3) |
| `events` | payload_json shapes: user_msg `{text}`, ai_msg `{model,text}`, tool_call `{model,tool,input}` (input is the tool input as a JSON string), edit `{model,tool,file,replaced|null,written,replace_all}` (`replace_all` from PLAN T2.11; a stored edit event without it is read as false, SPEC §7.1 step 6). Columns: id, session_id, line_offset, seq, ts, kind (user_msg / ai_msg / tool_call / edit), file, payload_json, chat_scanned_at (NULL = a user message not yet judged for chat corrections, SPEC.md §7.3; migration 005, DECISIONS P2-30); unique (session_id, line_offset, seq) | Normalised transcript events (redacted). `line_offset` is the byte position of the transcript line, `seq` the item within it, so a re-read line is never stored twice |
| `ai_edits` | id, session_id, line_offset, seq, model, file, before_hash, after_text, ts, source (live / history), matched_commit_sha (NULL = not yet matched to a commit; T2.1's migration); unique (session_id, line_offset, seq) | What the AI wrote |
| `commits` | sha, patch_id (NULL for merge and empty commits), ts, author, message, files_json, corrections_scanned_at (NULL = not yet processed for silent corrections; T2.1's migration) | Git commits; `patch_id` lets an amended or rebased commit be counted once |
| `clusters` | id, rule_statement, language, status (open / proposed / closed), close_reason, independent_size, created_at (C2 sees clusters newest first by it) | A group of similar corrections; `independent_size` counts distinct sessions (SPEC.md §7.4) |
| `corrections` | id, source (chat / silent_git; the migration's CHECK allows only these two; review / bugfix are v2), session_id, model, commit_sha (silent_git only), file, language, ts, before, after (NULL only for a chat correction with no later AI edit to the region, SPEC.md §7.3), rule_statement, cluster_id, evidence_ref (format in the notes below; T2.1); unique (source, evidence_ref), so a resumed `learn` never stores a correction twice | A single observed correction |
| `rule_candidates` | id (integer), origin (learned / words / imported), cluster_id (learned only; unique: at most one candidate per cluster, ever), rule_id (slug as a rule file `id`; unique among `proposed` candidates), summary, rationale, language (a canonical ast-grep language name), files_json, check_kind (`ast-grep`), check_body (the ast-grep rule object as JSON text, the tree of `RuleCheck`), fix, fix_rejected_reason (never both), message, examples_json (words and imported: a list of `{kind: invalid / valid, code, source: developer / llm / pack}` with at least one of each kind), source_pack and source_rule (imported only; slugs), backtest_json (opaque JSON, T3.6), status (proposed / approved / rejected); every text, rule, fix, file, example and backtest value redacted (T3.4's migration; DECISIONS P3-4) | Proposed rule with evidence. Approving or rejecting a learned candidate closes its cluster in the same transaction, with `close_reason` `approved` / `rejected` |
| `rules` | id (slug), summary, check_path (`.tenet/rules/<id>.yml`), created_from (the `learned_from` kinds in file order without repeats, comma-joined, e.g. `silent_git,chat`), approved_by, approved_at (plain date `yyyy-MM-dd`), mode (off / shadow / warn / block); summary and approved_by redacted (T3.1's migration; DECISIONS P3-1) | Index of `.tenet/rules/*.yml`, rebuilt from the files that load, by the caller after every successful full load |
| `violations` | id, rule_id, mode (shadow / warn / block), model (or `unknown`), tool, source (hook / pre-commit / ci / check; `check` is a plain `tenet check`), session_id, file, line (1-based; the hit's latest position, updated when the same violation is found again), content_hash (SHA-256 of the hit's line text, trailing whitespace trimmed, LF: 64 lowercase hex digits, checked by format), occurrence (0-based index of this content hash among the rule's hits in the file, in line order), ts, status (open / fixed / wrong / not_wanted / suppressed / bypassed), reason (the suppression or bypass reason); model, file and reason redacted; no foreign key from `rule_id` to `rules`, whose rows `IRuleIndex` replaces (T4.1's migration; DECISIONS W4-d) | Every check failure. A unique index on `(rule_id, file, coalesce(session_id, ''), source, content_hash, occurrence)`, without `line`, so a line moved by an edit above it keeps its row, identical lines stay distinct, sessionless runs also deduplicate and sources stay apart (DECISIONS T4.3-1) |
| `rule_local_demotions` | rule_id (primary key; no foreign key to `rules`), demoted_to (warn / shadow), false_alarm_rate, sample, at (T4.1's migration; DECISIONS W4-d) | A demotion applied on this machine only; the rule file is not changed |
| `rule_health` (query) | rule_id, reported, false_alarms (by kind), false_alarm_rate, window | Computed from `violations` on read by a query inside `IRuleHealthStore`, not a SQL view (DECISIONS W4-d). Breaks are distinct (rule, file, content_hash) groups (DECISIONS W4-f T4.10-2); the query reads the covering index `violations_health_groups` on `(rule_id, file, content_hash, ts, mode, status)`, added by migration 011, which also drops the earlier `violations_health` index on `(rule_id, ts, mode, status)` (DECISIONS T4.10-r1) |
| `handoffs` | id, session_id (unique: one row per session, replaced on each save), task, done_json, next_step, half_done_json, rejected_json (the JSON columns are arrays of strings), updated_at; every text redacted (T5.3's migration; DECISIONS P5-3) | Latest handoff state per session (SPEC.md §7.10) |
| `model_profiles` (query) | model, rule_id, breaks, fixes, last_seen | Aggregated from `violations` on read by a query inside `IModelProfileStore`, not a SQL view or a stored table (SPEC.md §7.9; DECISIONS W4-f T5.2-1) |
| `llm_results` | call_id, prompt_version, model, input_hash, output_json, created_at | Cache of validated LLM outputs, so the same redacted input is never paid for twice (SPEC.md §9.1) |
| `llm_usage` | id, call_id, model, input_tokens, cache_read_tokens, cache_write_tokens, output_tokens, latency_ms, outcome (valid / invalid / timeout / failed), from_cache, at | One row per LLM call made or answered from the cache; feeds the cost line of `tenet learn` (SPEC.md §9.1) |
| `leases` | name (primary key; only `learn` in v1), holder, expires_at | Keeps one `tenet learn` running at a time; a lease past `expires_at` is stale (SPEC.md §9; T2.8's migration) |

Notes:

- **Rule files are the source of truth.** Rules live in the repo (`.tenet/rules/*.yml`) so they are reviewed in pull requests like code. The `rules` table is only an index and is rebuilt from the files whenever they change.
- **`corrections.evidence_ref`** (T2.1, DECISIONS P2-15) names the place a correction was found, built only from keys, so finding the same correction again (a resumed or repeated `learn`) gives the same value. `chat`: `<session id>:<line_offset>:<seq>`, the `events` key of the user message. `silent_git`: `<commit sha>:<session id>:<line_offset>:<seq>:<hunk>`, where session id, `line_offset` and `seq` are the `ai_edits` key of the AI edit that started the edited region (SPEC.md §7.2) and `hunk` is the 0-based index of the hunk among all differing hunks of that region's diff, counted before the noise filters. The hunk index stays the same only while the line diff is deterministic and the redaction of both texts is unchanged; a change to either can give a found-again hunk a new index. Numbers are decimal with no sign and no leading zeros. The session id and commit sha in it are the correction's own `session_id` and `commit_sha`; the store builds the value itself and refuses a key not in its expected form (SPEC.md §6).
- **Cluster membership.** A correction joins one cluster, which must be `open` or `proposed` and have the correction's language; a new cluster takes the language of its first correction. `independent_size` is recomputed, in the same transaction that adds a correction, as the number of distinct `session_id` values among the cluster's corrections (SPEC.md §7.4). A correction that has no rule statement yet (a silent one) takes the one C2 gave when it joins. When that size reaches `learning.cluster_threshold`, an open cluster becomes `proposed` in the same transaction (R-PAT-8; DECISIONS P2-31).
- **Violation status.** A violation becomes `fixed` when the next check of the same file in the same session no longer reports that rule on that line. `wrong` (pattern matched wrongly) and `not_wanted` (rule not wanted here) are set by `tenet wrong`; `suppressed` by a `tenet-ignore` comment; `bypassed` by a developer bypass with a reason. A new violation starts as `open`, or as `suppressed`. The legal moves are `open` → `fixed` / `wrong` / `not_wanted` / `suppressed` / `bypassed`, `fixed` → `wrong` / `not_wanted`, and `fixed` → `open` when the fixed hit comes back (owner decision 2026-12-14); every other move, including marking a `wrong` violation again, is an error (R-PAT-8; DECISIONS W4-d).
- **Concurrency.** Hooks, the CLI and parallel sessions all write this file. It runs in WAL mode with a busy timeout, and every write is a short transaction. Migrations run together in one transaction (SPEC.md §5.7; DECISIONS G1-f).
- The database is local and git-ignored, so corrections and profiles are per developer. Approved rules are shared through the repo.
- **Reopening a violation** (owner decision 2026-12-15, DECISIONS W4-f T4.3-3). Besides `fixed → open` (DECISIONS W4-e), `suppressed → open` and `bypassed → open` are legal: a hit whose stored row is `suppressed` (its `tenet-ignore` comment was removed) or `bypassed` (a later commit made without `TENET_BYPASS`) is reported again and the row moves back to `open` (SPEC.md §7.8).

---

## 6. Folder layout of a project using Tenet

```
your-project/
├── AGENTS.md                 # managed block: "<!-- tenet:begin --> ... <!-- tenet:end -->"
├── CLAUDE.md                 # one line: @AGENTS.md
└── .tenet/
    ├── config.yml            # learning, rule and hook settings (committed; never holds keys or LLM settings)
    ├── rules/                # approved checks (committed)
    │   ├── db-via-repository.yml
    │   ├── no-console-log.yml
    │   └── tests/            # one test file per rule (committed)
    │       └── db-via-repository.test.yml
    ├── HANDOFF.md            # current progress (git-ignored by default)
    └── tenet.db              # local store (git-ignored)
```

LLM settings (provider, endpoint, models) are **not** in the project. They live in the user config outside the repo: `%APPDATA%\tenet\config.yml` on Windows, `~/.config/tenet/config.yml` elsewhere. A repository can therefore never redirect LLM traffic or pick the key.

## 7. Source code layout (the Tenet repo itself, .NET 10)

```
tenet/
├── README.md                    # what Tenet is, repository map, how to build and test
├── AGENTS.md, CLAUDE.md         # binding rules for AI agents (CLAUDE.md is one line: @AGENTS.md)
├── CHANGELOG.md                 # user-visible changes (R-VER-6)
├── THIRD-PARTY-NOTICES.md       # shipped dependencies and their licences (R-DEP-5)
├── Tenet.slnx
├── global.json                  # pinned .NET SDK (the AOT compiler version follows it)
├── Directory.Build.props        # net10.0, C# 14, nullable, warnings as errors, version, NuGet audit, lock files
├── Directory.Packages.props     # central NuGet versions
├── .claude/skills/              # agent playbooks S-1 … S-11 (index: docs/requirements/SKILLS.md)
├── src/                         # Directory.Build.props here: PublishAot and the eight RIDs for every shipped project
│   ├── Tenet.Core/              # event model, SQLite store (Microsoft.Data.Sqlite), redaction, config, GitClient
│   ├── Tenet.Capture/           # incremental ingest + parsers: ClaudeCode, Git; (v2) watcher daemon, Cursor, Codex
│   ├── Tenet.Agent/             # correction finder, clustering, check generator, backtester (Microsoft.Extensions.AI)
│   ├── Tenet.Checks/            # check runner: ast-grep engine (CLI + JSON), changed-line filter, suppression; Roslyn (v2)
│   ├── Tenet.Handoff/           # HANDOFF.md + AGENTS.md writer, model warnings
│   ├── Tenet.Profiles/          # violation counting, attribution, feedback, model profiles
│   ├── Tenet.Mcp/               # (v2) MCP server (ModelContextProtocol SDK)
│   ├── Tenet.Hooks/             # hook entry points: Claude Code, Cursor, git pre-commit and post-commit
│   └── Tenet.Cli/               # `tenet` executable (System.CommandLine + Spectre.Console), Native AOT
├── tests/
│   ├── Tenet.Core.Tests/
│   ├── Tenet.Capture.Tests/
│   ├── Tenet.Agent.Tests/
│   ├── Tenet.Checks.Tests/
│   ├── Tenet.Profiles.Tests/
│   ├── Tenet.Handoff.Tests/
│   ├── Tenet.Hooks.Tests/
│   ├── Tenet.Cli.Tests/
│   ├── Shared/                  # helpers compiled into every test project
│   └── fixtures/                # sample transcripts + sample repos (redacted)
├── tools/ast-grep/              # VERSION, CHECKSUMS, AstGrep.targets, AstGrep.proj (fetches and checks the binary once per build, so parallel projects never race) and sgconfig.yml (Tenet's own ast-grep config, SPEC §7.13); the build fetches the official binary per RID into tools/ast-grep/<rid>/ (git-ignored) and fails on a checksum mismatch; the first build needs the network (offline: place the official binary there yourself, it is still checked)
├── spikes/                      # Phase 0 throw-away experiments (not in the solution)
├── .github/workflows/           # build, test, AOT publish per OS, sign and package
└── docs/
    ├── DECISIONS.md             # decision log: owner decisions and major changes (R-WORK-4)
    ├── requirements/            # the binding documents: REQUIREMENTS, ARCHITECTURE, TECH_STACK, SPEC, RULES, PLAN, SKILLS
    ├── spikes/                  # Phase 0 findings and redacted sample payloads
    ├── proposals/               # design proposals and their approval status
    ├── research/                # background research
    └── agents/                  # MASTER_PROMPT.md: the prompt that starts or resumes an AI coding session
```

`Tenet.Cli` references the other projects and is the only one published. All projects are AOT-compatible (`<IsAotCompatible>true</IsAotCompatible>`).

**Folders for security-sensitive code** (owner decision, 2026-11-25). The code that RULES.md R-REV-4 lists must live in these folders, so `.github/CODEOWNERS` can require the owner's review for every change to it. Code for these areas is never placed elsewhere.

| R-REV-4 area | Folder |
|---|---|
| `GitClient` | `src/Tenet.Core/Git/` |
| Config loading (user and repo config) | `src/Tenet.Core/Config/` |
| Redaction (`IRedactor`, `Redacted<T>`) | `src/Tenet.Core/Redaction/` |
| Rule file loader (`IRuleFileStore`) | `src/Tenet.Checks/RuleFiles/` |
| Hook adapters | `src/Tenet.Hooks/` (the whole project) |
| What `tenet init` writes | `src/Tenet.Cli/Init/`, and the AGENTS.md block writer in `src/Tenet.Handoff/AgentsBlock/` |
| LLM request building and prompt files | `src/Tenet.Agent/Llm/`, `src/Tenet.Agent/Prompts/`, and its abstractions in `src/Tenet.Core/Llm/` (DECISIONS P2-27) |
| Rule pack reader and writer | `src/Tenet.Checks/RulePacks/` |
| `tenet fix` file writer | `src/Tenet.Checks/Fixes/` |
| History importer, which reads the Claude Code folder | `src/Tenet.Capture/History/` |
| Release and CI workflows | `.github/` |

**The one `HttpClient` owner** (owner decision 2026-12-10, DECISIONS P2-26). `LlmHttpClientFactory` in `src/Tenet.Agent/Llm/` is the only file that touches `HttpClient`: it builds the handler (proxy, `NO_PROXY`, custom CA, response limit), creates the `HttpClient` and builds the Microsoft.Extensions.AI `IChatClient` from it. The same single class also implements the Anthropic transport interface (send the request, bounded read of the response); no second class in that file touches `HttpClient`, so R-ARCH-4 and R-ARCH-9 ("the one class") hold. Every class other than `LlmHttpClientFactory` receives an `IChatClient` or the transport interface, never an `HttpClient`. `anthropic` uses Tenet's own `IChatClient` adapter, which builds the JSON on top of the transport. It is the one `.editorconfig` exemption in `Tenet.Agent` (R-ARCH-9), added in T2.5.

---

## 8. Example generated rule (`.tenet/rules/db-via-repository.yml`)

```yaml
id: db-via-repository
summary: Route files must not call the database directly; use the repository layer.
rationale: Keeps queries in one place so they can be tested and changed without touching routes.
mode: warn
learned_from:
  - kind: silent_git
    commits: [a1b2c3d, e4f5a6b, 9c8d7e6]
  - kind: chat
    session: 0f3c2a9e-7b41-4d2e-9a6c-5e8b1d4f7a20
backtest:
  past_catches: 7
  current_hits: 0
approved_by: you
approved_at: 2026-11-25
check:
  engine: ast-grep
  language: typescript
  files: ["src/routes/**/*.ts"]
  rule:
    any:
      - kind: import_statement
        has:
          field: source
          regex: "(/|[\"'])db(/|[\"'])|prisma"
      - pattern: db.$METHOD($$$)
message: >
  Database access belongs in src/repositories/. Move this call into a repository
  function and call that from the route.
```

A newly approved rule starts in `warn` mode; a developer promotes it to `block` with `tenet rule mode`. The rule file is data only: a file with an unknown key, or one that names a library, command or other file, is not loaded.

Everything under `check.rule` is passed to ast-grep unchanged, so it must be a valid ast-grep rule object. The import branch matches on the import's `source` node rather than a pattern with a metavariable inside a string, because ast-grep does not treat `"$PATH"` inside a string literal as a metavariable.

---

## 9. Security and privacy

- **Local first.** Transcripts, the database and backtests stay on the developer's machine.
- **Redaction before storage.** API keys, tokens, passwords and `.env` values are removed before anything is saved (gitleaks-style regex rules in `Tenet.Core`).
- **LLM calls send only what is needed**, already redacted, and never whole transcripts or whole files:
  - to detect a chat correction: the user message and the AI edit it refers to;
  - to cluster and write a rule: the correction diffs;
  - to judge a borderline backtest hit: the rule and the matched code snippet;
  - to turn a rule stated in words into examples and a check: the statement and the examples the developer gave.
- **Local models (Ollama)** are supported for teams that cannot send code out; with Ollama's default local endpoint (`http://localhost:11434/v1`) nothing leaves the machine, while a custom `base_url` sends the inputs to that host (owner decision P6-6).
- **API keys come from environment variables only.** `.tenet/config.yml` is committed and never holds a key.
- **A repository is untrusted data.** Repo config cannot set the LLM endpoint, key source or any command. Tenet's own git calls disable the git config options that run code (`core.fsmonitor`, external diff, textconv). Rule files cannot load code or libraries, and Tenet never loads ast-grep project config from the repository. Rule messages shown to the model are short plain text inside a fixed template. LLM calls offer the model no tools.
- **Network.** Only `tenet learn` opens a network connection, and only to the LLM endpoint in the user config. No telemetry, no update check.
- **Nothing is enforced without approval.** Every rule needs a developer's yes. Tenet may demote a rule; it never promotes one.
- **Read-only on AI tools.** Tenet reads transcript files; it never edits another tool's data.
