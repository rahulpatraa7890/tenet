# Tenet — Technical Specification (v1)

This document says exactly **how** v1 behaves. REQUIREMENTS.md says *what* and *how well*; ARCHITECTURE.md gives the shape; RULES.md gives the rules the code must follow.

"FR-n" means functional requirement n in REQUIREMENTS.md §4. **Must** means no exceptions.

Items marked **[verify]** depend on another tool's current behaviour. Phase 0 confirms each one against that tool's official documentation **and a real captured payload**, and records the result in `docs/spikes/`. If the result differs, this document is corrected before the code is written.

---

## 1. Domain language

Use these words, with these meanings, everywhere (code, tests, messages):

| Term | Meaning |
|---|---|
| Session | One conversation in one AI tool |
| Event | One normalised transcript item: user message, AI message, tool call or edit |
| AI edit | Text the AI wrote into a file through a tool call |
| Commit | A git commit, identified by `sha` and by `patch_id` |
| Correction | One observed case of a human changing or rejecting AI work |
| Cluster | A group of corrections that state the same rule |
| Rule candidate | A proposed rule with its check and backtest evidence, waiting for approval |
| Rule | An approved check stored as `.tenet/rules/<id>.yml` |
| Mode | How strongly a rule is applied: `off`, `shadow`, `warn` or `block` (§4.1) |
| Hit | One place where a rule matches code |
| Violation | A hit that was recorded at an enforcement point |
| Rule health | A rule's false-alarm rate over a recent window (§7.12) |
| Handoff | The current progress note for the next model |

---

## 2. Command-line interface

One executable, `tenet`. Every verb is one Command + one Handler (R-PAT-5).

| Verb | Arguments | What it does | FR |
|---|---|---|---|
| `tenet init` | `[--no-hooks]` | Creates `.tenet/`, the repo `config.yml`, `.gitignore` entries, the AGENTS.md block, CLAUDE.md include line, Claude Code and Cursor hook config, git pre-commit and post-commit hooks. Safe to run twice (no duplicates) | FR-16 |
| `tenet doctor` | `[--format text\|json]` | Checks the installation and prints one line per check with a fix hint (§7.14) | FR-20 |
| `tenet uninstall` | `[--purge]` | Removes everything `init` added to hook configs and git hooks; `--purge` also deletes `.tenet/tenet.db` and logs. Rule files are never deleted (§7.15) | FR-20 |
| `tenet sync` | — | Reads all unread transcript lines and unrecorded commits for this repo | FR-1 |
| `tenet learn` | `[--detach]` | Runs the agent: find corrections → cluster → generate → validate → backtest → store candidates. The only verb that calls an LLM | FR-4…FR-8 |
| `tenet review` | — | Interactive: for each candidate show summary, check, evidence, conflicts; approve / edit / reject. Also lists rules with poor health and offers to demote them | FR-9, FR-17 |
| `tenet backtest` | `<candidate-id \| rule-id>` | Re-runs the backtest and prints catches and hits with commit links | FR-8 |
| `tenet check` | `[--changed \| --staged \| --all] [--files <path>…] [--format text\|json\|github] [--ci]` | Runs approved rules. Default `--changed` (working tree vs HEAD). `--all` also reports unused suppressions | FR-10 |
| `tenet wrong` | `<violation-id> --reason mismatch\|not-wanted` | Marks a violation as a false alarm: the pattern matched wrongly, or the rule is not wanted here | FR-12 |
| `tenet rule mode` | `<rule-id> <off\|shadow\|warn\|block>` | Sets the rule's mode in its file and rewrites the AGENTS.md block | FR-17 |
| `tenet rule test` | `[<rule-id>]` | Runs the rule's test file (all rules when no id) | FR-18 |
| `tenet profiles` | `[--model <name>]` | Shows breaks and fixes per model per rule | FR-13 |
| `tenet handoff` | — | Prints the current handoff | FR-14 |
| `tenet hook` | `<tool> <event>` | Entry point for hooks; reads the payload on stdin. See §3 | FR-1, FR-10, FR-11, FR-21 |

Output formats: `text` is for people; `json` is a stable, source-generated schema; `github` prints GitHub Actions workflow commands (`::error file=…,line=…::…` for block-mode violations, `::warning` for warn-mode) so violations appear as annotations on the pull request.

---

## 3. Hooks

### 3.1 Hook commands

| Command | Called by | Does |
|---|---|---|
| `tenet hook claude-code session-start` | Claude Code SessionStart | Registers the session and its model when the payload has one; runs a time-boxed `sync` |
| `tenet hook claude-code model-switch` | Claude Code PostModelSwitch (documented, payload `from_model`, `to_model`; a headless run cannot switch model, so the live payload is captured in T1.13 from an interactive `/model` switch) | Updates the session's current model |
| `tenet hook claude-code pre-tool-use` | Claude Code PreToolUse, matcher `Bash` | Bypass guard (§7.16): denies a `git commit` or `git push` that skips hooks |
| `tenet hook claude-code post-tool-use` | Claude Code PostToolUse, matcher `Edit\|Write` | Ingests new transcript lines; runs checks on the edited file, changed lines only; updates the handoff |
| `tenet hook claude-code stop` | Claude Code Stop | Ingests the rest; closes the session; starts `tenet learn --detach` if `learning.auto` is on |
| `tenet hook cursor after-edit` | Cursor `afterFileEdit` (documented; live capture in T4.8) | Runs checks on the edited file |
| `tenet hook cursor stop` | Cursor `stop` hook (documented; live capture in T4.8) | Returns violations still open in this conversation as a follow-up message |
| `tenet hook git pre-commit` | git pre-commit | `check --staged` |
| `tenet hook git post-commit` | git post-commit | Records the commit; starts `tenet learn --detach` if `learning.auto` is on |

**Every hook entry that `tenet init` writes sets its own timeout** (`"timeout": 2`; the field is in seconds in both Claude Code and Cursor). Claude Code's default command-hook timeout is 600 seconds, so Tenet never relies on the default.

### 3.2 Adapters

Each tool has one `IHookAdapter` (R-PAT-2). It turns the tool's payload into a `HookRequest` and turns a `HookResponse` back into that tool's exit code, stdout and stderr. The rest of the code never sees a tool-specific payload.

**Claude Code** (confirmed in T0.8 against the official hooks reference and real payloads from Claude Code 2.1.332; samples in `docs/spikes/payloads/claude-code/`):

- The payload is JSON on stdin. Every event has `session_id`, `transcript_path`, `cwd`, `hook_event_name`, and usually `prompt_id`, `permission_mode`, `effort`. Tool events add `tool_name`, `tool_input`, `tool_use_id`; PostToolUse also `tool_response` and `duration_ms`. SessionStart adds `source` (`startup`, `resume`, `clear`, `compact`, `fork`) and **only sometimes** `model`. Stop adds `stop_hook_active` and `last_assistant_message`. Unknown fields are ignored (new ones appear between versions).
- `tool_input.file_path` is absolute and uses the OS separator (backslashes on Windows); the adapter normalises it (R-CODE-10).
- **The PostToolUse payload has no model name.** See §7.9 for how the model is found.
- For PostToolUse, exit code 2 shows stderr to the model (the edit has already happened); exit 0 is success, and stderr is then never shown; any other code is a non-blocking error shown to the user.
- **A model may decline to act on hook feedback.** In the T0.8 capture the model received the full message but did not follow an instruction inside it, because it came from tool output rather than the user. The failure message (§4.3) therefore states the project rule and the fix in the rule's own words and gives no other instructions.
- For PreToolUse, the adapter denies a tool call with exit 0 and stdout `{"hookSpecificOutput": {"hookEventName": "PreToolUse", "permissionDecision": "deny", "permissionDecisionReason": "<message>"}}`. The reason is shown to the model (confirmed).
- Text returned to the model is capped at 10,000 characters by Claude Code; Tenet's own cap is lower (§4.2).
- Hooks that match the same event run in parallel, so Tenet must not assume it runs after a formatter hook.
- Hooks also run in headless `claude -p` runs, where the workspace is treated as trusted.
- The transcript file may lag behind the conversation or be absent (the user can turn transcript writing off). Both are normal; see §7.1. Besides `user` and `assistant` lines it holds many other line types (`attachment`, `system`, `api-request`, `cost-state`, …); the parser skips every type it does not know (FR-3).
- On Windows the hook shell is Git Bash when installed, else PowerShell. Hook commands are a bare `tenet hook …` with no shell syntax, so they work in any shell.

**Cursor** (checked against Cursor's hooks documentation in T0.8. Cursor was not installed on the dev machine; by the owner's decision of 2026-11-25 the adapter is built from the documentation and confirmed with a live capture in T4.8, before release):

- Documented: config in `.cursor/hooks.json` (`{"version": 1, "hooks": {"<event>": [{"command": "…", "timeout": <seconds>}]}}`); every payload carries `conversation_id`, `generation_id`, `model`, `hook_event_name`, `workspace_roots`, `transcript_path`, so **the model name is in each payload**. `afterFileEdit` sends `file_path` (absolute) and `edits[{old_string, new_string}]`.
- Documented: `afterFileEdit` has **no output that reaches the model**. `postToolUse` can return `additional_context`, injected after the tool result. `stop` can return `followup_message`, submitted as the next user message, at most 5 times per script by default (`loop_limit`). Exit codes other than 2 fail open.
- Documented: Cursor "supports loading hooks from third-party tools like Claude Code"; the page with the details returned 404, so which `.claude/settings.json` hooks it runs is unconfirmed.

- Cursor also loads Claude Code hooks from `.claude/settings.json`, so one edit can reach Tenet twice. Check runs are idempotent (§7.8 step 6), so a second call records nothing new.
- Feedback after an edit is reported as unreliable. The `stop` hook's follow-up message is the dependable channel and is always used; after-edit feedback is used in addition when Phase 0 shows it works.
- If neither channel works, the Cursor adapter only records violations, and enforcement for Cursor is pre-commit plus AGENTS.md.

### 3.3 Budget

A hook must start in under 100 ms and finish in under 2 s (`checks.timeout_ms`). Tenet enforces this budget itself, in addition to the timeout in the hook entry. On timeout it stops its work and applies §4.

---

## 4. Exit codes, modes and failure behaviour

**General verbs:**

| Code | Meaning |
|---|---|
| 0 | Success; no block-mode violations |
| 1 | Block-mode violations found (`check`), a rule test failed, or the request could not be done (unknown id) |
| 2 | Usage or config error |
| 3 | Tenet internal failure |

### 4.1 Rule modes (FR-17)

| Mode | Recorded | Shown to the model in agent hooks | Shown at pre-commit and CI | Blocks the commit / fails CI | Listed in AGENTS.md |
|---|---|---|---|---|---|
| `off` | no | no | no | no | no |
| `shadow` | yes | no | no | no | no |
| `warn` | yes | yes | yes | no | yes |
| `block` | yes | yes | yes | yes | yes |

A newly approved rule starts in `rules.initial_mode` (default `warn`). A rule is promoted only by a developer (`tenet rule mode`). Tenet never promotes a rule by itself (R-SEC-7).

### 4.2 Outcomes per enforcement point

| Enforcement point | Warn or block violations found | Tenet internal failure or timeout |
|---|---|---|
| Claude Code PostToolUse | Exit 2, failure message on stderr (goes to the model) | Fail open: exit 1, one-line warning on stderr (non-blocking) |
| Cursor hook | Per adapter (documented; live capture in T4.8) | Fail open with a warning |
| git pre-commit | Message on stderr; exit 1 only if a block-mode violation is present | Fail open: exit 0, one-line warning on stderr |
| CI (`check --ci`) | Message; exit 1 only if a block-mode violation is present | Fail closed: exit 3 |

### 4.3 Failure message (FR-11)

```
tenet: 1 rule broken
[db-via-repository] src/routes/payments.ts:14
  Database access belongs in src/repositories/. Move this call into a repository
  function and call that from the route.
```

- One block per violation: `[rule-id] file:line`, then the rule's `message` indented. The message must say what to write instead, not only what is wrong.
- At most 10 violations are printed and the whole message stays under 8,000 characters; the rest are summarised as `… and N more (run tenet check)`.
- Rule text is placed inside this fixed template only. A rule's `message` is plain text of at most 500 characters (§5.3), so a rule file cannot inject long instructions into the model.
- At pre-commit and in `tenet check`, each block ends with `  False alarm? tenet wrong <violation-id> --reason mismatch|not-wanted`.
- That line must **not** appear in messages sent to a model. Only a developer marks a violation wrong.

---

## 5. Files Tenet owns

### 5.1 User config (outside the repo, never committed)

Path: `%APPDATA%\tenet\config.yml` on Windows; `$XDG_CONFIG_HOME/tenet/config.yml` or `~/.config/tenet/config.yml` elsewhere.

```yaml
version: 1
llm:
  provider: anthropic        # anthropic | openai | azure-openai | google | ollama | openai-compatible | none
  small_model: ""            # required unless provider is none
  strong_model: ""           # required unless provider is none
  base_url: ""               # required for openai-compatible; optional for ollama and gateways
  api_key_env: ""            # optional: name of the environment variable that holds the key
  call_budget: 50            # LLM calls per `tenet learn` run
```

- **All LLM settings live here and only here** (FR-19). A repository cannot choose the provider, the endpoint, the models or the key.
- API keys are read only from environment variables: the one named in `api_key_env`, else `ANTHROPIC_API_KEY`, `OPENAI_API_KEY`, `AZURE_OPENAI_API_KEY`, `GEMINI_API_KEY` by provider.
- `openai-compatible` works with any gateway that speaks the OpenAI chat API (LiteLLM, company gateways, and similar).
- Proxies and private certificate authorities: `HTTPS_PROXY`, `NO_PROXY` and `SSL_CERT_FILE` are honoured, as is the operating system's trust store.

### 5.2 Repo config `.tenet/config.yml` (committed)

```yaml
version: 1
learning:
  auto: true                 # start `tenet learn --detach` after Stop and post-commit
  cluster_threshold: 3       # independent corrections needed (§7.4)
  backtest_commits: 200
  max_generation_attempts: 3
  max_correction_lines: 40   # larger hunks are rewrites, not rule-sized corrections
rules:
  initial_mode: warn         # mode of a newly approved rule: shadow | warn | block
  health_window_days: 30
  health_min_sample: 10
  max_false_alarm_rate: 0.10
checks:
  timeout_ms: 2000
  changed_lines_only: true
hooks:
  claude_code: true
  cursor: true
  pre_commit: true
  post_commit: true
  bypass_guard: true         # deny agent commits that skip hooks (§7.16)
handoff:
  commit: false              # false = HANDOFF.md is git-ignored
redaction:
  extra_patterns: []         # extra regexes, added to the built-in set
```

- Unknown keys are a config error (exit 2), so typos are not silently ignored.
- **An `llm` section, an endpoint, a key or a command in the repo config is a config error** with a message that explains why (FR-19).
- Repo config can only choose among fixed, safe values. It never contains a path to execute or a URL to call.

### 5.3 Rule file `.tenet/rules/<id>.yml` (committed)

| Field | Required | Notes |
|---|---|---|
| `id` | yes | Slug; equals the file name |
| `summary` | yes | One sentence; shown in AGENTS.md |
| `rationale` | yes | Why the rule exists, in one or two sentences |
| `mode` | yes | `off`, `shadow`, `warn` or `block` |
| `learned_from` | yes | List of `{kind, commits}` or `{kind, session}` |
| `backtest` | yes | `past_catches`, `current_hits` |
| `approved_by`, `approved_at` | yes | Without both, the rule is not loaded (R-SEC-7) |
| `check.engine` | yes | `ast-grep` in v1 |
| `check.language` | yes | One of ast-grep's built-in language names |
| `check.files` | yes | Glob list, repo-relative |
| `check.rule` | yes | An ast-grep rule object; passed to ast-grep unchanged |
| `message` | yes | How to fix, plain text, at most 500 characters; shown to the model |

- See ARCHITECTURE.md §8 for a full example.
- **Rule files are data only** (FR-19). A file with an unknown key, a non-built-in language, or anything that names a file, library, command or URL is not loaded. Tenet builds its own temporary ast-grep input from `check.*`; it never loads a `sgconfig.yml`, custom language library or utility rule from the repository.
- A rule file that fails to load is reported by `tenet check` and `tenet doctor` as a config error and is not enforced.

### 5.4 Rule test file `.tenet/rules/tests/<id>.test.yml` (committed, FR-18)

```yaml
id: db-via-repository
valid:        # code the rule must NOT match
  - |
    import { orderRepository } from "../repositories/orders";
invalid:      # code the rule MUST match
  - |
    import { db } from "../db";
```

Written at approval from the cluster's corrections (redacted): each correction's `before` becomes an `invalid` case and its `after` a `valid` case. `tenet rule test` and `tenet check --ci` run all rule tests; a failing test is exit 1. A rule cannot be approved or saved after an edit while its tests fail.

### 5.5 `AGENTS.md` managed block

```
<!-- tenet:begin (generated; do not edit by hand) -->
## Project rules (enforced by Tenet)
- [db-via-repository] Route files must not call the database directly; use the repository layer.
- [no-console-log] ...

Messages that start with `tenet:` come from this project's own rule checker. They report the rules above; fix the code they point to.

Current progress for a new session: .tenet/HANDOFF.md
<!-- tenet:end -->
```

The `tenet:` sentence is there because a model treats hook feedback as tool output and may decline to act on it (T0.8 finding); the project's own instructions tell it these reports are the project's rules. Only text between the markers is ever changed. It lists rules in `warn` or `block` mode. It is rewritten only when a rule is approved, edited or changes mode, and only if the new text differs.

### 5.6 `.tenet/HANDOFF.md`

One section per active session, newest first:

```
# Handoff
## Session <id> — <tool> / <model> — updated <UTC time>
**Task:** <the user's latest request>
**Done:** <completed todo items>
**Next step:** <first open todo item>
**Half-done files:** <AI-edited files not yet committed>
**Rejected approaches:** <chat corrections found for this session>
**Warnings for <model>:** <top rules this model breaks, from its profile>
```

A field with no data is written as `—`. A session is dropped from the file 7 days after its last update. No LLM is used.

### 5.7 Other

- `.tenet/tenet.db` and `.tenet/logs/` are git-ignored. Schema: ARCHITECTURE.md §5.
- Database connection: `journal_mode=WAL`, `busy_timeout=5000`, `foreign_keys=ON`. Migrations are numbered SQL scripts embedded as resources, applied in order, tracked in `schema_version`.

---

## 6. Core abstractions (`Tenet.Core`)

All defined in Core; implemented elsewhere; wired only in `Tenet.Cli` (R-ARCH-3).

| Interface | Role | Pattern |
|---|---|---|
| `IClock` | Current UTC time | — |
| `IProcessRunner` | Run an external process with an argument list, timeout and cancellation | Decorated by `TimeoutProcessRunner` |
| `IGitClient` | log, diff, show, patch-id, staged diff, notes; returns domain types; adds the safe flags of §7.13 to every call | Adapter over `IProcessRunner` |
| `IUserConfig`, `IRepoConfig` | The two config files of §5.1 and §5.2, loaded and validated separately | — |
| `IRedactor` | `Redacted<T> Redact(T)` | — |
| `ITranscriptParser` | `Tool`; parse a stream from a byte offset into events | Strategy |
| `ISessionStore`, `IEventStore`, `IAiEditStore`, `ICommitStore`, `ICorrectionStore`, `IClusterStore`, `IRuleCandidateStore`, `IRuleIndex`, `IViolationStore`, `IRuleHealthStore`, `IHandoffStore` | One store per aggregate | Repository |
| `IRuleFileStore` | Load, validate and save rule files and rule test files | Repository |
| `ICheckEngine` | `Name`; validate a rule; run rules on files or on a text snippet and return hits | Strategy |
| `IHitFilter` | Keep or drop hits (changed lines; `tenet-ignore`) | Chain |
| `ICheckRunner` | Engine + filters + modes + recording of violations | Pipeline |
| `IRuleTester` | Run a rule's test file | — |
| `IRuleConflictChecker` | Find conflicts between a candidate and the approved rules | — |
| `IRuleHealthService` | Compute rule health and apply local demotion | — |
| `IHookAdapter` | `Tool`; payload → `HookRequest`; `HookResponse` → exit code and output | Adapter |
| `ICorrectionDetector` | Produce corrections from a session or a commit | Strategy |
| `INoiseFilter` | Drop a candidate silent correction (formatting-only, AI's own commit, …) | Chain |
| `IClusterer` | Assign a correction to a cluster | — |
| `IRuleGenerator` | Cluster → candidate check | — |
| `IBacktester` | Candidate → evidence | — |
| `IModelResolver` | Find the session's current model (§7.9) | Strategy |
| `IModelAttributor` | Decide which model a violation belongs to | Strategy |
| `IDiagnostic` | One `tenet doctor` check: name, result, fix hint | Strategy |
| `IHandoffWriter`, `IAgentsBlockWriter` | Render and write the two files | — |

Expected failures return `Result<T>` with an `ErrorCode` (R-PAT-9). All async members take a `CancellationToken`.

---

## 7. Behaviour

### 7.1 Capture (FR-1, FR-2, FR-3)

1. The hook adapter yields `session_id`, `transcript_path`, `cwd`.
2. Find the repo root from `cwd`. If it has no `.tenet/`, exit 0 and do nothing.
3. If the transcript file is missing, record that once in the log and continue with the rest of the hook (checks still run). If it is present but has no new complete lines yet, do nothing; the next hook call or `tenet sync` reads them.
4. Read the transcript from `sessions.read_offset` to the end. Only complete lines are consumed; a half-written last line waits for the next call.
5. The parser maps each line to zero or more events. Unknown fields are ignored; an unknown event kind or a malformed line is skipped with a warning (R-ERR-2).
6. Each event is redacted, then stored. Edit tool calls also produce an `ai_edits` row (file, model, before hash, after text).
7. `read_offset` is advanced in the same transaction as the inserts, so a line is never stored twice.

Capture never depends on old transcript files: the AI tool may delete them (Claude Code deletes after 30 days by default).

Commits: post-commit (and `sync`) records `sha`, `patch_id` (from `git patch-id --stable`), time, author, message, files. A `patch_id` already present is not recorded again.

### 7.2 Silent corrections (FR-4)

For each newly recorded commit, for each file in it that has AI edits made before the commit and not yet matched to an earlier commit:

1. Take the AI's **final** text for each edited region in the session (later edits replace earlier ones).
2. Diff that text against the committed text of the same region.
3. For each differing hunk, run the `INoiseFilter` chain; any filter may drop it:
   - `IdenticalFilter`: committed lines equal AI lines.
   - `FormattingOnlyFilter`: equal after removing all whitespace, unifying quote characters, and comparing import lines as a sorted set.
   - `AiAuthoredFilter`: the changed lines were themselves written by a later AI edit (then it is the AI's own change, or a chat correction).
   - `SizeFilter`: hunk larger than `learning.max_correction_lines`.
   - `DuplicatePatchFilter`: commit `patch_id` already processed.
4. What remains is stored as a correction: `source = silent_git`, `before` = AI text, `after` = committed text, plus model, file, session and commit.

Most human edits to AI code change what the code does, not how it is written. Expect most silent corrections to stay unclustered; that is normal.

### 7.3 Chat corrections (FR-5)

For each user message that follows an AI edit in the same session, the small model is asked whether the message rejects that edit and states a reusable rule (§9, call C1). A "yes" is stored as a correction with `source = chat`, the stated rule, `before` = the AI edit, and `after` = the AI's next edit to the same region if there is one.

### 7.4 Clustering (FR-6)

Each new correction gets a one-line rule statement (from C1 for chat, from call C2 for silent). The small model is shown that statement and the statements of open clusters for the same language, and answers with a cluster id or "new" (C2).

**Independence.** A cluster's size is the number of **independent** corrections in it: corrections count once per distinct commit (silent) or distinct session (chat). Three edits in one sitting count as one. When the independent size reaches `learning.cluster_threshold`, the cluster's status becomes `proposed` and rule generation starts.

### 7.5 Rule generation and validation (FR-7)

1. The strong model receives the cluster's correction diffs and returns a typed candidate: id, summary, rationale, language, files globs, ast-grep rule object, message (C3, C4).
2. **Validate**, in this order; all must pass (R-LLM-5):
   - the rule file loads against §5.3, including the data-only checks;
   - ast-grep accepts the rule;
   - the rule hits the `before` text of **every** correction in the cluster;
   - the rule hits the `after` text of **none** of them.
3. On failure, the failure reason is sent back and generation is retried, at most `learning.max_generation_attempts` times.
4. **"No rule" is a normal result.** Many conventions cannot be written as a pattern. After the last failed attempt the cluster is marked `closed` with the reason `not_expressible`, and nothing is proposed.

### 7.6 Backtest (FR-8)

For the last `learning.backtest_commits` commits that touch files matching the rule's globs:

- **Past catch:** a hit on a line that a commit added and a later commit changed or removed.
- **Current hit:** a hit in the code at HEAD.

Borderline current hits may be sent to the small model to label as likely real or likely false alarm (C5). The evidence (counts, commit links, file and line of every current hit) is stored in `backtest_json` and shown in `tenet review`.

### 7.7 Approval (FR-9, FR-18)

`tenet review` shows one candidate at a time: summary, rationale, the check, the corrections it came from, the backtest evidence, and any conflicts.

**Conflict check.** Before a candidate can be approved, `IRuleConflictChecker` runs every approved rule (mode not `off`) on the `after` text of the cluster's corrections. A hit means the code this candidate asks for breaks another rule. Conflicts are shown, and approval is refused until the developer edits the candidate or changes the other rule.

Choices:

- **approve**: writes the rule file with `mode` = `rules.initial_mode`, `approved_by` from `git config user.name` and today's date; writes the rule test file (§5.4) and runs it; rewrites the AGENTS.md block.
- **edit**: opens the YAML in `$EDITOR`, then validates again per §7.5 and re-runs the conflict check.
- **reject**: stores the status; the cluster is closed.

Nothing else creates a rule file.

### 7.8 Check run (FR-10, FR-11, FR-12)

1. Load approved rules whose mode is not `off` and whose `files` globs match the target files. Apply any local demotion (§7.12) to get each rule's effective mode.
2. Start ast-grep **once** with those rules and files; read its JSON output into hits.
3. `IHitFilter` chain:
   - `ChangedLinesFilter` (when `checks.changed_lines_only` and not `--all`): keep hits whose line is inside the edit's line range (hooks) or a changed hunk (`git diff`, pre-commit and CI).
   - `SuppressionFilter`: drop a hit when the line above it holds a comment `tenet-ignore: <rule-id> <reason>`; record it with status `suppressed` and the reason. **A suppression with no reason is not honoured**, and the message says so.
4. Remaining hits are stored as violations (status `open`) with the rule's effective mode.
5. Report per §4.1 and §4.3: shadow violations are recorded only; warn and block violations are rendered.
6. **Idempotency.** A violation is unique per rule, file, line, session and hash of the checked content. A second check of the same content (for example the same edit delivered by two hooks) stores nothing new and returns the same result.
7. A previously `open` violation for the same rule, file and session that no longer appears is set to `fixed`.
8. **Unused suppressions.** With `--all`, a `tenet-ignore` comment whose rule no longer matches the next line is reported as a warning `unused-suppression` (never blocking), so stale suppressions get removed.

### 7.9 Model resolution and attribution (FR-13)

Claude Code does not send the model with each edit. `IModelResolver` finds the session's current model in this order, and stores it on the session:

1. the latest `model-switch` hook for the session;
2. the `model` field of the `session-start` payload, when present (it was absent in the T0.8 capture, so steps 3 and 4 are needed in practice);
3. the model recorded on the most recent AI message in the ingested transcript: `message.model` on lines with `type: "assistant"` (confirmed in T0.8);
4. otherwise `unknown`.

A Cursor payload carries the model in every event (`model`), so the Cursor adapter takes it from the payload.

Attribution of a violation:

- Agent hook: the session's current model.
- Pre-commit and CI: the model of the recorded AI edit (or Git AI note) whose lines contain the hit; otherwise `unknown`.
- `model_profiles` is a view over violations with a known model; violations with status `wrong`, `not_wanted`, `suppressed` or `bypassed`, and shadow-mode violations, are not counted as breaks.

### 7.10 Handoff (FR-14)

Rewritten at the end of every `post-tool-use` hook from stored state only, using the field sources in ARCHITECTURE.md §3 and the template in §5.6. The file is written to a temp file and renamed, so a reader never sees half a file.

### 7.11 `tenet init` (FR-16)

- Git hooks: if `core.hooksPath`, husky, lefthook or the pre-commit framework is in use, add Tenet's call to that setup; otherwise write `.git/hooks/pre-commit` and `post-commit`. An existing hook script is kept and Tenet's call is appended. Every Tenet line carries a `# tenet` marker so a second run, `doctor` and `uninstall` find it. Hook scripts are written with LF line endings.
- Tool hooks: merged into the tool's existing hook config; existing entries are kept. Each entry is exactly `tenet hook <tool> <event>` with `timeout` set; nothing else is ever written as a command.
- The AI tool may ask the developer to trust or review the new hooks (Claude Code workspace trust, Codex hook review). `init` ends by telling the developer this, and that a company policy such as managed-hooks-only can prevent the hooks from running.
- `.gitignore` gains `.tenet/tenet.db*`, `.tenet/logs/` and (unless `handoff.commit`) `.tenet/HANDOFF.md`.
- If no user config exists, `init` creates one with `provider: none` and says how to set a provider.

### 7.12 Rule health and demotion (FR-17)

For each rule, over the last `rules.health_window_days`:

- **reported** = violations in warn or block mode;
- **false alarms** = those with status `wrong`, `not_wanted`, `suppressed` or `bypassed`;
- **false-alarm rate** = false alarms ÷ reported, defined only when reported ≥ `rules.health_min_sample`.

When a rule's rate is above `rules.max_false_alarm_rate`:

1. Tenet applies a **local demotion** of one step (`block` → `warn`, `warn` → `shadow`) on this developer's machine. It is stored in the local database, not in the rule file, so the working tree stays clean. It never goes below `shadow`.
2. The rule is listed at the top of `tenet review` with its numbers. The developer can write the demotion into the rule file (shared with the team), edit the rule, or clear the local demotion.
3. CI always uses the mode in the rule file.

Demotion is the only automatic mode change. Promotion is always a developer's action. The two false-alarm reasons are kept apart in every report: `mismatch` means the pattern is wrong; `not-wanted` means the rule is right but not wanted in that place.

### 7.13 Untrusted repositories (FR-19)

A repository can come from anyone. Tenet treats everything in it as data.

- **LLM settings** come only from the user config and environment (§5.1). Nothing in the repository can change the provider, endpoint, models or key source.
- **Git calls.** Every call goes through `IGitClient`, which always adds `-c core.fsmonitor=false -c core.pager=cat` and, on diff-producing commands, `--no-ext-diff --no-textconv`. Tenet never runs a git command that triggers hooks. These flags stop repository git config from executing code during Tenet's own calls.
- **Rule files** are data only (§5.3). Tenet never loads repository-supplied ast-grep project config, custom language libraries or utility rules. Tenet always runs ast-grep with `--config` pointing at a config file Tenet writes itself (no rule, utility or language directories), because ast-grep otherwise reads `sgconfig.yml` from the working directory (spike T0.7).
- **Rule messages** reach the model, so they are plain text, at most 500 characters, and always inside the fixed template of §4.3.
- **Hook commands.** Tenet writes only the fixed strings `tenet hook <tool> <event>`. `doctor` reports any entry carrying the Tenet marker that differs.
- **LLM calls** offer the model no tools and accept only the typed output of §9. Repository and transcript text is placed in delimited data sections (R-SEC-8).
- **No network** is used by `check`, hooks, `doctor`, `review` or any verb other than `learn`. There is no telemetry and no update check.

### 7.14 `tenet doctor` (FR-20)

Runs every `IDiagnostic` and prints `ok`, `warn` or `fail` with a one-line fix hint. Exit 0 when nothing fails, 1 otherwise. v1 checks:

- git found and version ≥ 2.40; inside a repository; `.tenet/` present;
- bundled ast-grep found, runs, and matches `tools/ast-grep/VERSION`;
- user config and repo config load; no forbidden key in repo config;
- LLM: provider set, key variable present (never printed), or learning reported as off;
- each expected hook entry present, unmodified, with a timeout; warn when both Cursor and Claude Code hooks would fire for the same edit;
- git hooks present in the hook manager actually in use;
- database opens, schema is current, WAL mode on;
- every rule file loads and every rule test passes;
- rules with a local demotion or poor health.

### 7.15 `tenet uninstall` (FR-20)

Removes every line and entry carrying the Tenet marker from tool hook configs and git hooks, and the managed block from AGENTS.md. It leaves `.tenet/rules/`, the repo config and the user config in place and says so. `--purge` also deletes `.tenet/tenet.db` and `.tenet/logs/`. Running `init` afterwards restores a working setup.

### 7.16 Bypass guard (FR-21)

AI agents sometimes skip local hooks. When `hooks.bypass_guard` is on:

- The `pre-tool-use` hook inspects shell commands. A `git commit` with `--no-verify` or `-n`, or a `git push` with `--no-verify`, is denied with the message: `tenet: do not skip hooks. Fix the reported violations, or ask the developer.`
- A developer who must commit past a block-mode violation sets `TENET_BYPASS="<reason>"` for that command. The pre-commit hook then lets the commit through and records the affected violations as `bypassed` with the reason. An empty reason is not accepted.
- Bypasses count as false alarms in rule health (§7.12), because a rule that people keep bypassing is not working.
- CI is the backstop: it ignores `TENET_BYPASS`.

---

## 8. Redaction (FR-15)

`Redactor` replaces each match with `[REDACTED:<kind>]`. Built-in kinds: provider API keys (Anthropic, OpenAI, Google, AWS, GitHub, Slack, Stripe), bearer tokens and JWTs, private key blocks, connection strings with a password, `password|secret|token|api_key = <value>` assignments, and every value in `.env`-style files. `redaction.extra_patterns` adds more. Redaction runs before storage, before logging and before any LLM request (R-SEC-1), and before rule test cases are written. Each built-in kind has a test with a positive and a negative sample.

---

## 9. LLM calls

Only in `Tenet.Agent` (R-LLM-1). Each call has one prompt file and one typed, validated output record. **No call offers the model tools or functions**; the only accepted reply is the typed record.

| Id | Call | Tier | Input (all redacted) | Output record |
|---|---|---|---|---|
| C1 | Is this message a correction? | small | The user message; the AI edit it follows | `IsCorrection`, `RuleStatement?`, `Confidence` |
| C2 | State and cluster a correction | small | The correction diff; open clusters' statements | `RuleStatement`, `ClusterId?` (null = new) |
| C3 | Infer the rule | strong | The cluster's correction diffs | `Id`, `Summary`, `Rationale`, `Language`, `FilesGlobs`, `Message` |
| C4 | Write the ast-grep rule | strong | C3's output; the diffs; on retry, the validation failure | `RuleObject` (YAML text) |
| C5 | Judge a borderline backtest hit | small | The rule summary; the matched snippet (±5 lines) | `LikelyReal`, `Reason` |

Transcript, commit and code text is always placed in a delimited data section of the prompt, never as instructions (R-SEC-8). Each call has a timeout and counts against `llm.call_budget`. With `llm.provider: none`, `tenet learn` reports that learning is off and exits 0.

### 9.1 Keeping cost low

Approved by the owner on 2026-11-25 (the minimum set of `docs/proposals/llm-cost-pipeline.md`). Every item runs before or around a call; none changes what a call returns.

1. **C1 pre-filter.** Plain code drops a user message before C1 when it cannot be a correction: it does not follow an AI edit in the same session; it is a slash command or tool output; it is only an approval or a go-ahead (`ok`, `thanks`, `yes`, `continue`, `go on` and similar, compared case-insensitively after trimming punctuation); or it is longer than 4,000 characters (pasted content). In doubt, the message is kept: the filter must never drop a real correction from the FR-5 fixtures.
2. **Result cache.** Before any call, Tenet looks up `llm_results` by call id, prompt file version, model and SHA-256 of the redacted input. A hit returns the stored, already validated output and makes no request. Only validated outputs are stored.
3. **Usage record.** Every call, and every cache hit, adds an `llm_usage` row with the token counts the provider reports (input, cache read, cache write, output), latency and outcome. `tenet learn` ends with one line: calls made, calls answered from the cache, and tokens by kind (input, cache read, cache write, output).
4. **Stable prefix first.** Each prompt file puts the fixed instructions and output schema first, then the slowly changing part (open-cluster statements for C2), then the per-item data in its delimited section. With Anthropic the fixed part carries a cache breakpoint; OpenAI-compatible providers cache prefixes on their own.
5. **Effort escalation.** Where the provider supports effort, small-model calls (C1, C2, C5) run at `low`. The first C4 attempt runs at a lower effort than retries: a retry after a validation failure (§7.5) raises it one step.

---

## 10. Acceptance

A requirement is met when its tests (named `FRnn_…`, R-TEST-2) pass and its row here holds:

| FR | Accepted when |
|---|---|
| FR-1, FR-2 | A fixture Claude Code transcript fed through the hook in three chunks yields the same events and AI edits as one full read; no duplicates; a missing or lagging transcript causes no error |
| FR-3 | A transcript with unknown fields, an unknown event kind and one corrupt line is ingested with warnings and exit 0 |
| FR-4 | Fixture repos prove each noise filter: formatting-only, identical, AI-authored, oversized and amended commits yield no correction; a real human change yields exactly one |
| FR-5, FR-6 | With a scripted fake LLM, three matching corrections from three commits or sessions form one cluster and trigger one proposal; three from one commit or session do not; two do not |
| FR-7 | A candidate that fails any validation step is never shown in `review`; retries stop at the configured limit and the cluster closes as `not_expressible` |
| FR-8 | On a fixture repo with known history, past catches and current hits equal the expected counts |
| FR-9 | No rule file exists before approval; after approval it loads in the initial mode and the AGENTS.md block lists it; a candidate whose `after` code breaks an approved rule cannot be approved |
| FR-10 | A pre-existing hit on an untouched line is not reported by the hook; `--all` reports it; the same content checked twice stores one violation; the 2 s target holds on the benchmark fixture on Windows, macOS and Linux |
| FR-11 | Failure output matches the snapshot, stays under the size cap with 50 violations, and the model-facing message has no `tenet wrong` line |
| FR-12 | `tenet wrong` with each reason, and `tenet-ignore` with a reason, each change the next check as specified; a suppression without a reason is not honoured; `--all` reports an unused suppression |
| FR-13 | The model is taken from model-switch, then session-start, then transcript, then `unknown`; unmatched pre-commit violations are `unknown` and absent from profiles |
| FR-14 | After each tool call the handoff matches the snapshot; two parallel sessions give two sections; no LLM call is made |
| FR-15 | Every built-in secret kind is redacted in the database, logs, rule test files and LLM requests of an end-to-end test |
| FR-16 | `init` on a repo with husky, lefthook, the pre-commit framework, `core.hooksPath`, and an existing pre-commit script keeps what was there; every hook entry has a timeout; running it twice changes nothing |
| FR-17 | Each mode behaves as the table in §4.1 at each enforcement point; a rule above the false-alarm limit with enough samples is demoted one step locally and listed in `review`; below the minimum sample nothing happens; no code path promotes a rule |
| FR-18 | Approval writes a test file from the corrections; `tenet rule test` fails when the rule is edited to stop matching an `invalid` case; a rule cannot be saved with failing tests |
| FR-19 | A repo config with an `llm` section is rejected; a fixture repo whose git config sets `core.fsmonitor`, an external diff and a textconv to a marker script runs none of them during any Tenet verb; a rule file with a custom language or an unknown key is not loaded; no LLM request offers tools; `check` and hooks open no network connection |
| FR-20 | `doctor` reports each broken fixture (missing ast-grep, edited hook entry, failing rule test, forbidden config key) with a fix hint; `uninstall` restores hook configs and git hooks byte-for-byte to their pre-`init` state |
| FR-21 | The pre-tool-use hook denies `git commit --no-verify`, `git commit -n` and `git push --no-verify` and allows a normal commit; `TENET_BYPASS` with a reason records `bypassed`; without a reason it is refused; CI ignores it |
