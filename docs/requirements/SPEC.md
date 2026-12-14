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
| Hit | One place where a rule matches code: rule id, repo-relative file (forward slashes) and a **1-based** line (ast-grep's 0-based lines are converted in its adapter) |
| Violation | A hit that was recorded at an enforcement point |
| Rule health | A rule's false-alarm rate over a recent window (§7.12) |
| Handoff | The current progress note for the next model |

---

## 2. Command-line interface

One executable, `tenet`. Every verb is one Command + one Handler (R-PAT-5). In v1 the native SQLite library ships beside the executable (`e_sqlite3.dll` on Windows, `libe_sqlite3.so` on Linux, `libe_sqlite3.dylib` on macOS; TECH_STACK.md, owner decision SF-a) and must be installed with it. If it is missing or cannot be loaded, the first database open fails with a message naming the library: a hook fails open with it (§4.2), `tenet doctor` reports it as a failed database check with a fix hint and still prints every other check (§7.14, exit 1), and every other verb exits 3 with it.

| Verb | Arguments | What it does | FR |
|---|---|---|---|
| `tenet init` | `[--no-hooks]` | Creates `.tenet/`, the repo `config.yml`, `.gitignore` entries, the AGENTS.md block, CLAUDE.md include line, Claude Code hook config (the PreToolUse entry from T4.7, Cursor's hook config from T4.8; DECISIONS T1.15-b), git pre-commit and post-commit hooks, and `.tenet/installed.yml`. Safe to run twice (no duplicates). From T3.14 it ends by offering `tenet sync --history` and printing the `tenet learn` command (§7.18) | FR-16 |
| `tenet doctor` | `[--format text\|json]` | Checks the installation and prints one line per check with a fix hint (§7.14) | FR-20 |
| `tenet uninstall` | `[--purge]` | Removes everything `init` added to hook configs and git hooks; `--purge` also deletes `.tenet/tenet.db` and logs. Rule files are never deleted (§7.15) | FR-20 |
| `tenet sync` | `[--history]` | Reads all unread transcript lines and unrecorded commits for this repo. `--history` also reads the existing Claude Code transcripts of this repository and the commits of the last `learning.history_days` days (§7.18) | FR-1, FR-23 |
| `tenet learn` | `[--detach] [--rule "<statement>" [--bad <file>] [--good <file>]]` | Runs the agent: find corrections → cluster → generate → validate → backtest → store candidates. `--rule` turns a rule stated in words into a candidate (§7.17). The only verb that calls an LLM | FR-4…FR-8, FR-22 |
| `tenet review` | — | Interactive: for each candidate show summary, check, evidence, conflicts; approve / edit / reject (§7.7). Also lists rules with poor health and offers to demote them (from T4.10, §7.12) | FR-9, FR-17 |
| `tenet backtest` | `<candidate-id \| rule-id>` | Re-runs the backtest and prints catches and hits with commit links (§7.6). An approved rule's backtest is only printed; the rule file is not rewritten. `<candidate-id>` (an argument made only of digits; a rule id never is, §5.3) re-runs a proposed candidate's backtest and stores it in `backtest_json`, unlabelled (DECISIONS P3-6, P3-6b) | FR-8 |
| `tenet check` | `[--changed \| --staged \| --all] [--files <path>…] [--format text\|json\|github] [--ci]` | Runs approved rules. Default `--changed` (working tree vs HEAD). `--all` also reports unused suppressions | FR-10 |
| `tenet wrong` | `<violation-id> --reason mismatch\|not-wanted` | Marks a violation as a false alarm: the pattern matched wrongly, or the rule is not wanted here | FR-12 |
| `tenet rule mode` | `<rule-id> <off\|shadow\|warn\|block>` | Sets the rule's mode in its file and rewrites the AGENTS.md block | FR-17 |
| `tenet rule test` | `[<rule-id>]` | Runs the rule's test file (all rules when no id); output and exit codes in §5.4 | FR-18 |
| `tenet profiles` | `[--model <name>] [--scorecard] [--format text\|json]` | Shows breaks and fixes per model per rule; `--scorecard` ranks models by breaks per 100 AI edits (§7.21) | FR-13, FR-26 |
| `tenet handoff` | — | Prints the current handoff | FR-14 |
| `tenet fix` | `[--files <path>…] [--rule <id>] [--dry-run]` | Applies the fixes of `warn` and `block` rules to the working tree, on the developer's command only (§7.19) | FR-24 |
| `tenet rule export` | `<rule-id>… --out <file>` | Writes approved rules and their tests to a rule pack (§5.8, §7.20) | FR-25 |
| `tenet rule import` | `<file>` | Reads a rule pack; each rule becomes a candidate that needs approval (§7.20) | FR-25 |
| `tenet hook` | `<tool> <event>` | Entry point for hooks; reads the payload on stdin. See §3 | FR-1, FR-10, FR-11, FR-21, FR-27 |

Output formats: `text` is for people; `json` is a stable, source-generated schema; `github` prints GitHub Actions workflow commands (`::error file=…,line=…::…` for block-mode violations, `::warning` for warn-mode) so violations appear as annotations on the pull request.

---

## 3. Hooks

### 3.1 Hook commands

| Command | Called by | Does |
|---|---|---|
| `tenet hook claude-code session-start` | Claude Code SessionStart | Registers the session and its model when the payload has one; reads its transcript; records no commits (§7.1) |
| `tenet hook claude-code model-switch` | Claude Code PostModelSwitch (confirmed with a live interactive `/model` switch, 2026-11-26: it fires after PreModelSwitch; payload `from_model`, `to_model` (the full model id), `requested_model`, `source`; sample in `docs/spikes/payloads/claude-code/`) | Updates the session's current model |
| `tenet hook claude-code pre-tool-use` | Claude Code PreToolUse, matcher `Bash\|Edit\|Write` | For `Bash`: bypass guard (§7.16), denies a `git commit` or `git push` that skips hooks. For an edit: pre-edit warnings (§7.22), a note on the rules for that file through `additionalContext`; never returns a permission decision for an edit |
| `tenet hook claude-code post-tool-use` | Claude Code PostToolUse, matcher `Edit\|Write` | Ingests new transcript lines; runs checks on the edited file, changed lines only; updates the handoff |
| `tenet hook claude-code stop` | Claude Code Stop | Ingests the rest; closes the session; starts `tenet learn` detached (as `--detach` does) if `learning.auto` is on and the capture succeeded; the hook does not read the user config; a start that fails or throws, or a hook already out of time (nothing is started then), is only logged (DECISIONS P2-32) |
| `tenet hook cursor after-edit` | Cursor `afterFileEdit` (documented; live capture in T4.8) | Runs checks on the edited file |
| `tenet hook cursor stop` | Cursor `stop` hook (documented; live capture in T4.8) | Returns violations still open in this conversation as a follow-up message |
| `tenet hook git pre-commit` | git pre-commit | `check --staged` |
| `tenet hook git post-commit` | git post-commit | Records the commit; starts `tenet learn` detached (as `--detach` does) if `learning.auto` is on and the commit was recorded; a start that fails or throws, or a hook already out of time (nothing is started then), is only logged (DECISIONS P2-32) |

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
- `isMeta: true` user lines (slash-command expansions, injected notes) are not user messages and are skipped. Sub-agent (`isSidechain: true`) user lines are the parent agent's prompt, not the human's, so they are not user messages; edits made in sub-agent lines are AI edits (parser, T1.7). An `Edit` with `replace_all: true` gives one AI edit. `NotebookEdit` calls are recorded as tool calls, not AI edits (notebooks are not checked in v1). `MultiEdit` is not handled: it is not in the current Claude Code hooks reference (T1.7 research).
- On Windows the hook shell is Git Bash when installed, else PowerShell. Hook commands are a bare `tenet hook …` with no shell syntax, so they work in any shell.

**Cursor** (checked against Cursor's hooks documentation in T0.8. Cursor was not installed on the dev machine; by the owner's decision of 2026-11-25 the adapter is built from the documentation and confirmed with a live capture in T4.8, before release):

- Documented: config in `.cursor/hooks.json` (`{"version": 1, "hooks": {"<event>": [{"command": "…", "timeout": <seconds>}]}}`); every payload carries `conversation_id`, `generation_id`, `model`, `hook_event_name`, `workspace_roots`, `transcript_path`, so **the model name is in each payload**. `afterFileEdit` sends `file_path` (absolute) and `edits[{old_string, new_string}]`.
- Documented: `afterFileEdit` has **no output that reaches the model**. `postToolUse` can return `additional_context`, injected after the tool result. `stop` can return `followup_message`, submitted as the next user message, at most 5 times per script by default (`loop_limit`). Exit codes other than 2 fail open.
- Documented: Cursor "supports loading hooks from third-party tools like Claude Code"; the page with the details returned 404, so which `.claude/settings.json` hooks it runs is unconfirmed.

- Cursor also loads Claude Code hooks from `.claude/settings.json`, so one edit can reach Tenet twice. Check runs are idempotent (§7.8 step 6), so a second call records nothing new.
- Feedback after an edit is reported as unreliable. The `stop` hook's follow-up message is the dependable channel and is always used; after-edit feedback is used in addition when Phase 0 shows it works.
- If neither channel works, the Cursor adapter only records violations, and enforcement for Cursor is pre-commit plus AGENTS.md.

### 3.3 Budget

A hook must start in under 100 ms and finish in under 2 s (`checks.timeout_ms`). Tenet enforces this budget itself, in addition to the timeout in the hook entry. The clock starts at the first statement of the program, and Tenet stops its work about 200 ms before the budget ends, so it writes its output and exits under 2 s on its own and is not killed by the AI tool's timeout. On timeout it stops its work and applies §4. A hook payload read from stdin is capped at 64 MiB; a larger one is treated as invalid and the hook fails open (owner decisions 2026-11-25, T1.11).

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
| Claude Code, every other event (SessionStart, model switch, Stop) | No violations are reported to the model from these events | Fail open: exit 1, one-line warning on stderr (exit 1 never blocks in Claude Code) |
| Cursor hook | Per adapter (documented; live capture in T4.8) | Fail open with a warning |
| git pre-commit | Message on stderr; exit 1 only if a block-mode violation is present | Fail open: exit 0, one-line warning on stderr |
| CI (`check --ci`) | Message; exit 1 only if a block-mode violation is present | Fail closed: exit 3 |

- The event is taken from the command word that `tenet init` writes (`tenet hook <tool> <event>`), not from the payload. An unknown `<tool>` word, an empty call or `--help` exits 0 with a clear one-line message, never the usage exit 2, because exit 2 would block or deny in an AI tool (for example when a newer `init` configured a tool this binary does not know). A known tool with an unknown or missing event uses that tool's fail-open.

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
- **Rendering** (owner decisions 2026-12-12, DECISIONS T4.4-a). `IFailureMessageRenderer` (§6) renders the message for one of two audiences: `Model` (agent hooks) or `Developer` (pre-commit and `tenet check`); only `Developer` adds the `False alarm?` line, with the numeric violation id. It renders exactly the violations it is given; leaving out `shadow` and `off` violations is the check runner's job (§7.8 step 5).
  - *Header:* `tenet: 1 rule broken`, else `tenet: <N> rules broken`, where N counts every violation given, printed or not.
  - *Order:* by file (ordinal), then line, then rule id (ordinal), as in §7.8 step 2; block-mode violations are not moved forward.
  - *Block:* `[<rule-id>] <file>:<line>`, then each non-empty line of the message indented by two spaces (an empty line stays empty, so no line ends in a space); trailing line feeds of the message are dropped first (DECISIONS T4.4-b). Line feeds only; the message ends with one line feed. No violations give an empty message.
  - *Cap:* characters are UTF-16 code units, counted over the whole output (header, blocks, summary line and line feeds), which stays strictly under 8,000. Whole blocks are taken in order, at most 10; the first block that would break the cap, with room kept for the summary line, ends the list, and it and every later violation are counted in `… and <N> more (run tenet check)` (U+2026). A block is never cut and a later, shorter block is never pulled forward; when even the first block does not fit, the message is the header and the summary line. The summary text is the same for both audiences.
  - *Repository text:* the file path is escaped as `doctor` escapes text (§7.14: `\xHH`, `\u{XXXX}`) in both variants, so a file name cannot forge a block. The file and the rule's `message` reach the renderer only as `Redacted<string>` (R-SEC-1). Rule ids and messages are not escaped: §5.3 allows no control character in them other than line feeds and tabs.
- When the rule has a fix (§7.19), the block shows the concrete replacement for that hit (ast-grep's `replacement`, never the template with its `$` variables) under the message as `  Fix: <code>`, at most 5 lines and 300 characters, in both the model-facing and the developer-facing message. R-SEC-12 counts it in the rule's text budget.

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
  base_url: ""               # required for openai-compatible and azure-openai; optional for ollama and gateways
  api_key_env: ""            # name of the environment variable that holds the key; required for openai-compatible
  call_budget: 50            # LLM calls per `tenet learn` run
```

- **All LLM settings live here and only here** (FR-19). A repository cannot choose the provider, the endpoint, the models or the key.
- API keys are read only from environment variables: the one named in `api_key_env`, else `ANTHROPIC_API_KEY`, `OPENAI_API_KEY`, `AZURE_OPENAI_API_KEY`, `GEMINI_API_KEY` by provider. `openai-compatible` has no default variable: it requires `api_key_env`, and a user config without it is a config error (owner decision 2026-12-10, DECISIONS P2-27). `ollama` needs no key unless `api_key_env` names one.
- Default endpoints, used when `base_url` is empty (DECISIONS P2-27): `anthropic` `https://api.anthropic.com` (Messages API, `/v1/messages`), `openai` `https://api.openai.com/v1`, `google` `https://generativelanguage.googleapis.com/v1beta/openai/`, `ollama` `http://localhost:11434/v1`. `azure-openai` and `openai-compatible` have none (`base_url` is required).
- `openai-compatible` works with any gateway that speaks the OpenAI chat API (LiteLLM, company gateways, and similar).
- `azure-openai` (owner decision 2026-12-10, DECISIONS P2-11): `base_url` is required; `small_model` and `strong_model` are deployment names; Tenet uses Azure's v1 endpoint, so there is no API-version key.
- Proxies and private certificate authorities: `HTTPS_PROXY`, `NO_PROXY` and `SSL_CERT_FILE` are honoured, as is the operating system's trust store. The lower-case names `https_proxy`, `no_proxy` and `ssl_cert_file` are also read, after the upper-case names. Only the proxy from these environment variables is used, never the operating system's proxy settings (DECISIONS P2-27). The `SSL_CERT_FILE` bundle is read with a limit of 1 MiB (owner decision 2026-12-10, DECISIONS P2-25).
- The size, nesting and value limits of §5.2 apply to this file too; it may be a symbolic link.

### 5.2 Repo config `.tenet/config.yml` (committed)

```yaml
version: 1
learning:
  auto: true                 # start `tenet learn --detach` after Stop and post-commit
  cluster_threshold: 3       # independent corrections needed (§7.4)
  backtest_commits: 200
  max_generation_attempts: 3
  max_correction_lines: 40   # larger hunks are rewrites, not rule-sized corrections
  history_days: 30           # commits read by `tenet sync --history` (§7.18)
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
  pre_edit_warnings: true    # tell the model the rules for a file before it edits it (§7.22)
handoff:
  commit: false              # false = HANDOFF.md is git-ignored
redaction:
  extra_patterns: []         # extra regexes, added to the built-in set
```

- Unknown keys are a config error (exit 2), so typos are not silently ignored.
- **An `llm` section, an endpoint, a key or a command in the repo config is a config error** with a message that explains why (FR-19).
- Repo config can only choose among fixed, safe values. It never contains a path to execute or a URL to call.
- **Limits for every config file** (user and repo; FR-19): at most 64 KiB, read with a bound that never trusts the reported file length; a file that reports a length of 0 is not opened and reads as empty, so a FIFO or device is never waited for (owner decision 2026-12-08, T1.19; for a user config that is a link, the length is the one of the file it points to, not the link's own, which is 0 on Windows); a stream that cannot seek is refused; at most 32 nesting levels; exactly one YAML document whose root is a mapping. A value is never echoed in an error message.
- **Repo config only:** a `.tenet/config.yml` or `.tenet` folder that is a symbolic link, junction or other reparse point is refused. The user config may be a link (dotfile managers).
- **Value ranges** (inclusive): `learning.cluster_threshold` 2–100; `learning.backtest_commits` 1–10,000; `learning.max_generation_attempts` 1–10; `learning.max_correction_lines` 1–1,000; `learning.history_days` 1–365; `rules.health_window_days` 1–365; `rules.health_min_sample` 1–10,000; `rules.max_false_alarm_rate` a finite number 0–1; `checks.timeout_ms` 100–2,000 (it is the hook budget of §3.3); `rules.initial_mode` exactly `shadow`, `warn` or `block`. In the user config, `llm.call_budget` 1–1,000, and `llm.base_url` must be an absolute `http(s)` URL without a user name or password.
- **`redaction.extra_patterns`:** at most 100 patterns of at most 1,000 characters; each must compile with the linear-time engine (no back-references or lookarounds), must not match the empty string or produce a zero-width match on the fixed sample texts kept with the check (`ExtraPatternCheck`), and the repetition counts in a pattern may add up to at most 1,000.

### 5.3 Rule file `.tenet/rules/<id>.yml` (committed)

| Field | Required | Notes |
|---|---|---|
| `id` | yes | Slug; equals the file name |
| `summary` | yes | One sentence, at most 200 characters; shown in AGENTS.md and in pre-edit warnings (§7.22) |
| `rationale` | yes | Why the rule exists, in one or two sentences, at most 1,000 characters |
| `mode` | yes | `off`, `shadow`, `warn` or `block` |
| `learned_from` | yes | List of `{kind, commits}` or `{kind, session}` (kinds `silent_git`, `chat`), `{kind: words, by}` (§7.17) or `{kind: imported, pack, source_rule}` (§7.20) |
| `backtest` | yes | `past_catches`, `current_hits` |
| `approved_by`, `approved_at` | yes | Without both, the rule is not loaded (R-SEC-7) |
| `check.engine` | yes | `ast-grep` in v1 |
| `check.language` | yes | One of ast-grep's built-in language names |
| `check.files` | yes | Glob list, repo-relative |
| `check.rule` | yes | An ast-grep rule object; passed to ast-grep unchanged |
| `check.fix` | no | An ast-grep `fix` template, plain text, at most 2,000 characters; validated before approval (§7.19) |
| `message` | yes | How to fix, plain text, at most 500 characters; shown to the model |

- See ARCHITECTURE.md §8 for a full example.
- **Rule files are data only** (FR-19). A file with an unknown key, a non-built-in language, or anything that names a file, library, command or URL is not loaded. Tenet builds its own temporary ast-grep input from `check.*`; it never loads a `sgconfig.yml`, custom language library or utility rule from the repository.
- A rule file that fails to load is reported by `tenet check` and `tenet doctor` as a config error and is not enforced.
- **Limits and formats** (owner decision 2026-12-11, DECISIONS P3-1). A value is never echoed in an error; a file name that is not `<slug>.yml` is not echoed either.
  - *Folder and file:* only `.tenet/rules/*.yml` (top level; other names are ignored, `tests/` is §5.4, but a name ending in `.yml` in another letter case, such as `a.YML`, is reported as not loaded). At most 500 rule files, and the folder is listed only up to 5,000 entries of any kind: more of either is a config error for the whole folder and no rule loads. A `.tenet` or `.tenet/rules` that is a symbolic link, junction or other reparse point loads no rule; a rule file that is one is not loaded. Each file is read with a limit of 64 KiB, enforced while reading; a file that reports a length of 0 is not opened; text must be UTF-8 (a leading byte order mark is dropped); at most 32 nesting levels; exactly one YAML document whose root is a mapping; no anchor, alias or explicit tag anywhere.
  - *`id`:* `^[a-z0-9]+(-[a-z0-9]+)*$`, at most 64 characters, not made only of digits (`^[0-9]+$`, such as `2024`, because `tenet backtest` reads an argument of only digits as a candidate id, §2; `2024-2` and `v2` are ids; owner decision 2026-12-12, DECISIONS G3-b), not a Windows device name (`con`, `prn`, `aux`, `nul`, `com1`–`com9`, `lpt1`–`lpt9`), and equal to the file name without `.yml`.
  - *Text:* no text field is empty. `summary` (≤ 200) and `approved_by` (≤ 200) are one line: no control character, no U+2028 or U+2029. `rationale` (≤ 1,000), `message` (≤ 500) and `check.fix` (≤ 2,000) may hold line feeds and tabs but no other control character. Lengths count UTF-16 code units. Every text field (also `by`) refuses Unicode format characters (bidi overrides, zero-width characters), lone surrogates and private-use characters, and must be a string: a plain `null`, `true` or number is refused, so text that reads as one is quoted (DECISIONS P3-1 p).
  - *`learned_from`:* 1–100 entries, each exactly one of `{kind: silent_git, commits}` (1–100 commit ids of 7–64 lowercase hex digits), `{kind: chat, session}` (a session id as §6), `{kind: words, by}` (one line, ≤ 200) or `{kind: imported, pack, source_rule}` (both slugs as `id`).
  - *Other values:* `backtest` holds exactly `past_catches` and `current_hits`, integers 0–1,000,000; `approved_at` is a plain date `yyyy-MM-dd`; `check.engine` is exactly `ast-grep`; `check.language` is one of the canonical lowercase names of the pinned ast-grep's built-in languages (aliases such as `ts` are refused); `check.files` holds 1–50 globs, each 1–256 characters with no control character, no `\`, no leading `/`, no drive letter and no `..` segment. `check.fix` is accepted as plain text; its validation before approval is §7.19 step 2, and rule tests check it (§5.4).
  - *`check.rule`:* a mapping that uses only the keys of the pinned ast-grep's rule object (0.51.3): `pattern` (a string, or a mapping of `context`, `selector`, `strictness`), `kind`, `regex`, `nthChild` (a number, a string, or a mapping of `position`, `reverse`, `ofRule`), `range` (`start` and `end`, each `line` and `column`), `inside`, `has`, `precedes`, `follows` (each a rule object that may also hold `stopBy` and `field`), `all`, `any` (lists of rule objects) and `not`. `matches` is refused: utility rules are never loaded. Plain scalars keep their YAML types (integer, float, boolean, null) and quoted scalars are strings, so the rule reaches the engine as a JSON tree (`RuleCheck`, §6) and is written back with the same types. A number JSON cannot hold (`.inf`, `.nan`, an integer outside 64 bits) is refused, and so is a mapping key that is not a scalar.
  - *Saving* writes the fields in the order of the table above (§5.7 whole-file write), reads the text back, and refuses a rule that would not load again or would load as anything other than the rule given (every field, and the rule object as a JSON tree). A failed save names the rule file and a reason, never a local path or a system message.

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

Written at approval from the candidate examples (§7.5, redacted): each invalid example becomes an `invalid` case and each valid example a `valid` case. For a learned rule these are each correction's `before` and `after`. `tenet rule test` and `tenet check --ci` run all rule tests; a failing test is exit 1. A rule cannot be approved or saved after an edit while its tests fail.

- **Format and limits** (owner decision 2026-12-11, DECISIONS P3-3 a). Exactly the keys `id`, `valid` and `invalid`, all required; unknown keys are refused. `id` is a slug as in §5.3 and equals the file name without `.test.yml`. Like a rule file: one YAML document whose root is a mapping, no anchor, alias or explicit tag, at most 32 nesting levels, UTF-8 with a leading byte order mark dropped, and a value is never echoed in an error. The file is read with a limit of 256 KiB, enforced while reading. `valid` holds 0–100 cases and `invalid` 1–100; each case is a non-empty YAML string (a plain `null`, `true` or number is refused) of at most 64 KiB of UTF-8, which may hold line feeds, carriage returns and tabs but no other control character. `.tenet/rules/tests` is listed only up to 5,000 entries and holds at most 500 test files: more, or a linked `.tenet`, `.tenet/rules` or `.tenet/rules/tests`, loads no test file; a test file that is a link is not loaded; a name ending in `.yml` that is not `<slug>.test.yml` is reported, without its name. Cases are redacted (§8) before they are written; saving writes a whole file (§5.7) and reads it back like a rule file.
- **Running** (DECISIONS P3-3 b, c). Every loaded rule is tested, also in mode `off`. The engine first validates the rule (a rule it rejects fails its test); then each case runs on its own as a snippet on standard input (`RunOnSnippetAsync`, no temporary file). A rule passes when every `invalid` case has at least one hit of this rule and no `valid` case has one. A loaded rule with no test file fails, a test file with no loaded rule fails, and a rule file or test file that does not load is reported while the other rules are still tested. When the rule has a `check.fix`, it is applied (`IFixApplier`, in memory) to every `invalid` case the rule hits, and the fixed code must not be hit (§7.19 step 3).
- **`tenet rule test` output** (DECISIONS P3-3 e): one line per rule, `pass <id>: <n> valid, <m> invalid cases` or `fail <id>: <problem>; …`, where a problem names a case by its list and 1-based index (`invalid case 2 is not hit`), never its text; one `fail` line per file problem; then a summary line. Repository text is escaped as in `doctor` (§7.14). Exit 0 when everything passes; 1 for any failure, an unknown id, or a missing or unloadable rule or test file; 2 for a usage error (an id that is not a slug); 3 when the check engine fails (ast-grep missing beside `tenet`, cannot start, times out, or fails other than by rejecting a rule). `tenet rule test` opens no database and writes nothing. ast-grep and its config are the ones beside the running `tenet` (§7.13), each run limited to 30 s.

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

Block rules (owner decisions 2026-12-11, DECISIONS P3-10):

- It lists the rules that load in `warn` or `block` mode as set in their rule files (a local demotion, §7.12, never shows), ordinal by rule id, each as `- [<id>] <summary>` with the summary redacted (§6 `IRedactor`) and otherwise verbatim. A rule file that does not load is not listed; a failure of the rules folder as a whole is reported and AGENTS.md is left untouched.
- The markers are recognised only at the start of a line (the first line may start with a byte order mark): the begin marker as `<!-- tenet:begin` followed by a space or `-->`, the end marker as exactly `<!-- tenet:end -->`; a line that only starts like one (`<!-- tenet:beginners -->`) is user text. A file in which either marker starts more than one line (the message names the 1-based lines, never text from the file), or that has only one of them, or the end before the begin, or that holds a carriage return not followed by a line feed (a block behind one would be missed), is refused and left unchanged (fix it by hand); this holds for `init`, `uninstall` and the writer alike.
- When rule files did not load, `init` adds one note with their number and without their names: `<n> rule file(s) did not load; run tenet doctor.` (with `tenet doctor` in backticks).
- Only `tenet init` creates AGENTS.md or appends the block (after a blank line). Approve, edit and `tenet rule mode` only update an existing block: with no AGENTS.md or no block they write nothing and say to run `tenet init`.
- AGENTS.md is read with the 4 MiB limit of §7.11 by every reader and written as §5.7 says; the text outside the block, its line breaks (CRLF when the file has one, else LF) and a byte order mark are kept exactly.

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
- A `.tenet/tenet.db` (or its `-wal`, `-shm`, `-journal` file) that git tracks or that is a link is refused: a repository could commit its own database. The link check runs on every use; the git-tracked check (it starts git processes) runs only in `session-start`, `post-commit`, `tenet sync`, `doctor` and `uninstall`, never in `post-tool-use`, `stop` or `model-switch`, so hooks during editing start no git process (owner decision 2026-11-26, hook budget; accepted risk: an edit hook can open a planted database when the session-start check never ran, protected by `trusted_schema=OFF`). Wherever the git-tracked check runs, the database is also refused when `.tenet` is a submodule or nested repository (a gitlink in the index or a `.tenet/.git`): git does not list files inside a submodule, so a database committed there would pass (owner decision 2026-11-26, T1.13 security review). On Windows the check also asks git about the 8.3 short name of `.tenet` and of each database file found (a repository can commit `TENET~1/tenet.db`, which git writes into `.tenet/tenet.db` without listing that path); the questions go to git as one `ls-files -z --stage` call through `IGitIndex` (owner decision 2026-11-26, T1.13 re-review). The short name is asked with a `\\?\` long-path prefix; when the lookup fails while the file or folder exists, the check fails closed and the database is refused (owner decision 2026-11-26); a lookup that fails for any reason other than "not found" is refused even when the path cannot be seen, for example when access is denied (owner decision 2026-11-27). Only files and folders that exist on disk are asked about: a committed `TENET~1/tenet.db` is not refused while no database exists locally, because there is nothing to open yet, and is refused once one exists (owner decision 2026-11-27). Only a gitlink at `.tenet` itself (or its short name) refuses the database; a submodule deeper inside `.tenet`, such as `.tenet/rules/vendor`, does not hold the database and is ignored (owner decision 2026-11-27). Every connection sets `trusted_schema=OFF`, so a trigger or view in a planted database cannot call functions (owner decision 2026-11-26, T1.13).
- Database connection: `journal_mode=WAL`, `busy_timeout=5000`, `foreign_keys=ON`. Hook connections use `busy_timeout=250`. Microsoft.Data.Sqlite adds its own retry on top, and T1.4 measured about 1.5 s of waiting for one locked statement, so a hook runs ast-grep and every read outside any transaction, then writes in short transactions (capture inserts with the offset; violations), each started with `BEGIN IMMEDIATE` so the lock is taken before its first statement (R-PERF-5); it stays inside the 2 s limit of §3.3 and fails open with a warning when the database stays locked (§4.2). Every timestamp stored in the database is ISO 8601 text in UTC (the "O" format); rule files and packs use plain dates. Migrations are numbered SQL scripts embedded as resources, applied in order, tracked in `schema_version`. All pending migrations, and the creation of `schema_version` itself, run in one `BEGIN IMMEDIATE` transaction that re-reads the schema version once it holds the write lock, so a migration another process applied meanwhile is skipped and a newer database stops the run; if any migration fails, the whole run is rolled back and the database keeps the version it had before (owner decision 2026-12-12, DECISIONS G1-f).
- **Whole-file writes** (R-SEC-17; owner decision 2026-12-08, T1.19). Every file Tenet writes, except the database and the log files, is written to `.<name>.tenet-<random>.tmp` in the same folder, flushed, given the old file's Unix mode, then moved over the old file; it is never truncated or rewritten in place. A file that did not exist is created only when nothing (not even a dangling link) is at the path. The link checks of R-SEC-6 run before the move. A failure before the move leaves the old file byte for byte. Only the Unix mode is kept: on Unix the new file belongs to the running user; on Windows it gets the folder's inherited permissions and loses a read-only or hidden attribute, and a read-only target makes the move fail (the old file is kept and the failure reported). A kill between creating the temporary file and the move can leave the temporary file beside the target; the target is intact, Tenet does not clean such files up (it cannot tell its own from a planted one) and `doctor` does not report them (accepted). Deleting a file and creating a folder are not writes in this sense; they keep the link checks of R-SEC-6.

### 5.8 Rule pack file (FR-25)

Written by `tenet rule export`, read by `tenet rule import` (§7.20). Data only; unknown keys refused; at most 1 MiB and the nesting limit of §5.2. `name` and every rule `id` are slugs as `id` in §5.3: at most 64 characters, not made only of digits, not a Windows device name (an id is checked before it is used in a file name). Each rule obeys the limits of §5.3 (`summary` ≤ 200, `rationale` ≤ 1,000, `message` ≤ 500, `fix` ≤ 2,000 characters; built-in languages only). Test cases are redacted (§8) before they are stored.

Format and limits (owner decision 2026-12-14, DECISIONS P3-13):

- *The pack:* UTF-8 (a leading byte order mark is dropped); exactly one YAML document whose root is a mapping; no anchor, alias or explicit tag; at most 32 nesting levels. Exactly the top-level keys `version` (the integer 1), `name`, `exported_at` (a plain date `yyyy-MM-dd`) and `rules` (a list of 1–500 rules), all required. A file that is a symbolic link, junction or other reparse point is not read; a file that reports a length of 0 is not opened. A problem anywhere outside the items of `rules` makes the whole pack unreadable.
- *A rule:* exactly the keys `id`, `summary`, `rationale`, `check`, `message` and `tests`, all required. `check` holds `engine`, `language`, `files` and `rule`, and optionally `fix`, each with the rules of §5.3. `tests` holds `valid` (0–100 cases) and `invalid` (1–100 cases), each case as in §5.4 (a non-empty string of at most 64 KiB of UTF-8 with no control character other than line feed, carriage return and tab). A problem inside one rule, including an unknown key or a rule that is not a mapping, refuses only that rule. An error names the rule by its 1-based position in `rules` and a line and column, never a value.
- *Name on export:* the `--out` file name without its extension; it must be a slug like `id`.

```yaml
version: 1
name: acme-backend-rules
exported_at: 2026-11-25
rules:
  - id: db-via-repository
    summary: Route files must not call the database directly; use the repository layer.
    rationale: Keeps queries in one place so they can be tested and changed without touching routes.
    check:
      engine: ast-grep
      language: typescript
      files: ["src/routes/**/*.ts"]
      rule: { pattern: "db.$METHOD($$$)" }
      fix: "orderRepository.$METHOD($$$)"
    message: Database access belongs in src/repositories/.
    tests:
      valid: ["orderRepository.list();"]
      invalid: ["db.query(1);"]
```

### 5.9 Log files `.tenet/logs/` (git-ignored; R-ERR-4; owner decision 2026-11-25)

- One file per day, `.tenet/logs/tenet-<yyyyMMdd>.log`, shared by the CLI and every hook process (opened in shared mode, because several hooks can run at once).
- A file also rolls when it reaches 1 MiB (1,048,576 bytes; the next part gets a numbered suffix). At most 7 files are kept; older ones are deleted.
- Minimum level: Information. Line format: `<timestamp> [<LVL>] <message>`, the timestamp in UTC, ISO 8601 (the "O" format), taken from `IClock`.
- Every message is redacted (§8) before it reaches the file: Tenet's logger hands the sink only `Redacted<string>`.
- Logging never breaks the caller: any failure while producing or writing a log line (including an exception whose text cannot be produced) is caught inside the logger and that line is dropped (RULES R-CODE-6 names this exception). Only the levels Information to Critical are written.
- **Links are refused:** if `.tenet`, `.tenet/logs` or any `tenet-*.log` is a symbolic link, junction or other reparse point, Tenet writes no log and deletes no file (fail open), because a link in a repository could otherwise redirect writes and old-log deletion outside it (found in the T1.14 review).
- **A crowded logs folder is refused:** Tenet keeps at most 7 log files, so a `.tenet/logs` with more than 32 entries is abnormal (a repository may commit thousands to slow every hook): Tenet writes no log. The link check uses the attributes returned by the folder listing, without opening each entry (owner decision 2026-11-26).
- Line breaks (``, `
`) in a message are escaped so text from a repository cannot forge log lines; the exception block keeps its line breaks.
- The date in the file name is the local date (Serilog's rolling); the timestamps inside are UTC. A file may pass 1 MiB by the one line that reaches the limit.
- Implementation: Microsoft.Extensions.Logging with Tenet's own redacting `ILoggerProvider` and the Serilog file sink (TECH_STACK), wired only in `Tenet.Cli`. Only the sink adapter uses the `Serilog` namespace (architecture test).

---

## 6. Core abstractions (`Tenet.Core`)

All defined in Core; implemented elsewhere; wired only in `Tenet.Cli` (R-ARCH-3).

| Interface | Role | Pattern |
|---|---|---|
| `IClock` | Current UTC time | — |
| `IProcessRunner` | Run an external process with an argument list, optional standard input (raw bytes, written then closed), and the raw standard-output bytes as well as the decoded text (so `git patch-id` gets the exact bytes of `git log -p`, §7.13), timeout and cancellation; every request names a standard-output limit (§7.13): one byte past it, the runner stops reading, kills the process and returns `ProcessOutputTooLarge`; of standard error the first 64 KiB is kept and the rest read and dropped; an optional working directory (ast-grep needs the repository root, §7.8; git calls do not use it, they keep `-C` and `--work-tree`; DECISIONS P3-2). Starting `tenet learn --detach` from the Stop and post-commit hooks (R-ARCH-5) is a separate small interface implemented by `SystemProcessRunner` itself, not a member of `IProcessRunner` (so `TimeoutProcessRunner` need not implement it; owner decision 2026-12-10, DECISIONS P2-21): the executable is always `Environment.ProcessPath`, never anything from the repository, and only when its file name without extension is `tenet` (case-insensitive on Windows; under any other host, such as `dotnet`, the start is refused with `ProcessStartFailed`); git's per-hook variables (`GIT_INDEX_FILE`, `GIT_DIR`, `GIT_WORK_TREE`, `GIT_PREFIX`, `GIT_COMMON_DIR`, `GIT_OBJECT_DIRECTORY`, `GIT_ALTERNATE_OBJECT_DIRECTORIES`, `GIT_QUARANTINE_PATH`) are removed from the child's environment; standard input, output and error are not inherited: the child's three streams are redirected and Tenet's ends closed at once, and on Windows the inherit flag of Tenet's own standard handles is cleared first (`GetStdHandle`, `SetHandleInformation`; a missing handle, or one Windows reports as invalid with `ERROR_INVALID_HANDLE`, is skipped; any other failure means the child is not started), because `Process.Start` passes every inheritable handle to the child (owner decision 2026-12-11, DECISIONS P2-32). The child is `learn`, run in the repository root, with no window | Decorated by `TimeoutProcessRunner`; the time limit is set per decorator (one per consumer), not per request |
| `IExecutableLocator` | The full path of a program Tenet starts by a bare name (git; `$EDITOR` from T3.9), from the folders `PATH` lists only, never the current folder (§7.13; DECISIONS G4-b); not found is `ProcessStartFailed` | Implemented by `PathExecutableLocator` in Core |
| `IGitClient` | log, diff, show, patch-id, staged diff, notes, the installed git's version (`VersionAsync`, §7.14; `ErrorCode.GitTooOld` when git is older than 2.45), and `user.name` (`UserNameAsync`: the value of `git config --get user.name`, null when unset; for `tenet review`, §7.7, DECISIONS P3-9); returns domain types; adds the safe flags of §7.13 to every call | Adapter over `IProcessRunner` |
| `IUserConfig`, `IRepoConfig` | The two config files of §5.1 and §5.2, loaded and validated separately | — |
| `IRedactor` | `Redacted<string> Redact(string)`: callers redact text fields, then build their records (a generic `Redact(T)` would need reflection, R-AOT-2). Stores accept only records whose free-text fields (messages, code, paths, payloads, author) are `Redacted<string>` (R-SEC-1). Keys and hashes are plain strings checked by format instead, because a broad `redaction.extra_patterns` entry could otherwise turn every key into the same marker: commit sha, patch id and content hashes (`before_hash`, a bare SHA-256) are exactly 40 or 64 lowercase hex digits; a session id is 8–64 lowercase hex digits and dashes starting with a hex digit (a Claude Code id is a lowercase UUID; Cursor's format is confirmed in T4.8); a refused key gives `ErrorCode.KeyFormatInvalid` and is never echoed. The LLM stores keep `call_id`, `prompt_version` and `model` as format-checked plain keys, not as redacted text (a call id is 1–32 letters, digits, `_` or `-`; a prompt version is a bare SHA-256; a model name is 1–200 characters with no control character; DECISIONS P2-27); the cached output is `Redacted<string>`. `sessions.transcript_path` is stored as a plain fully qualified path, because `tenet sync` reopens the transcript from it; file paths of edited code stay redacted. A store read or write that finds the database still locked (including at connection open) returns a `Result` with `ErrorCode.DatabaseBusy` (R-PAT-9) rather than throwing; a hook then fails open with a warning (§5.7) | — |
| `ITranscriptParser` | `Tool`; parse a stream from a byte offset into events | Strategy |
| `ISessionStore`, `IEventStore`, `IAiEditStore`, `IAiEditMatchStore`, `ICommitStore`, `ICommitScanStore`, `IChatScanStore` (§7.3; DECISIONS P2-30), `ICorrectionStore`, `IClusterStore`, `IRuleCandidateStore` (its `UpdateRuleAsync` replaces a proposed candidate's summary, rationale, globs, rule object, message and backtest evidence after an edit, §7.7, DECISIONS P3-9), `IRuleIndex`, `IViolationStore`, `IRuleHealthStore`, `IHandoffStore`, `ILlmResultStore`, `ILlmUsageStore` | One store per aggregate | Repository |
| `IRuleFileStore` | Load, validate and save rule files and rule test files. Loading all rule files returns the rules that load plus one failure per file that does not, with its rule id when its name is a valid `<id>.yml` (§5.3; T3.3 review); a problem with the folder itself (a link, more than 500 files) is a failure and no rule loads. A rule's check part reaches the engine as `RuleCheck` (rule id, language, globs, rule object as a JSON tree; DECISIONS P3-1, P3-2). `IRuleIndex` replaces every row of the `rules` table from the rules that loaded, in one short transaction; callers rebuild it after every successful full load, and its `summary` and `approved_by` are stored redacted (R-SEC-1). Rule test files (§5.4; DECISIONS P3-3 f): `LoadTestsAsync(id)` (null when the file does not exist), `LoadAllTestsAsync()` (the test files that load plus one failure per file that does not, with its rule id when its name is valid), and `SaveTestsAsync(id, valid, invalid)` with `Redacted<string>` cases. For approval (§7.7; DECISIONS P3-9 (w), (x)), a separate small interface `IRuleFileCreation` implemented by the same store (split like `IGitHistory`, R-SOLID-I): `CreateAsync(rule)` writes a new rule file and fails with `RuleIdInUse` when one exists, and `IdInUseAsync(id)` says whether a rule file or a rule test file of that id exists in any letter case | Repository |
| `IInteractiveProcessRunner` | Runs a program the developer named (`$EDITOR`, §7.7) with an argument list and no shell, with the terminal's standard streams (not redirected, so a terminal editor works), no time limit, and its process tree killed on cancellation; returns the exit code. A separate small interface because `IProcessRunner` always redirects and captures the streams; implemented by `SystemProcessRunner` itself, like the detached start, so `Process.Start` stays in one class (DECISIONS P3-9) | — |
| `ITextEditor` | Lets the developer edit a text in `$EDITOR` (§7.7; reusable for §7.17): writes it to a temporary file `.tenet/logs/edit-<random>.yml` (whole-file write, §5.7), starts the editor through `IInteractiveProcessRunner` with that path as its only argument, reads the file back (bounded) and deletes it. `$EDITOR` unset or blank is `ErrorCode.EditorUnavailable`; a non-zero exit is `ErrorCode.EditorFailed` (DECISIONS P3-9) | — |
| `ICandidateEditDocument` | Writes a candidate's editable fields (`summary`, `rationale`, `files`, `rule`, `message`) as the YAML the developer edits, and reads the edited text back, data only as §5.3; errors are `RuleInvalid` and never echo a value (§7.7; DECISIONS P3-9) | — |
| `IGuardedFiles` | Bounded, link-refusing reads and the whole-file writes of §5.7 inside a base folder, and `CreateText`, the same write that never replaces an existing file (for a new rule file, §7.7; DECISIONS P3-9 (w)); implemented by `GuardedFiles` in `Tenet.Cli` and injected where another project reads or writes repository files (DECISIONS P3-1) | — |
| `ICheckEngine` | `Name`; validate a rule; run rules on files or on a text snippet and return hits. Input is `RuleCheck(RuleId, Language, Files, Rule)` (the rule object as a JSON tree). `ValidateAsync(RuleCheck)` → `Result`; `RunAsync(rules, repoRoot, repoRelativeFiles)` and `RunOnSnippetAsync(rules, snippet)` → `Result<IReadOnlyList<Hit>>` (a snippet hit's `File` is `""`). A rule the engine rejects is `ErrorCode.RuleInvalid`; any other engine failure is `ErrorCode.CheckEngineFailed` (DECISIONS P3-2) | Strategy |
| `IHitFilter` | Keep or drop hits (changed lines; `tenet-ignore`) | Chain |
| `ICheckRunner` | Engine + filters + modes + recording of violations | Pipeline |
| `IFailureMessageRenderer` | The failure message of §4.3: `Render(items, audience)` → text, with `FailureMessageItem(ViolationId, RuleId, File, Line, Message)` (file and message as `Redacted<string>`) and `FailureAudience` `Model` or `Developer`; implemented by `FailureMessageRenderer` in `Tenet.Checks` (DECISIONS T4.4-a) | — |
| `IRuleConflictChecker` | Find conflicts between a candidate and the approved rules: `FindAsync(language, validExamples)` (examples as `Redacted<string>`) → `Result<IReadOnlyList<RuleConflict>>`, `RuleConflict(RuleId, ExampleIndex, Line)` (§7.7; DECISIONS P3-8) | — |
| `IRuleTester` | Run one rule's test cases through `ICheckEngine` and its fix through `IFixApplier` (§5.4, §7.19 step 3): `TestAsync(RuleCheck, fix, RuleTestFile)` → `Result<RuleTestOutcome>` (the problems found, none when it passes); a rule the engine rejects is a problem, any other engine failure is the `Result`'s failure (DECISIONS P3-3) | — |
| `IRuleHealthService` | Compute rule health and apply local demotion | — |
| `IHookAdapter` | `Tool`; payload → `HookRequest`; `HookResponse` → exit code and output | Adapter |
| `ICorrectionDetector` | Produce corrections from a session or a commit | Strategy |
| `INoiseFilter` | Drop a candidate silent correction (formatting-only, AI's own commit, …) | Chain |
| `IClusterer` | Assign a correction to a cluster | — |
| `IRuleGenerator` | Cluster → candidate check: `GenerateAsync(clusterId)` → the generated rule (the rule part of a candidate and its `RuleCheck`) or `not_expressible` (§7.5; DECISIONS P3-5) | — |
| `ICandidateRuleParser` | Checks a candidate's id, summary, rationale, language, globs, rule object (YAML text) and message against the field and data-only rules of §5.3, outside a rule file, and returns its `RuleCheck`; a reason never echoes a value (DECISIONS P3-5) | — |
| `IBacktester` | A rule's check (`RuleCheck`) → `BacktestEvidence` (§7.6); no LLM call | — |
| `IBacktestJudge` | Labels the first current hits of `BacktestEvidence` with call C5 (§7.6, §9); implemented in `Tenet.Agent`, used only by `tenet learn` (DECISIONS P3-6) | — |
| `IGitHistory` | The backtest's git questions, split from `IGitClient` to keep it small (R-SOLID-I): one page of first-parent history from HEAD with each commit's first parent and changed files (no patches), and one commit's `-U0` changed line ranges against its first parent (or the empty tree) for given files; implemented by `GitClient` through the hardened builder (§7.13; DECISIONS P3-6) | Adapter over `IProcessRunner` |
| `IGitIndexListing` | The backtest's index listing with a per-call output limit, so it can be read in pages (§7.6; DECISIONS P3-6 (t)); split from `IGitIndex`, whose callers keep the fixed 1 MiB limit; implemented by `GitIndex` | Adapter over `IProcessRunner` |
| `IModelResolver` | Find the session's current model (§7.9) | Strategy |
| `IModelAttributor` | Decide which model a violation belongs to | Strategy |
| `IDiagnostic` | One `tenet doctor` check: name, result, fix hint | Strategy |
| `IHandoffWriter`, `IAgentsBlockWriter` | Render and write the two files | — |
| `ISqliteConnectionFactory` | Open a database connection with the pragmas of §5.7 (also one that keeps the journal mode, for the version check of migrations, and a read-only `immutable=1` one for `doctor`, §7.14); the only creator of connections (R-ARCH-4) | — |
| `IHistoryImporter` | Find and ingest the existing transcripts and commits of a repository (§7.18) | — |
| `IFixApplier` | Apply rule fixes to files or snippets through the check engine (§7.19): `ApplyToSnippetAsync(RuleCheck, fix, snippet)` → `Result<string>` (T3.12; a rule or fix the engine rejects is `RuleInvalid`); files are T4.15 | — |
| `IRulePackStore` | Write and read rule packs (§5.8, §7.20) | Repository |
| `IModelScorecard` | Compute the model scorecard (§7.21) | — |
| `ICaptureBatchStore` | Save one ingest batch in a single short `BEGIN IMMEDIATE` transaction: the new events and AI edits of a session and its new `read_offset` (§7.1 steps 6–7), so a line is never stored twice; accepts only redacted records (owner decision 2026-11-25, T1.8) | Repository |
| `RedactedJson` | Builds a JSON object only from `Redacted<string>` fields, and boolean fields, which carry no text (the edit event's `replace_all`, §7.1 step 6; DECISIONS P2-2c; PLAN T2.11), and returns it as `Redacted<string>` without a second redaction pass (owner decision 2026-11-26, T1.8). `RedactEachString` redacts a tool's input JSON after decoding it: each property name is redacted, and each string value is redacted both on its own (so a secret on its own line inside a command is caught although JSON escapes its line breaks) and together with its property name (so `{"api_key": "…"}` or an `env` entry `DB_PASSWORD` is caught); when the combined check finds a secret, the whole value is replaced by its marker. Numbers, booleans and null are copied. Text that is not JSON is redacted as a whole. Field names passed to `RedactedJson` must be fixed identifiers (`^[a-z][a-z_]{0,31}$`), never data | Builder |
| `IClaudeHome` | The Claude Code data folder: `CLAUDE_CONFIG_DIR`, else `~/.claude`; a relative `CLAUDE_CONFIG_DIR` means the folder is unknown and nothing under it is read; injected so tests use a fixture folder (R-TEST-4) | — |
| `IGitIndex` | Questions about git's index, split from `IGitClient` to keep it small (R-SOLID-I): which of a set of paths (with their 8.3 short names on Windows) git tracks, and whether a path is a gitlink; one hardened `git ls-files -z --stage` call per question set (owner decision 2026-11-26) | — |

Expected failures return `Result<T>` with an `ErrorCode` (R-PAT-9). All async members take a `CancellationToken`.

---

## 7. Behaviour

### 7.1 Capture (FR-1, FR-2, FR-3)

1. The hook adapter yields `session_id`, `transcript_path`, `cwd`.
2. Find the repo root from `cwd`. If it has no `.tenet/`, exit 0 and do nothing.
3. If the transcript file is missing, is a folder, or cannot seek once opened, record that once per session in the log (the session remembers that it was noted; migration 002) and continue with the rest of the hook (checks still run). If it is present but has no new complete lines yet, do nothing; the next hook call or `tenet sync` reads them. A transcript that reports a length of 0 is never opened (a FIFO or device reports 0, and opening one for reading waits for a writer; owner decision 2026-12-08, T1.19; for a transcript that is a link, the length is the one of the file it points to, not the link's own, which is 0 on Windows): there is nothing new in it, and when lines were already read from it, it was replaced (step 4) and the offset goes back to 0.
4. Read the transcript from `sessions.read_offset` to the end. Only complete lines are consumed; a half-written last line waits for the next call. A stored offset beyond the end of the file means the transcript was replaced: reading restarts at 0 with a warning, and events already stored are not stored twice: the database keys each event and AI edit by (session, line_offset, seq) and skips a duplicate (ingest, T1.8). Limits (owner decision 2026-12-08, T1.19): a line longer than 64 MiB is skipped with a warning and the offset moves past it, without its bytes being kept; one ingest call reads at most 64 MiB of new transcript, stopping after the complete line that reaches it. The offset advances only past what was read, so the next hook call continues there; `tenet sync` repeats such batches until the end of the file, each stored in its own short transaction. Reaching the per-call limit is not a failure.
5. The parser maps each line to zero or more events. Unknown fields are ignored; an unknown event kind or a malformed line is skipped with a warning (R-ERR-2).
6. Each event is redacted field by field, then stored; the event payload JSON is assembled from the redacted fields by `RedactedJson` (Tenet.Core/Redaction) and is never redacted a second time, because a pattern could match across field borders and corrupt the JSON. An AI edit to a file outside the repository root is not stored as an AI edit; only a tool-call event without the file path is kept. `before_hash` is the SHA-256 of the redacted replaced text, so silent-correction matching (§7.2) hashes redacted text too. Edit tool calls also produce an `ai_edits` row (file, model, before hash, after text). The edit event's payload records Claude Code's `Edit` flag `replace_all` as `replace_all` (true or false; a `Write` has it false). Edit events stored before the field was captured have no `replace_all`; a missing field is read as false (owner decision 2026-12-10, DECISIONS P2-2c; PLAN T2.11).
7. `read_offset` is advanced in the same transaction as the inserts, so a line is never stored twice.

Capture never depends on old transcript files: the AI tool may delete them (Claude Code deletes after 30 days by default).

Sessions and hooks (owner decisions 2026-11-26, T1.13):

- `session-start` registers the session and reads its transcript; it records no commits, and its only git calls are the tracked-database checks of §5.7. Commits are recorded only by the `post-commit` hook and by `tenet sync`.
- `stop` marks the session ended; Claude Code fires Stop after every turn, so any later hook call of that session marks it active again.
- A repository with no commit yet has nothing to record: `post-commit` and `sync` succeed quietly (a hardened `IGitClient` check for HEAD).
- A hook that stops early writes one line to stderr: `tenet: hook stopped: <reason>`.
- `tenet sync` reopens a stored `transcript_path` only when it lies under the Claude Code projects folder (`~/.claude/projects`, through `IClaudeHome`); any other path is skipped and logged, never opened (defence in depth, owner decision 2026-11-26).
- `tenet sync` exit codes: 0 done; 1 the database stayed locked or a git call failed; 2 not set up (`.tenet/` missing), an invalid config, a database newer than Tenet, or a database refused as tracked, linked or inside a submodule or nested repository (§5.7); 3 an internal failure. Output is plain text.

Commits: post-commit (and `sync`) records `sha`, `patch_id` (from `git patch-id --stable`), time, author, message, files. A `patch_id` already present is not recorded again; the first commit recorded with it is kept. A merge or empty commit has no `patch_id` and is de-duplicated by `sha` only. So is a commit whose patch is over the 64 MiB `git log -p` limit of §7.13: when the patches of a batch are over it, they are asked for again one commit at a time, and a single commit still over it is recorded with no `patch_id`, with a log line (owner decision 2026-12-08, T1.19). Plain `tenet sync` walks back from HEAD, newest first, until the first commit whose `sha` is already stored, at most 500 commits (when the limit is reached the log says so); on an empty database it records HEAD only (older history is `--history`). The commits found are recorded oldest first, so an original commit wins over a cherry-picked or rebased copy, as the post-commit hook would have recorded them (owner decision 2026-11-26).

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

Details (owner decisions 2026-12-10, DECISIONS P2-2 … P2-9):

- **Region.** A region is one `Edit` (its `written` text) or one `Write` (the whole file). Edit B replaces region A when B's `replaced` text occurs inside A's current text; A's text is then updated by replacing that occurrence. Otherwise B starts a new region. A `Write` after earlier edits of the same file replaces all earlier edited regions of that file. Edge cases (owner decision 2026-12-10, DECISIONS P2-2a): edits are taken in transcript order (line offset, then seq); `replaced` and `written` are normalised to LF before the containment check, so the final text is LF; when several regions of the file contain B's `replaced` text, the most recently changed region is updated; the first occurrence of `replaced` in it is replaced; an empty `replaced` text starts a new region. When the edit's `replace_all` is true (§7.1 step 6), every occurrence of `replaced` is replaced instead, in every region of that file whose current text contains it, as Claude Code does across the whole file; the edit is added to the chain of every region it changed, and it joins the most recently changed of them, which alone becomes the most recently changed region for the next edit. The first-occurrence rule applies only when `replace_all` is false (owner decisions 2026-12-10, DECISIONS P2-2c, P2-2d; PLAN T2.11). "The same file" means an exact, ordinal match of the stored repo-relative paths, as git compares paths (owner decision 2026-12-10, DECISIONS P2-2b).
- **The same region in the committed file** is found by line-based LCS alignment of the region's lines against the committed file (both redacted, line endings normalised). The span runs from the first to the last matched line, widened by the region's unmatched ends: when k region lines come before its first matched line, the span starts k lines earlier in the committed file, and likewise after its last matched line, clamped to the file (owner decision 2026-12-11, DECISIONS P2-29 (f)), so a changed first or last line is stored as a change, not a deletion. It is accepted only when at least half the region's non-blank lines match. Otherwise the region is "gone" and no correction is stored.
- **Line endings.** CRLF and a lone CR are normalised to LF on both sides before `IdenticalFilter` and the diff.
- **Line diff.** A hand-written Myers line diff in `Tenet.Agent`, next to the detector: no package, and no `git diff --no-index`. **Size limits** (owner decision 2026-12-11, DECISIONS P2-29 (g)): a region longer than 10,000 lines, a region whose lines and the committed file's share more than 10,000,000 equal line pairs, or a region whose diff needs more than 2,000 changed lines gives no correction, with a log line; its edits are still matched. Such changes are rewrites, far beyond `learning.max_correction_lines`.
- **Committed text** comes from `git show`, at most 4 MiB per file (§7.13). A larger file is skipped for silent corrections with a log line, which is not a failure.
- **AI edits** come only from Tenet's own record (`ai_edits`); Git AI notes are not used for silent corrections in Phase 2. `ai_edits` keeps only `before_hash`, so an edit's `replaced` text comes from its edit event's `events.payload_json`, joined on (session_id, line_offset, seq) (DECISIONS P2-2a).
- **Bookkeeping** (T2.1's migration): `commits.corrections_scanned_at` is NULL until the commit has been processed, and `ai_edits.matched_commit_sha` is NULL until the AI edit has been matched to a commit.
- `FormattingOnlyFilter`: the quote characters are `'`, `"` and `` ` ``. Import lines are TypeScript/JavaScript `import …`, `export … from` and `require(` lines, and Python `import …` and `from … import` lines, matched on the trimmed line start. The language comes from the file extension: `.ts`, `.tsx`, `.js`, `.jsx`, `.mjs` and `.cjs` are TypeScript/JavaScript, `.py` is Python. Other languages compare with no import rule. A TypeScript/JavaScript `import` line starts with `import` followed by whitespace, a quote, `{` or `*` (so not `import(` or `import.meta`); in an `export … from` line, `from` is followed by a quote. Whitespace removal includes newlines, so joining or splitting lines is formatting. A `require(` line is one that starts with `require(`, or starts with `const`, `let` or `var` and contains `= require(`. Import lines are compared as a set (a repeated line counts once), after the whitespace removal and quote unification (owner decision 2026-12-11, DECISIONS P2-28).
- `AiAuthoredFilter`: a hunk is dropped when its committed lines equal lines written by any AI edit (any session) made before the commit that is not part of this region's chain: the hunk's committed lines appear, in order and adjacent, inside that edit's written text (LF-normalised). A hunk with no committed lines (a pure deletion), or whose committed lines hold no letter or digit (a blank line, `}` or `);` alone), is never dropped by it (DECISIONS P2-28).
- `SizeFilter`: a hunk's size is the larger of its AI line count and its committed line count (DECISIONS P2-28).
- **Stored values** (owner decision 2026-12-11, DECISIONS P2-29). `language` is the name of the ast-grep built-in language (the pinned version, 0.51.3) whose default extensions include the file's extension, compared exactly: `bash` (bash bats cgi command env fcgi ksh sh tmux tool zsh), `c` (c h), `cpp` (cc hpp cpp c++ hh cxx cu ino), `csharp` (cs), `css` (css scss), `dart` (dart), `elixir` (ex exs), `go` (go), `haskell` (hs), `hcl` (hcl nomad tf tfvars workflow), `html` (html htm xhtml), `java` (java), `javascript` (cjs js mjs jsx), `json` (json), `kotlin` (kt ktm kts), `lua` (lua), `markdown` (markdown md), `nix` (nix), `php` (php), `python` (py py3 pyi bzl bazel), `ruby` (rb rbw gemspec), `rust` (rs), `scala` (scala sc sbt), `solidity` (sol), `swift` (swift), `tsx` (tsx), `typescript` (ts cts mts), `yaml` (yaml yml), `zig` (zig). A file whose extension is in no list gives no correction, because it could never become a rule. `model` is the model of the last AI edit in the region's chain; `ts` is the commit's timestamp.
- **Matching** (DECISIONS P2-29). When a commit is processed, every AI edit of a file in it that was made before the commit and is not yet matched gets `matched_commit_sha` = that commit, whatever the result (a correction, no hunk, every hunk filtered, or the region gone), so a later commit never reads it again. A `git show` of the file that fails with GitFailed (the commit deleted it, or git could not read it) means it has no committed text: its regions are gone, with a log line; a timeout, a failure to start git or a busy database stops the run and leaves the commit unscanned, to be retried (DECISIONS P2-29 (e)).
- **Callers** (DECISIONS P2-29). PLAN T2.4 builds `SilentGitCorrectionDetector` and proves it on fixture git repositories (the FR-4 row of §10); `tenet learn` (T2.8) is its first caller. No hook or `sync` runs it.
- `DuplicatePatchFilter`: a hunk is dropped when another commit with the same `patch_id` already has `corrections_scanned_at` set.

Most human edits to AI code change what the code does, not how it is written. Expect most silent corrections to stay unclustered; that is normal.

### 7.3 Chat corrections (FR-5)

For each user message that follows an AI edit in the same session, the small model is asked whether the message rejects that edit and states a reusable rule (§9, call C1). A "yes" is stored as a correction with `source = chat`, the stated rule, `before` = the AI edit, and `after` = the AI's next edit to the same region if there is one. A "yes" means `IsCorrection` is true, `RuleStatement` is not empty and `Confidence` (a number from 0 to 1) is at least **0.5**, a fixed constant, not a config key (owner decision 2026-12-10, DECISIONS P2-16). The AI edit C1 is shown is the most recent AI edit before the message (§9).

Details (owner decision 2026-12-11, DECISIONS P2-30):

- **Which messages.** A user message follows an AI edit when an AI edit (`ai_edits`) of the same session comes before it in transcript order (line offset, then seq). Sessions registered by the history import are included. Tool results and `isMeta` lines are not user messages (DECISIONS P10).
- **Bookkeeping** (migration 005, numbered in merge order, DECISIONS P2-1). `events.chat_scanned_at` is NULL until the user message has been judged. A message is marked judged when the pre-filter drops it, when C1 answers (yes or no), or when C1's output is invalid three times (LlmRefused, R-LLM-2), so it is never sent again.
- **The AI edit** C1 is shown, and the stored `before`, is the edit's written text only (`ai_edits.after_text`; for an `Edit` its `new_string`), with no file path. `before` is stored in full; the cuts of §9 (DECISIONS P2-14) apply only when it is sent.
- **`after`** is the region's whole text after the first later AI edit to that region, anywhere later in the session, with the region model of §7.2: the region starts as the written text of the edit C1 saw (LF-normalised); a later `Edit` of the same file whose replaced text occurs in it changes it (every occurrence when `replace_all` is true, else the first); a later `Write` of the same file replaces it. No such edit means `after` is NULL.
- **Stored values.** `model` is the corrected edit's model, `file` its file, `language` the ast-grep language of that file (§7.2 "Stored values"), `ts` the user message's time; the session and the `evidence_ref` are those of the user message.
- **Failures.** A used-up `llm.call_budget` stops the detector, keeps what was stored and returns LlmBudgetUsedUp (a clean stop for `learn`, R-LLM-6). An output invalid three times skips the message and marks it judged. A timeout, a failed request or a busy database stops the detector, leaves the message unjudged and returns the failure (`learn` exit 1).
- **Callers.** PLAN T2.6 builds `ChatCorrectionDetector` and proves it with the scripted fake LLM; `tenet learn` (T2.8) is its first caller. No hook or `sync` runs it.

### 7.4 Clustering (FR-6)

Each new correction gets a one-line rule statement (from C1 for chat, from call C2 for silent). The small model is shown that statement and the statements of open and proposed clusters for the same language, newest first by `clusters.created_at`, at most 50, and answers with a cluster id or "new" (C2). The `ClusterId` must be one of the ids shown, or the output is invalid (R-LLM-2). A correction that joins a proposed cluster raises its size but does not start a second proposal (owner decision 2026-12-10, DECISIONS P2-20).

Details (owner decision 2026-12-11, DECISIONS P2-31):

- **Input.** The correction is sent as two delimited sections, `before` and `after` (`after` is left out when the correction has none), each cut to its first `learning.max_correction_lines` lines and 4,000 characters, for silent and chat corrections alike; a chat correction also sends its stored C1 statement in its own section. No file path and no language is sent.
- **Validation.** `RuleStatement` must not be empty after trimming, must hold no line break and must be at most 200 characters, all checked on the statement as it is stored (trimmed, then redacted), so redaction never makes a stored statement longer; `ClusterId` is null or one of the ids shown.
- **Statements.** A correction that joins a cluster keeps its own statement when it has one (C1's, for chat) and otherwise takes C2's. A new cluster takes the correction's own statement: C1's for a chat correction, C2's for a silent one.
- **Order and failures.** Unclustered corrections are taken oldest first. The call budget used up stops clustering cleanly (`learn` exit 0, R-LLM-6). A timeout, a failed request or a busy database stops it (exit 1; corrections already clustered stay so). An output refused as invalid three times (R-LLM-2) is logged without its text; the correction stays unclustered for the next run, clustering goes on with the next correction, and the run is reported as failed at the end (exit 1).
- **Lifecycle** (R-PAT-8). A cluster moves only open → proposed → closed. An open cluster becomes `proposed` in the same transaction that brings its independent size to `learning.cluster_threshold`. Clustering never moves a cluster past `proposed`; closing belongs to rule generation (§7.5).

**Independence.** A cluster's size is the number of **independent** corrections in it: corrections count as independent only when they come from different sessions. Three edits in one sitting count as one. The session of a chat correction is the session of its message; the session of a silent correction is the session whose AI edits it corrects. So all silent corrections whose AI edits came from session S count once, together with session S's chat corrections, even when they come from different commits (owner decision 2026-12-10, DECISIONS P2-4). When the independent size reaches `learning.cluster_threshold`, the cluster's status becomes `proposed` and rule generation starts.

### 7.5 Rule generation and validation (FR-7)

**Candidate examples.** Every candidate has a set of *invalid* examples (code the rule must hit) and *valid* examples (code it must not hit): for a learned candidate, the `before` and `after` text of its cluster's corrections; for a rule from words, the confirmed examples (§7.17); for an imported rule, the pack's test cases (§7.20). Validation, the conflict check (§7.7) and the rule test file (§5.4) all use this set.

1. The strong model receives the cluster's correction diffs (or, for a rule from words, the statement and the confirmed examples, §7.17) and returns a typed candidate: id, summary, rationale, language, files globs, ast-grep rule object, message (C3, C4).
2. **Validate**, in this order; all must pass (R-LLM-5):
   - the rule file loads against §5.3, including the data-only checks;
   - ast-grep accepts the rule;
   - the rule hits **every** invalid example;
   - the rule hits **no** valid example.
3. On failure, the failure reason is sent back and generation is retried, at most `learning.max_generation_attempts` times.
4. **"No rule" is a normal result.** Many conventions cannot be written as a pattern. After the last failed attempt the cluster is marked `closed` with the reason `not_expressible`, and nothing is proposed. For a rule from words, nothing is stored and the reason is printed (exit 1). An imported rule is not retried (§7.20).

Details (owner decision 2026-12-11, DECISIONS P3-5):

- **Generator.** `IRuleGenerator.GenerateAsync(clusterId)` works on one proposed cluster (a cluster that is not stored or not proposed is TransitionNotAllowed, and nothing is sent; skipping a cluster that already has a candidate is the caller's, T3.7) and returns the generated rule or `not_expressible`; it stores no candidate (T3.7 stores it after the backtest).
- **Calls.** C3 runs once per cluster; C4 runs once per attempt. One attempt is one C4 call and the four validation steps above, at most `learning.max_generation_attempts`. Each later attempt sends Tenet's own reason for the last failure as `Attempt <n> failed: <reason>`, so a retry is never answered from the result cache with the answer that just failed. The sections of correction n are labelled `statement_n`, `before_n` and `after_n`. The C3 output's `Language` must equal the cluster's language.
- **Validation steps.** The §5.3 step is `ICandidateRuleParser`; the engine step is `ICheckEngine.ValidateAsync`; each example runs in its own `RunOnSnippetAsync` with only the candidate's rule. The invalid examples are the `before` of every correction in the cluster, the valid ones every non-null `after`. An example over the engine's 1 MiB snippet limit is left out with a log line. A cluster with no valid example can pass on the invalid examples alone; a cluster left with no invalid example (no correction, or every `before` over the limit) is not generated: `NoInvalidExample`, nothing is sent and the cluster stays proposed. Within each kind the examples the model was sent run first; a failure reason names an example by its label only when the model was sent it, otherwise as "an example not shown to you". An engine refusal (`RuleInvalid`) goes back as Tenet's fixed sentence "ast-grep did not accept the rule object.", never the engine's message. The parser also refuses a rule object over 12,000 characters. Before and after are redacted before they are cut, so a secret across the cut is replaced whole. The stored check body is the rule object's JSON text; an attempt fails when redacting it would change it, so the stored rule is the one validated.
- **Failures.** A C4 output refused as invalid three times (R-LLM-2) is a failed attempt. A C3 output refused three times closes the cluster as `not_expressible`. A used-up budget, an LLM timeout or failed request (an empty or blank reply to C3 or C4 is a failed request, not retried), a busy database, or any check-engine failure other than `RuleInvalid` (a failure, time-out or missing binary) stops generation with that failure; nothing is closed and the cluster stays proposed for the next run.
- **`not_expressible`** closes the cluster (`IClusterStore.CloseNotExpressibleAsync`, through `ClusterLifecycle`, refused for a cluster that has a candidate) and writes one log line with the number of attempts and the last reason, never example text.

### 7.6 Backtest (FR-8)

For the last `learning.backtest_commits` commits that touch files matching the rule's globs:

- **Past catch:** a hit on a line that a commit added and a later commit changed or removed.
- **Current hit:** a hit in the tracked files as they are in the working tree (owner decision 2026-12-11, DECISIONS P3-6 (g)).

Borderline current hits may be sent to the small model to label as likely real or likely false alarm (C5), only inside `tenet learn`; `tenet rule import` makes no LLM call and shows them unlabelled. The evidence (counts, commit links, file and line of every current hit) is stored in `backtest_json` and shown in `tenet review`.

Details (owner decision 2026-12-11, DECISIONS P3-6):

- **Which commits.** First-parent history from HEAD (`git log --first-parent`), a merge diffed against its first parent. A commit counts when one of its changed files matches the rule's globs **and** has the rule's language by its extension (§7.2 "Stored values"). The walk goes back until `learning.backtest_commits` such commits are found, the history ends, or 16 MiB of history listing has been read; reaching that limit is recorded in the evidence and is not a failure. A repository with no commit has no window.
- **Globs** are matched by Tenet's own matcher with the pinned ast-grep's semantics: `*` and `?` also match `/`; `**/` at the start of the glob or of an alternative, and `/**/` inside, match zero or more folders; `[...]` with `!` or `^` to negate; `{a,b}` (nested allowed; an empty alternative is dropped, so `a{b,}.ts` is `a{b}.ts` and `a{}.ts` is `a.ts`); case-sensitive; a backslash is literal (rule files allow none, §5.3); the whole repo-relative path must match. Rule globs are never passed to git.
- **Past catches**, window commits taken oldest first. A commit's changed lines come from one `-U0` diff against its first parent (the empty tree for a root commit), with `--no-renames`. Each matching file the commit did not delete is checked as it is at that commit (`git show`, one `RunOnSnippetAsync` run with this one rule). A hit on a `+` line (every line of a new file) is followed through the later window commits' diffs of the same path: a line outside every changed range moves with the lines added or removed above it; a line inside a later commit's changed range is a **past catch** of that commit when the range's replacement lines in that commit hold no hit of this rule (none: deleted). Deleting the file, and so renaming it, counts as removal. A changed line whose replacement still hits is not a catch: the replacement's hits are followed as added by the later commit. A line still unchanged at the newest window commit is not a past catch. Several hits on one line count once.
- **Skips.** A file version over 1 MiB (the `git show` output, or its UTF-8 text) is skipped and counted, and the hits already followed in that file are dropped. A commit whose diff is over 16 MiB is skipped, logged and counted, and the hits followed in its files are dropped.
- **Current hits.** The tracked files (`IGitIndex`, gitlinks left out) that match the globs and the language and exist in the working tree as plain files (missing files and links are skipped) are checked in one `RunAsync` run (R-PERF-3). The tracked files are listed through `IGitIndexListing` in pages of at most 1 MiB (DECISIONS P3-6 (t)): the whole index first; a listing over the limit is asked for again folder by folder from the working tree's folders (each subfolder its own page, a folder's own files in batches of literal paths). At most 200,000 tracked files are listed. Past that limit, or when a batch is still over 1 MiB, the evidence records `current_hits_incomplete` and the hits found so far are kept; this is not a failure.
- **C5 labels** (`IBacktestJudge`, inside `tenet learn` only): the first 5 current hits in file, then line order. The hit's file is read from the working tree through `IGuardedFiles` (1 MiB, links refused); a file that cannot be read leaves the hit unlabelled. The request holds the rule summary and the hit's line ±5 lines, redacted, each in its own data section; the lines are cut to 4,000 characters, so a file of very long lines is never sent whole. The budget used up stops labelling (the rest stay unlabelled); an output invalid three times leaves that hit unlabelled; a timeout or failed request is returned as the failure (`learn` exits 1). Labels never change the counts.
- **Commit links** are commit ids: the full sha in the evidence JSON, its first 12 characters in text. Never a URL: a remote is repository data (R-SEC-9).
- **Evidence JSON**, version 1, with the field names of DECISIONS P3-6: `version`, `commits_scanned`, `window_limit`, `history_limit_reached`, `skipped_commits`, `skipped_files`, `past_catch_count`, `past_catches` (`commit`, `fixed_by`, `file`, `line`: the file and line at the commit that added it), `past_catches_truncated`, `current_hit_count`, `current_hits` (`file`, `line`, `label`: null or `likely_real`, `reason`), `current_hits_truncated`, `current_hits_incomplete`. At most 100 past catches and 1,000 current hits are listed; counts are capped at 1,000,000; the JSON is at most 256 KiB (entries are dropped from the end of the current hits, then of the past catches, until it fits, and that list is marked truncated). Every string is redacted.
- **`tenet backtest <rule-id>`** loads the rule files, backtests the approved rule with that id and prints, without an LLM call and without writing anything:

  ```
  tenet: backtest <rule-id>: <c> past catch(es) in the last <n> commit(s) touching its files; <h> current hit(s).
  past catch   <sha12>  <file>:<line>  (fixed in <sha12>)
  current hit  <file>:<line>
  ```

  then, only when they apply, `tenet: backtest: <a> commit(s) and <b> file(s) were skipped as too large.`, `tenet: backtest: the history listing reached its 16 MiB limit; older commits were not read.` `tenet: backtest: not every tracked file could be listed (over 200,000 files, or a folder whose listing is over 1 MiB); current hits may be missing.` and `tenet: backtest: <x> more past catch(es) and <y> more current hit(s) are not listed.`; every printed line is escaped for the terminal (R-SEC-9). Exit codes: 0 done (also in a repository with no commit); 1 a git or check engine failure or a timeout; 2 no argument, an unknown rule id, no `.tenet/`, an invalid config, or the rule's file does not load (an unknown id is 2 here, not the general 1 of §4); 3 internal failure. Git calls and ast-grep runs each have a 60 s limit (R-PERF-4).
- **`tenet backtest <candidate-id>`** (an argument made only of digits; DECISIONS P3-6b) loads the candidate from `rule_candidates`, checks its stored rule fields as at generation (§7.5 step 2), backtests it, stores the new evidence in `backtest_json` (`IRuleCandidateStore.UpdateBacktestAsync`: one transaction that re-checks the status) and prints the lines above with the candidate id in place of the rule id, then `tenet: backtest <candidate-id>: evidence stored.`. It makes no LLM call: the new evidence replaces the stored one unlabelled, and C5 labels from `tenet learn` are not kept. Only a `proposed` candidate is backtested: an approved one fails with `tenet: backtest failed: candidate <id> is approved: use its rule id (tenet backtest <rule-id>).`, a rejected one with `tenet: backtest failed: candidate <id> is rejected: only a proposed candidate is backtested.`. No learn lease is taken. Exit codes: 0 stored; 1 a git or check engine failure, a timeout or a busy database; 2 an unknown candidate id, a candidate that is not proposed, no `.tenet/`, an invalid config, a database newer than Tenet, a database refused as tracked, linked (also when reported as `PathIsLink`) or inside a submodule or nested repository (§5.7), or a stored check that no longer passes the field checks; 3 internal failure (DECISIONS P3-6b (f)).

### 7.7 Approval (FR-9, FR-18)

`tenet review` shows one candidate at a time: summary, rationale, the check, its origin and examples, the backtest evidence, and any conflicts. A learned candidate shows the corrections it came from. A rule from words is marked "from words, not learned from corrections" and shows which examples the developer gave and which the LLM wrote; its backtest is shown even when it has zero past catches. An imported rule shows the pack and the source rule id.

**Conflict check.** Before a candidate can be approved, `IRuleConflictChecker` runs every approved rule (mode not `off`) on the candidate's valid examples (§7.5). A hit means the code this candidate asks for breaks another rule. Conflicts are shown, and approval is refused until the developer edits the candidate or changes the other rule. Owner decision 2026-12-11 (DECISIONS P3-8): only rules whose `check.language` equals the candidate's language run (a candidate language that is not a canonical ast-grep name, §5.3, is refused with `RuleInvalid`, without echoing it), and their `files` globs are ignored (a snippet has no path), so a conflict between rules whose globs never share a file can be shown; this is accepted. The rules are the rule files that load, with mode `shadow`, `warn` or `block` as written in the file; a rule file that does not load is skipped. A failure of the rules folder itself, or of the check engine (naming the rule where known), is a failure, and approval is refused. The engine runs once per valid example with all those rules. A conflict holds the approved rule's id, the 0-based index of the valid example and the 1-based line; conflicts are sorted by example, line and rule id. No valid example means no conflict.

Choices:

- **approve**: writes the rule file with `mode` = `rules.initial_mode`, `approved_by` from `git config user.name` and today's date; writes the rule test file (§5.4) from the candidate examples and runs it; rewrites the AGENTS.md block.
- **edit**: opens the YAML in `$EDITOR`, then validates again per §7.5 and re-runs the conflict check.
- **reject**: stores the status; a learned candidate's cluster is closed.

Nothing else creates a rule file.

Details (owner decision 2026-12-12, DECISIONS P3-9):

- **Shown.** The backtest evidence is the candidate's `backtest_json` (§7.6; DECISIONS P3-6); evidence that does not read as version-1 evidence is shown as unreadable, and approval is refused. The rule file's `backtest` numbers are the evidence's `past_catch_count` and `current_hit_count`. A learned candidate's corrections and every example are printed with at most 20 lines each. Every printed line is escaped as in `doctor` (§7.14).
- **Examples.** The candidate examples of §7.5 in their stored order (for a learned candidate its cluster's corrections, oldest first: each `before` an invalid example, each non-null `after` a valid one). An example over 64 KiB of UTF-8 is dropped, then the first 100 of each kind are kept. These same examples are the rule test file's cases, the conflict check's valid examples and the examples an edit is validated against. With no invalid example left, approval is refused.
- **Prompt.** One line per answer: `a` approve, `e` edit, `r` reject, `s` skip, `q` quit; anything else asks again. A rule is approved only on the developer's `a` (R-SEC-7). The end of input is quit.
- **Approve**, in this order; the first step that fails is printed with its step and stops this approval, and the candidate stays proposed. (1) `approved_by` is `git config user.name`, read through `IGitClient`; when it is unset or is not one line of at most 200 characters with no control or format character (§5.3), approval is refused with a message to set `user.name`. (2) A rule file `.tenet/rules/<id>.yml` or a rule test file `.tenet/rules/tests/<id>.test.yml` with the candidate's id, in any letter case and whether or not it loads, refuses approval and asks the developer to edit or remove the existing file, or to reject the candidate; a folder that cannot be listed refuses approval too (DECISIONS P3-9 (x), (y)). An existing rule file is never overwritten: step 6 creates the file and fails if one appeared meanwhile (P3-9 (w)). (3) The conflict check. (4) The rule's tests run in memory on the rule file that would be written. (5) The rule test file is written. (6) The rule file is written, with `mode` = `rules.initial_mode` and `approved_at` today's UTC date. (7) The candidate moves to approved (a learned candidate's cluster closes). (8) The rules index is rebuilt from the rule files. (9) The AGENTS.md block is updated; with no AGENTS.md or no block a note says to run `tenet init` (§5.5). Nothing is approved in the database unless both files were written; a database failure at step 7 stops the session (exit 1) with a message that the two files now exist while the candidate is still proposed, and to remove both and approve again or keep them and reject the candidate (P3-9 (z)); a failure after step 7 is printed as a note and the approval stands.
- **`learned_from`.** A learned rule: one `silent_git` entry with the distinct commits of its silent corrections in order (the first 100), then one `chat` entry per distinct session of its chat corrections, at most 100 entries in all. A rule from words: `{kind: words, by: <user.name>}`. An imported rule: `{kind: imported, pack, source_rule}`. `check.fix` is written from T3.12 (§7.19).
- **Edit.** `$EDITOR` is one executable path, never parsed by a shell; it gets the terminal and the path of a temporary YAML file as its only argument (`ITextEditor`, §6). With `$EDITOR` unset or blank, edit is unavailable and says so. The file holds exactly `summary`, `rationale`, `files`, `rule` and `message` (the id and the language cannot be edited), data only as §5.3. A non-zero exit of the editor, or an unchanged file, changes nothing. The edited values are redacted, then checked with the validation of §7.5 step 2 on the examples above and with the conflict check; only when both pass is the edited rule backtested again (§7.6, with the backtester and limits of `tenet backtest` and no LLM call, so the new evidence has no labels) and the candidate updated with its new evidence in one transaction (`IRuleCandidateStore.UpdateRuleAsync`), otherwise the reason or the conflicts are printed and nothing is saved. A backtest failure stops the session and saves nothing (exit 3 when ast-grep failed, otherwise 1; DECISIONS P3-9 (v)).
- **Reject** moves the candidate to rejected; a learned candidate's cluster closes.
- **Exit codes.** 0 when the session ends normally, also when approvals were refused (each refusal is printed) or no candidate is waiting; 1 for a failure that stopped the session (the database or git; a file that cannot be written stops only that approval or edit); 2 for no `.tenet/` or an invalid config; 3 for a check engine failure or an internal failure.

### 7.8 Check run (FR-10, FR-11, FR-12)

1. Load approved rules whose mode is not `off` and whose `files` globs match the target files. Apply any local demotion (§7.12) to get each rule's effective mode.
2. Start ast-grep **once** with those rules and files; read its JSON output into hits. The ast-grep engine (owner decision 2026-12-11, DECISIONS P3-2) runs `ast-grep scan --config <tools/ast-grep/sgconfig.yml> --inline-rules <rules> --json=stream <repo-relative files>` with the repository root as working directory (rule `files:` globs are matched relative to it); a snippet goes to `--stdin` instead of files, and validation runs one rule on an empty snippet. **Snippet languages** (DECISIONS P3-2 j): ast-grep parses standard input in the first rule's language only, so a snippet run starts one ast-grep run per rule language, on the same input, languages in ordinal order and rules in their given order within each; on files ast-grep picks each file's language itself, so a file run keeps every language in one run. Each rule is written as one line of JSON holding only `id`, `language`, `files` and `rule`, so nothing in a rule file can set `severity`, `utils`, `transform` or `fix`, or start another rule; rules are separated by `---` lines. Standard output is limited to 16 MiB and a snippet to 1 MiB of UTF-8 (§7.13). Exit 8 (ast-grep rejected a rule) is `RuleInvalid` with ast-grep's first stderr line; any other non-zero exit, an output line that is not a hit object, or an `ERROR:` line on stderr with exit 0 (for example a file that does not exist) is `CheckEngineFailed`, handled by §4. Lines are made 1-based and paths use forward slashes in the adapter (backslashes are read as `/` on Windows only), and a hit whose file is not one of the requested paths is `CheckEngineFailed`. A git-ignored file passed by name is still scanned. A requested path that is empty, rooted, or has an empty, `.` or `..` segment is refused with `CheckEngineFailed` before ast-grep starts (R-SEC-9). **Command-line limit** (DECISIONS P3-2 h): Windows allows 32,767 characters; when the whole command line, counted as Windows quotes it, is over 24,000 characters, the rules are packed into groups of at most 12,000 characters and, for each group, the files into batches that keep each command line within 24,000, run one after another (snippets: within each language, each rule group in turn on the same input); the hits are merged, and every result is sorted by file, line and rule id. This and the snippet languages above are the only exceptions to "once" above. A rule whose own JSON is over 12,000 characters is `RuleInvalid`; a file path too long for any batch is `CheckEngineFailed`.
3. `IHitFilter` chain:
   - `ChangedLinesFilter` (when `checks.changed_lines_only` and not `--all`): keep hits whose line is inside the edit's line range (hooks) or a changed hunk (`git diff`, pre-commit and CI).
   - `SuppressionFilter`: drop a hit when the line above it holds a comment `tenet-ignore: <rule-id> <reason>`; record it with status `suppressed` and the reason. **A suppression with no reason is not honoured**, and the message says so.
   - **Changed lines** (owner decision 2026-12-12, DECISIONS W4-b): the hunks come from the hardened `IGitClient` diff (`-U0`, `--no-renames`), so a renamed file counts as wholly added; a hunk that only removes lines covers no line; a file with no hunk (binary, mode change) has no changed line. A target file that is absent from the diff and that git does not track (an untracked new file, which `git diff HEAD` does not list) counts as wholly changed. Paths are compared exactly (ordinal). The diff's output limit is set by the task that adds its first caller (§7.13).
   - **Suppression comment** (owner decision 2026-12-12, DECISIONS W4-b): only line N−1 of a hit on line N counts (blank lines are not skipped; nothing on the hit's own line counts). That line, after leading whitespace, starts with one comment leader of the fixed list `//`, `#`, `--`, `/*`, `<!--`, `;`, then optional whitespace, `tenet-ignore:`, optional whitespace, one rule id (up to the next whitespace) and the reason: the rest of the line, with surrounding whitespace trimmed, then one trailing `*/` or `-->` and any whitespace before it removed (DECISIONS W4-c). One rule id per comment, matched to the hit's rule id exactly (ordinal). A `/**` opener is not recognised, and an id written against a closer (`no-db*/`) does not match; in both cases the hit is kept. The reason must hold at least one non-whitespace character; it is redacted before it is kept (R-SEC-1), and after redaction a reason longer than 500 characters (UTF-16 code units) is cut to its first 500, never splitting a surrogate pair (one fewer when the 500th is the first half of a pair), and the suppression is still honoured (DECISIONS W4-c). The task that prints violations (T4.5) escapes the reason for the terminal (R-SEC-9). A matching comment without a reason keeps the hit and adds the notice `suppression for <rule-id> has no reason; not honoured`. The file is read from the working tree through `IGuardedFiles`, at most 1 MiB; a file that is missing, over the limit or unreadable keeps all its hits and adds the warning `could not read <file> to look for tenet-ignore comments; nothing in it is suppressed`.
4. Remaining hits are stored as violations (status `open`) with the rule's effective mode.
5. Report per §4.1 and §4.3: shadow violations are recorded only; warn and block violations are rendered.
6. **Idempotency.** A violation is unique per rule, file, line, session and hash of the checked content. A second check of the same content (for example the same edit delivered by two hooks) stores nothing new and returns the same result.
7. A previously `open` violation for the same rule, file and session that no longer appears is set to `fixed`.
8. **Unused suppressions.** With `--all`, a `tenet-ignore` comment whose rule no longer matches the next line is reported as a warning `unused-suppression` (never blocking), so stale suppressions get removed.

### 7.9 Model resolution and attribution (FR-13)

Claude Code does not send the model with each edit. Every hook is its own process, so `IModelResolver` decides the session's current model for each hook call and stores it on the session (owner decision 2026-11-26, T1.12):

1. in a `model-switch` hook call, the model named in its payload;
2. in a `session-start` hook call, the payload's `model` field when present (present in the 2026-11-26 capture with `source: "startup"`; absent in the T0.8 capture (Claude Code 2.1.332), and a resume with a new model sent no model at all, so it may be missing);
3. in any call, the newest model named on a main-thread AI line ingested in this call: `message.model` on `type: "assistant"` lines (confirmed in T0.8). Sub-agent (`isSidechain: true`) lines, lines without a model, and lines whose model is `<synthetic>` (notices Claude Code writes itself: API errors, login and limit messages) are skipped. This overrides the stored model, so a resume or a `/model` switch shows up at the next assistant line;
4. otherwise the model already stored on the session;
5. otherwise `unknown`.

Steps 1 and 2 apply only within the call that carries that payload; a later call follows the transcript (step 3).

A Cursor payload carries the model in every event (`model`), so the Cursor adapter takes it from the payload.

Attribution of a violation:

- Agent hook: the session's current model.
- Pre-commit and CI: the model of the recorded AI edit (or Git AI note) whose lines contain the hit; otherwise `unknown`.
- `model_profiles` is a view over violations with a known model; violations with status `wrong`, `not_wanted`, `suppressed` or `bypassed`, and shadow-mode violations, are not counted as breaks.

### 7.10 Handoff (FR-14)

Rewritten at the end of every `post-tool-use` hook from stored state only, using the field sources in ARCHITECTURE.md §3 and the template in §5.6. The file is written to a temp file and renamed, so a reader never sees half a file.

### 7.11 `tenet init` (FR-16)

- Git hooks: if `core.hooksPath`, husky, lefthook or the pre-commit framework is in use, add Tenet's call to that setup; otherwise write `.git/hooks/pre-commit` and `post-commit`. An existing hook script is kept and Tenet's call is inserted right after its `#!` line (at the top when it has none), never appended: a shell script exits with its last command's status, so an appended line could switch an existing failing hook off, and a script ending in `exit` or `exec` would never reach it. In `pre-commit` the line is `tenet hook git pre-commit || exit $? # tenet`, so a block from Tenet stops the commit and otherwise the original script runs and keeps its own status (owner decision 2026-11-26, T1.15 security review). Every Tenet line carries a `# tenet` marker so a second run, `doctor` and `uninstall` find it. Hook scripts are written with LF line endings.
- Tool hooks: merged into the tool's existing hook config; existing entries are kept. Each entry is exactly `tenet hook <tool> <event>` with `timeout` set; nothing else is ever written as a command.
- The AI tool may ask the developer to trust or review the new hooks (Claude Code workspace trust, Codex hook review). `init` ends by telling the developer this, and that a company policy such as managed-hooks-only can prevent the hooks from running.
- `.gitignore` gains `.tenet/tenet.db*`, `.tenet/logs/`, `.tenet/installed.yml` and (unless `handoff.commit`) `.tenet/HANDOFF.md`.
- `init` records what it created in `.tenet/installed.yml` (git-ignored; `version: 1`): yes/no flags for a fixed list only (`claude_settings_file`, `claude_folder`, `git_pre_commit`, `git_post_commit`, `husky_pre_commit`, `husky_post_commit`, and for `.claude/settings.json` whether init created the `hooks` object and each event list: `claude_hooks_object`, `claude_session_start_list`, `claude_post_model_switch_list`, `claude_post_tool_use_list`, `claude_stop_list`), never free paths. `tenet uninstall` treats the file as untrusted: it maps each flag to its fixed path, resolves and link-checks it, and deletes a file only when nothing but Tenet's own content is left in it, and a folder only when it is empty. The user config is never listed or deleted. A file created but not yet recorded is not deleted (owner decision 2026-11-26, T1.15-j).
- If no user config exists, `init` creates one with `provider: none` and says how to set a provider.
- **Size limits** (R-SEC-16; owner decision 2026-12-08, T1.19). Every repository file `init`, `uninstall` and `doctor` read or edit (`AGENTS.md`, `CLAUDE.md`, `.gitignore`, `.claude/settings.json`, git hook scripts, lefthook and pre-commit configs) is read with a limit of 4 MiB; `.tenet/installed.yml` with 64 KiB; `.tenet/config.yml` with the 64 KiB of §5.2. Each limit is enforced while reading. A larger file is reported and left unchanged: in `init` and `uninstall` that part is refused (exit 1), in `doctor` it is a fail; a larger `installed.yml` is treated as a record Tenet did not write. A file that reports a length of 0 is not opened and reads as empty, so a FIFO or device is never waited for; `init` may then replace such a FIFO with a regular file (residual risk accepted under Q7, owner decision 2026-12-08). Files are written as §5.7 says.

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
- **Git calls.** Every call goes through `IGitClient` or `IGitIndex` (§6); their implementations are the only builders of git command lines and share one hardened builder. A repository's own config, attributes, submodules and remotes are untrusted, so every call adds:
  - `-c core.fsmonitor=false -c core.pager=cat`, `--no-lazy-fetch` (no fetch from a promisor remote, so no `core.sshCommand` and no network), `-c core.attributesFile=/dev/null` (Git for Windows maps it to NUL; no file is created, so nothing can be swapped or linked, and it works before `init` and in `doctor`), and `-c filter.<name>.clean= -c filter.<name>.process= -c filter.<name>.smudge=` for every filter driver named in the repository's config (listed first with `git config -z --list`, with no regex, and read as raw bytes: only the `filter.<name>.clean`, `.process` and `.smudge` keys and `extensions.objectformat` are used and every other key is skipped, so a driver whose name is not valid UTF-8 is still found; any non-zero exit of that call is a failed git call, and so is a listing whose last entry does not end in `\0`, which was cut off), so no filter from `.gitattributes`, `.git/info/attributes` or `core.attributesFile` runs. An empty driver name (`[filter ""]`, chosen by `filter=`), a name outside `[A-Za-z0-9._-]`, a name longer than 128 characters, or more than 64 drivers in all, cannot be blanked safely, so the call is refused (fail closed: `GitFailed` with a clear message; a hook then fails open). A filter marked `required` makes a diff fail rather than run; that is expected;
  - `--work-tree=<repository root>`, so `core.worktree` cannot point Tenet's diffs outside the repository;
  - on diff-producing commands, `--no-ext-diff --no-textconv`, `--attr-source=<empty tree>` (the SHA-1 or SHA-256 empty tree, by the repository's object format), and pinned output: `--no-color`, `a/` and `b/` prefixes, `-U3` where patch ids are computed, `--no-renames`, `--diff-algorithm=myers`, `--inter-hunk-context=0` (so a `diff.interHunkContext` setting never merges hunks; DECISIONS P3-6 (u));
  - on diffs, `--ignore-submodules=all`; on `log` and `show`, `--submodule=short`, `--no-show-signature` and `--encoding=UTF-8`.

  Revisions come after `--end-of-options`. Patch ids are computed from the raw bytes of `git log -p` passed to `git patch-id --stable`, never decoded and re-encoded. Requires **git 2.45 or later** (`--no-lazy-fetch`; `--attr-source` needs 2.41). Tenet never runs a git command that triggers hooks. Hostile-repository tests prove that none of these routes runs code or opens a connection: fsmonitor, external diff (also in submodules), textconv, clean and process filters (from `.gitattributes`, `.git/info/attributes` and `core.attributesFile`), signature program, submodule filters, and lazy fetch with `core.sshCommand` (owner decisions 2026-11-25, from T1.9 and its security review).
- **Programs started by name** (R-SEC-9; owner decision 2026-12-13, DECISIONS G4-b). A program Tenet starts by a bare name (git; from T3.9 also `$EDITOR`) is looked up by `IExecutableLocator` in the folders `PATH` lists, in order, and started by the full path found, so the operating system never searches for it: Windows would look in the folder of `tenet` and the current folder first, and .NET on Unix in the current folder, which for hooks and verbs is the repository. An empty or relative PATH entry is skipped; a name holding a folder or drive is refused; on Windows only `<name>.exe` counts (no `PATHEXT`: a `.cmd` or `.bat` would run through `cmd.exe`); on Unix the file must be executable. The lookup is done once per object graph (once per hook process). A program not found is `ProcessStartFailed` before anything starts, the same failure as a missing git: `doctor` reports "git was not found", a hook fails open, a verb fails as for any failed git call (§4). ast-grep and the detached `tenet learn` are already started by full path (beside `tenet`, and `Environment.ProcessPath`).
- **Git output limits** (R-SEC-16; owner decision 2026-12-08, T1.19). Each git call has a standard-output limit, enforced by `IProcessRunner` (§6): `config -z --list` (the filter listing; DECISIONS CI-a) 1 MiB; `--version`, `config --get core.hooksPath` and `rev-parse` 64 KiB; `ls-files -z --stage` 1 MiB (the backtest reads it in pages of 1 MiB, §7.6); `log -z --name-only` 16 MiB; `log -p` (the input of `patch-id`) 64 MiB; `patch-id --stable` 1 MiB; `show` of one file 4 MiB (owner decision 2026-12-10, DECISIONS P2-6), and 1 MiB for the backtest, whose file versions go to ast-grep as a snippet; the backtest's history listing (`log --first-parent -z --name-only`, no patches) 16 MiB in all, read in pages, and its per-commit `diff -U0` 16 MiB, each over-limit case being recorded in the evidence and not a failure (§7.6; DECISIONS P3-6). Standard error: the first 64 KiB is kept. `diff` gets its limit in the task that adds its first caller. Output over a limit is a failed git call (`ProcessOutputTooLarge`), handled by §4: a hook fails open with a warning, `sync` exits 1, `doctor` reports a fail, an `init` or `uninstall` part is refused; the exceptions are a large commit's patch (§7.1) and a committed file over the `show` limit, which is skipped for silent corrections with a log line and is not a failure (§7.2).
- **What the size limits cover** (R-SEC-16; owner decision 2026-12-08, T1.19): environment variables (the user's own, bounded by the system), the database read through SQLite (Tenet's file, refused as §5.7 says) and Tenet's embedded migrations are not data Tenet does not own, and have no limit of their own. Nor do the embedded prompt files (owner decision 2026-12-10, DECISIONS P2-25).
- **LLM read limits** (R-SEC-16; owner decision 2026-12-10, DECISIONS P2-25): an LLM HTTP response body is read with a limit of 1 MiB, enforced while reading (for `anthropic`, a bounded read in the transport inside `LlmHttpClientFactory`, ARCHITECTURE §7; for the OpenAI client, a size-limiting `HttpMessageHandler` on the OpenAI client's transport); a body over the limit is an invalid output. The `SSL_CERT_FILE` bundle is read with a limit of 1 MiB (§5.1).
- **Rule files** are data only (§5.3). Tenet never loads repository-supplied ast-grep project config, custom language libraries or utility rules. Tenet always runs ast-grep with `--config` pointing at a config file of Tenet's own (no rule, utility or language directories), because ast-grep otherwise reads `sgconfig.yml` from the working directory (spike T0.7). That file is the fixed `tools/ast-grep/sgconfig.yml` (`ruleDirs: []`), committed beside the pinned binary and shipped beside it (T6.1); it is never written at run time, and the engine receives its path like the binary's, never from the repository (owner decision 2026-12-11, DECISIONS P3-2). From T3.3 the build and publish of `Tenet.Cli` copy the pinned binary of the RID being built and this file beside `tenet`, and the CLI takes both from the folder of the running executable (DECISIONS P3-3 d); T6.1 packs that folder into the release archives.
- **ast-grep read limits** (R-SEC-16; DECISIONS P3-2): standard output 16 MiB for every run; a snippet passed on standard input at most 1 MiB of UTF-8. Over the limit is `ProcessOutputTooLarge` (output) or `CheckEngineFailed` (snippet), handled by §4.
- **Rule messages** reach the model, so they are plain text, at most 500 characters, and always inside the fixed template of §4.3.
- **Hook commands.** Tenet writes only the fixed strings `tenet hook <tool> <event>`. `doctor` reports any entry carrying the Tenet marker that differs.
- **LLM calls** offer the model no tools and accept only the typed output of §9. Repository and transcript text is placed in delimited data sections (R-SEC-8).
- **No network** is used by `check`, hooks, `doctor`, `review` or any verb other than `learn`. There is no telemetry and no update check.

### 7.14 `tenet doctor` (FR-20)

Runs every `IDiagnostic` and prints `ok`, `warn` or `fail` with a one-line fix hint. Exit 0 when nothing fails, 1 otherwise. v1 checks:

- git found and version ≥ 2.45; inside a repository; `.tenet/` present;
- bundled ast-grep found, runs, and matches `tools/ast-grep/VERSION`;
- user config and repo config load; no forbidden key in repo config;
- LLM: provider set, key variable present (never printed), or learning reported as off;
- each expected hook entry present, unmodified, with a timeout; warn when both Cursor and Claude Code hooks would fire for the same edit;
- git hooks present in the hook manager actually in use;
- database opens, schema is current, WAL mode on;
- every rule file loads and every rule test passes (`rule-files` and `rule-tests`; DECISIONS P3-3 g: `rule-tests` fails on a failing, missing, orphan or unloadable test file, and with the engine's error when ast-grep cannot run; with no rule and no test file it is ok and ast-grep is not started; rule files that do not load are reported by `rule-files` only);
- rules with a local demotion or poor health.

Doctor rules (owner decisions 2026-11-26, T1.16-a … T1.16-i in DECISIONS.md):

- **When each check comes.** Phase 1 builds the checks whose parts exist: git found and ≥ 2.45, inside a repository, `.tenet/` present, user config and repo config load (forbidden key = fail), Claude Code hook entries, git hooks in the manager in use, database. The others are added in their own tasks: bundled ast-grep found/runs/matches `VERSION` (T3.2 engine, T6.1 binary beside `tenet`), LLM provider and key variable (T2.5), the Cursor + Claude Code double-fire warning (T4.8), rule files load and rule tests pass (T3.1, T3.3), local demotion and poor health (T4.10). The PreToolUse entry is checked once T4.7 adds it to the entry list `init` and `doctor` share. Outside a repository only git, repository and user config are checked.
- **git's version** is asked with every global option of §7.13 (`git -C … --no-lazy-fetch … --version`): a git older than 2.45 rejects `--no-lazy-fetch` and is reported as too old (`ErrorCode.GitTooOld`).
- **Status where the list above is silent:** no database yet = ok (created on first record); older schema = warn (upgraded on the next write); not WAL = warn; newer schema, unreadable file, a linked `.tenet`, `tenet.db`, `-wal`, `-shm` or `-journal` = fail, and so is everything the git-tracked check of §5.7 refuses (a tracked file in any letter case, a submodule or nested repository at `.tenet`, a file committed through an 8.3 short name, a short name that cannot be read; only database files that exist on disk are asked about); a `-wal`, `-shm` or `-journal` beside the database = warn "in use or not closed cleanly", and the database is not opened; missing user config = warn (learning off); a hooks path outside the repository = warn, not checked; husky not installed in the clone, or lefthook / pre-commit scripts missing from git's hooks folder = warn with the install command; an invalid repo config = the hook checks warn "not checked".
- **"Differs"** (§7.13): a JSON handler running Tenet's command that is not exactly what `init` writes, any other handler whose command contains `tenet hook` (reported by count, never echoed), any script line marked `# tenet` that is not exactly `init`'s line for that hook, any YAML line marked `# tenet` that is not one `init` writes. A missing entry or line is a fail with `tenet init` as the fix.
- **Hook position:** in a hook script (plain, `core.hooksPath`, husky) Tenet's line must be where `init` puts it, once, right after `#!` (at the top without one) or after husky 8's loader line; anywhere else (for example after `exit 0`) is a fail. In a lefthook or pre-commit config the position of Tenet's lines is not checked: the managers run commands by name, and a moved command still runs.
- **Output:** text is one line per check, `<ok|warn|fail> <name>: <message> Fix: <hint>`, plain text like `init`; JSON (`--format json`) is `{"checks": [{"name", "status", "message", "fix"}]}`, with `fix` null when the check is ok. Exit 0 when no check fails, 1 otherwise, 2 for a usage error, 3 for an internal failure (§4).
- **Repository text never reaches the terminal raw:** `doctor`, `init` and `uninstall` print every C0/C1 control character and DEL of a message as `\xHH`, and every format character (Unicode Cf: bidi overrides U+202A–202E and U+2066–2069, zero-width characters, U+FEFF) and U+2028 / U+2029 as `\u{XXXX}`. A duplicate JSON member name is not named.
- **Read only:** `doctor` writes nothing in the repository, the git directory or the user config. The database is opened only when no `-wal`, `-shm` or `-journal` file is beside it, read-only and `immutable=1` (a `file:` URI Tenet percent-encodes itself, so `%41` or `%2E%2E` in a folder name is never decoded), and its WAL mode is read from header bytes 18/19, so a hot WAL or journal is never applied. No temporary file is created (git gets `core.attributesFile=/dev/null`, §7.13). Files are read with the size limits of §7.11.

### 7.15 `tenet uninstall` (FR-20)

Removes every line and entry carrying the Tenet marker from tool hook configs and git hooks, and the managed block from AGENTS.md. It leaves `.tenet/rules/`, the repo config and the user config in place and says so. `--purge` also deletes `.tenet/tenet.db` and `.tenet/logs/`. Running `init` afterwards restores a working setup.

Uninstall rules (owner decisions 2026-11-26, T1.17 security review):

- It removes only the exact lines and entries `init` writes. A Tenet-looking entry that differs (edited, moved, a different timeout) is reported and kept.
- It cleans every hook setup that holds Tenet's exact line or entry (`.git/hooks`, husky, lefthook, the pre-commit framework, a `core.hooksPath` folder), not only the one in use now.
- In a `core.hooksPath` folder it never deletes a file: it removes Tenet's line and keeps the file, with a note. Each `installed.yml` flag maps to exactly one fixed path.
- `installed.yml` is refused when git tracks it, or when `.tenet` is a submodule or nested repository (a gitlink in the index or a `.tenet/.git`). Lines and entries are still removed; no file is deleted.
- In `.claude/settings.json`, the `hooks` object or an event list is removed only when its `installed.yml` flag says init created it (and it is empty after Tenet's entries are removed); otherwise it is kept, so an empty one the developer had before init comes back byte for byte.
- `--purge` deletes only Tenet's own files: `.tenet/tenet.db*`, `tenet-*.log` in `.tenet/logs/`, never through a link. A file git tracks (or that cannot be checked) is kept and reported, and nothing is purged when `.tenet` or `.tenet/logs` is a submodule or nested repository (a gitlink in the index, or a `.git` folder or file in it), even when `.tenet/logs` holds no log file; `.tenet/logs` is then kept as it is, empty or not. Uninstall then exits 1 (owner decisions 2026-11-26, 2026-12-08). At most 32 entries are read from `.tenet` and from `.tenet/logs` (the listing stops at the 33rd, as in §5.9); a folder with more is not purged at all, uninstall says so and exits 1 (owner decision 2026-12-08, T1.19).
- Files are read with the size limits of §7.11 and written as §5.7 says.
- Repository text in its report (paths, hook lines, entries, git errors) is printed escaped, as `doctor` and `init` print it (§7.14).
- When uninstall removes an item that an `installed.yml` flag records, it clears that flag, so a later uninstall removes only what the latest `init` created; a recorded item that is already missing has its flag cleared too (owner decisions 2026-11-26).
- The `.gitignore` entries, the `CLAUDE.md` include line and `installed.yml` are kept; `AGENTS.md` is never deleted.

### 7.16 Bypass guard (FR-21)

AI agents sometimes skip local hooks. When `hooks.bypass_guard` is on:

- The `pre-tool-use` hook inspects shell commands. A `git commit` with `--no-verify` or `-n`, or a `git push` with `--no-verify`, is denied with the message: `tenet: do not skip hooks. Fix the reported violations, or ask the developer.`
- A developer who must commit past a block-mode violation sets `TENET_BYPASS="<reason>"` for that command. The pre-commit hook then lets the commit through and records the affected violations as `bypassed` with the reason. An empty reason is not accepted.
- Bypasses count as false alarms in rule health (§7.12), because a rule that people keep bypassing is not working.
- CI is the backstop: it ignores `TENET_BYPASS`.

### 7.17 Rule from words (FR-22)

1. `tenet learn --rule "<statement>" [--bad <file>] [--good <file>]`. The statement is at most 500 characters; each example file is a snippet of at most `learning.max_correction_lines` lines and 4,000 characters (longer is refused, exit 2), never a whole source file. Both are redacted first. `--rule` cannot be combined with `--detach` and needs an interactive terminal (otherwise exit 2), because the developer must confirm. It is a `learn` run, so it is the only kind of run that may call the LLM (R-SEC-14) and counts against `llm.call_budget`.
2. Call C6 (strong) returns, from the statement and the given examples: `Language`, `FilesGlobs`, up to five `Invalid` snippets (code that breaks the rule) and up to five `Valid` snippets (code that follows it). Examples the developer gave are kept as they are.
3. The developer sees the examples and confirms them, edits them in `$EDITOR`, or cancels. No candidate or example is stored before this confirmation (the usage row of §9.1 is recorded, as for every call).
4. The confirmed examples are the candidate examples (§7.5). C3 runs on them for `Id`, `Summary`, `Rationale` and `Message`; `Language` and `FilesGlobs` come from C6 or the developer's edit, and C3's values for them are ignored. After the confirmation the confirmed `Language` and `FilesGlobs` are checked again as for C6 (a canonical ast-grep name, §5.3 globs); a confirmation that fails is refused like an incomplete one (exit 1, nothing stored) before C3 runs (DECISIONS P3-11 (t)). Then C4, the validation of §7.5 and the backtest of §7.6 run. The same model wrote the examples and the check, so validation proves less than for a learned rule; review marks the candidate (§7.7), and such rules do not count as "learned from real corrections" in Phase 7.
5. A candidate that passes is stored with origin `words` and is reviewed like any other (§7.7). On approval the rule file records `learned_from: [{kind: words, by: <git user.name>}]` and the rule test file is written from the confirmed examples.

Details (owner decision 2026-12-12, DECISIONS P3-11):

- **Split.** PLAN T3.11 builds C6, `IWordsRuleGenerator` and the run of `tenet learn --rule`, with the confirmation behind the `IExampleConfirmation` interface (Core), which tests script. PLAN T3.11b, after T3.9, adds the terminal dialogue (the interactive-terminal check, confirm, edit, cancel) and the edit in `$EDITOR` through T3.9's editor launcher (DECISIONS P3-9), and wires the run into `tenet learn --rule` (DECISIONS P3-11 (r)). C6's `Language` is not checked against the language of the developer's example files; this is an accepted limit (DECISIONS P3-11 (s)). Until T3.11b, `tenet learn --rule` prints `tenet: learn --rule needs its confirmation dialogue, which comes with PLAN T3.11b; nothing was sent.` and exits 2, before any LLM call.
- **Arguments.** `--bad` and `--good` are given at most once each; either without `--rule` is exit 2 (`--bad and --good need --rule.`), as is `--rule` with `--detach` (`--rule cannot be combined with --detach.`); DECISIONS P3-11 (q). The statement (not blank) and each example are checked against their limits after redaction (as for SEC-a). An example file is read with a 64 KiB cap, and a link is refused; a missing, unreadable or over-long file is exit 2.
- **Order.** The repository is found (exit 2 otherwise); the confirmation is opened (exit 2 when it is not available); `llm.provider: none` is checked (learning off, exit 0); the repository is opened and the arguments read; then the run takes the `learn` lease (a live lease held: `tenet: learn is already running in this repository.`, exit 0), calls C6, asks for confirmation, generates, backtests (C5 labels the current hits, §7.6) and stores. Every run that took the lease ends with the cost line (§9.1).
- **Words generator.** `IWordsRuleGenerator` (Core), implemented by `LlmWordsRuleGenerator` (Agent), shares `RuleValidationLadder`, C4 and the stored-field handling with the learned generator. It runs a words variant of C3 whose `Language` and `FilesGlobs` are not checked and are replaced by the confirmed ones. C3 and C4 get the sections `language`, `statement`, then `invalid_n` and `valid_n` (each kind numbered from 1, in the confirmed order); C4 also gets C3's output and, on a retry, the `failure` section, as in §7.5. Every confirmed example runs in validation and every one was shown to the model.
- **Results and exit codes.** Stored: `tenet: learn --rule: candidate <id> (<rule-id>) stored; review it with tenet review.`, exit 0. Cancelled: `tenet: learn --rule: cancelled; nothing stored.`, exit 0. Call budget used up at any step: `tenet: learn --rule: the LLM call budget was used up; nothing stored.`, exit 0. No rule after the last attempt, or C3's output refused three times: on stderr `tenet: learn --rule: no check could be written for this rule (<reason>); nothing stored.`, exit 1. C6's output refused three times, a timeout, a failed request, a git or check engine failure, a busy database, a lost lease, or a rule id held by another proposed candidate (`RuleIdInUse`): `tenet: learn failed: <reason>`, exit 1, nothing stored. Every printed text from the model or a file is escaped for the terminal.
- **Example sources.** The developer's `--bad` and `--good` examples, and any example the developer edits before confirming, are stored with source `developer`; the others with source `llm`.

### 7.18 Day-one rules from history (FR-23)

1. `tenet sync --history` does a normal sync, then also:
   - reads the Claude Code transcripts that already exist for this repository (the folders `<claude>/projects/<encoded path>` whose encoded path is the repository root or a folder inside it, where `<claude>` is `CLAUDE_CONFIG_DIR` or else `~/.claude`, through `IClaudeHome`; a transcript is ingested only when its recorded `cwd` is inside the repository root; the encoded folder name can also match a sibling folder such as `repo-old`, so the transcript's leading lines are read, up to the first one that carries a `cwd`, to check it before the transcript is skipped, and no other file under the Claude folder is opened), from offset 0, with the capture rules of §7.1. Sessions already stored continue from their stored offset;
   - records the commits of the last `learning.history_days` days through `IGitClient` (§7.1 commits).

   Details (owner decisions 2026-12-10, DECISIONS P2-12 and P2-12a):
   - **Encoded path.** Every character of the repository root outside `[A-Za-z0-9]` becomes `-` (`D:\tenet` → `D--tenet`). A folder is accepted when its name equals the encoded root, or starts with it followed by `-`. Then the `cwd` check above applies, comparing case-insensitively on Windows and macOS.
   - **Finding the `cwd`** (P2-12a). A real transcript starts with bookkeeping lines that carry no `cwd`, so lines are read from the start up to the first one whose JSON object has a string `cwd`, at most 64 lines and 1 MiB per transcript (R-SEC-16). That `cwd` must be fully qualified and be the repository root or lie inside it. When no line within the limit has a `cwd`, the transcript is skipped with a log line. Only transcript files (`*.jsonl` directly in a matching folder) are opened, read-only.
   - **Source of AI edits** (P2-12a). A session the history import registers is read from offset 0 and its AI edits are stored with `source = history`; a session already stored is brought up to date by the normal sync and keeps `live`. Accepted known behaviour (P2-12b): when a history import fails partway through a session it newly registered (for example the database stays locked), the next sync finds that session stored and reads the rest of it as `live`.
   - **Session times** (P2-12b). A session the history import registers is stored with status `ended`. Its `started_at` is the transcript's first timestamp: the first top-level string `timestamp` among the lines read for the `cwd` check (up to and including the `cwd` line), parsed as the transcript parser parses event times (ISO 8601, UTC assumed). When none of those lines has one, `started_at` is the import time. The session is registered as `ended` before its lines are read, so `ended_at` is the import time. A first timestamp later than the import time is replaced by the import time (owner, 2026-12-10, P2-12b), so a session never starts after it ended.
   - **Listing limits** (R-SEC-16): at most 10,000 entries are read from `<claude>/projects/` and at most 10,000 transcript files from each matching folder; past that, the listing stops with a log line. Each transcript is read with the per-ingest-call limit of §7.1 step 4, and `sync` repeats batches.
   - **Commits by date.** `IGitClient.LogAsync` gains a `since` bound: an absolute UTC instant computed from `IClock` (never git's relative dates, which read the machine clock), passed as `--since=<ISO 8601>`. There is no count cap beyond the 16 MiB and 64 MiB output limits and the per-commit fallback of §7.1 and §7.13.
2. Transcripts are opened read-only (R-SEC-5) and everything is redacted before storage (R-SEC-1). No network is used.
3. Silent corrections (§7.2) are then found for those commits wherever AI edits recorded before the commit exist; chat corrections (§7.3) come from the history transcripts when `tenet learn` runs.
4. `tenet init` ends by offering `tenet sync --history` (no network) and, when an LLM provider is set, printing the `tenet learn` command for the developer to run; `init` itself never opens a network connection (R-SEC-14). The independence rule (§7.4) and approval (§7.7) are unchanged, so a day-one rule still needs three independent corrections.
5. History import is best effort: transcripts the AI tool already deleted are simply missing (§7.1). AI edits read from history are stored with `source = history`; the scorecard does not count them (§7.21).

### 7.19 Auto-fix (FR-24)

1. Call C4 may return a `Fix` with the rule: an ast-grep `fix` template, plain text, at most 2,000 characters. The rule file stores it as `check.fix` (§5.3).
2. **Fix validation**, run after the four steps of §7.5: Tenet applies the fix to each correction's "before" code (or each `Invalid` example), in a temporary copy outside the repository, using ast-grep with Tenet's own config (§7.13). Every result must: parse with no error nodes; equal, after normalising whitespace, that correction's "after" text (learned rule) or a valid example of the candidate (§7.5; rule from words or imported rule); no longer be hit by the rule; and not be hit by any approved rule (the conflict check of §7.7). So a fix that deletes or garbles the code fails. Inside `tenet learn` a failed fix is retried within `learning.max_generation_attempts`; after that the rule is kept without a fix and the reason is recorded in the candidate (`fix_rejected_reason`).
3. Rule tests (§5.4) also check the fix: for every `invalid` case, the fixed code must not be hit.
4. The failure message (§4.3) shows the concrete replacement for the hit under the rule's message, as plain text inside the fixed template, at most 5 lines and 300 characters (longer fixes end with `…`).
5. `tenet fix [--files <path>…] [--rule <id>] [--dry-run]` finds the hits like `tenet check --changed` (or in the given files) and applies the fixes of rules whose effective mode (after any demotion) is `warn` or `block` to the working tree, then prints a summary of the changed lines. `--dry-run` prints the changes and writes nothing. Tenet computes the new text itself from ast-grep's JSON output (each hit's `replacement` and byte range) and writes the file; ast-grep's own update mode is never used. A file outside the repository root, or one that is a symbolic link, junction or other reparse point, is skipped with a warning. Hits found by `tenet fix` are not stored as violations. No hook and no CI run ever applies a fix. Exit codes: 0 done (or nothing to fix), 1 a fix could not be applied, 2 usage.

Details of steps 1–3 (T3.12, agent's choices approved by the owner on 2026-12-12, DECISIONS P3-12):

- **C4's `Fix`.** `null` means no fix; any string, the empty string included, is a fix and is validated. A fix over 2,000 characters is invalid output (R-LLM-2). The reply is redacted before it is read (§9.1), so the fix validated is the redacted one; a fix that would change when redacted on its own is refused ("the fix changes under secret redaction").
- **`IFixApplier.ApplyToSnippetAsync(rule, fix, snippet)`** → `Result<string>`: one `ast-grep scan` on standard input with Tenet's config, the rule written as in DECISIONS P3-2 d plus `fix` as one more JSON string; Tenet splices each hit's `replacement` into the snippet by its `replacementOffsets` (UTF-8 byte range). A replacement that starts inside an earlier one (a match nested in another) is left out, and of several replacements of the same range only the first is made. A snippet with a lone surrogate (no UTF-8 form) is `CheckEngineFailed` before ast-grep starts. A range outside the snippet or inside a UTF-8 character, or a line that is not a replacement of the rule, is `CheckEngineFailed`; exit 8 (a fix with an undefined meta variable) is `RuleInvalid`; the snippet limit is 1 MiB and the whole command line must fit the 24,000-character budget (DECISIONS P3-2 c, h), else `RuleInvalid`. The "temporary copy outside the repository" of step 2 is this in-memory snippet: no file is written. Applying fixes to files is T4.15.
- **Order of the fix validation**, after the rule passed §7.5 step 2: the fix text passes the §5.3 rules for `check.fix` (`ICandidateRuleParser` with the fix); every correction whose `before` is validated (not over 1 MiB) must have an `after`, else the fix is refused ("its correction has no after code"); then, per correction, those the model saw first: apply the fix; compare with the `after`, whitespace normalised as every run of whitespace (`char.IsWhiteSpace`) becoming one space and both ends trimmed; refuse a result over 1 MiB; parse check: Tenet's own rule `{kind: ERROR}` in the rule's language through `ICheckEngine.RunOnSnippetAsync` must not hit; the rule must not hit; finally one `IRuleConflictChecker.FindAsync(language, fixed results)` (redacted) must find nothing.
- **Reasons** are Tenet's own fixed sentences naming an example by its label only when the model saw it (DECISIONS P3-5): "The fix is not valid check.fix text: <the §5.3 parser's message>", "The fix cannot be checked against before_1: its correction has no after code.", "The fix does not turn before_1 into after_1." (for an example the model did not see: "The fix does not turn an example not shown to you into its corrected code."), "The fix makes before_1 too large to check.", "The fix turns before_1 into code that does not parse.", "The rule still matches before_1 after the fix.", "An approved rule matches before_1 after the fix." (never the rule's id), "ast-grep did not accept the fix." (never ast-grep's message). The retry's `failure` section reads `Attempt <n> failed: The rule passed every check, but its fix was refused: <reason>`.
- **Retries.** A rule that passes with a valid fix, or with no fix, ends generation. A rule that passes while its fix fails is kept and the next attempt is made; after the last attempt the latest such rule is returned without a fix and with `fix_rejected_reason` (the reason, redacted), and the cluster is not closed. A later rule that fails §7.5 does not replace it. Any failure of the engine, the fix applier or the conflict check other than a refusal (`RuleInvalid` of the fix) stops generation and leaves the cluster proposed (DECISIONS P3-5 g, P3-8 e).
- **Rule tests** (step 3): the fix is applied only to an `invalid` case the rule hits; a hit after the fix is the problem `invalid case <n> is still hit after its fix`; fixed code over 1 MiB is the problem `invalid case <n> is too large to check after its fix`; a fix the engine rejects is the problem `the check engine rejects the fix: <message>` (developer-facing, like a rejected rule).

### 7.20 Shared rule packs (FR-25)

1. `tenet rule export <rule-id>… --out <file>` writes a rule pack (§5.8) to the path the developer names (a link there is refused; R-SEC-6): for each approved rule its `id`, `summary`, `rationale`, `check` (including `fix`), `message` and its test cases. It leaves out `mode`, `approved_by`, `approved_at`, `backtest` and `learned_from`, which belong to the exporting repository.
2. `tenet rule import <file>` reads a pack chosen by the developer. The pack is untrusted data (FR-19): it is read with a size cap of 1 MiB and the nesting limit of §5.2, every rule must pass the rule-file checks of §5.3 and the pack limits of §5.8, and unknown keys are refused. Import makes **no network connection and no LLM call** (R-SEC-14).
3. Each imported rule becomes a **candidate** with origin `imported`, never a rule file. Its test cases are its candidate examples (§7.5). Import runs the validation of §7.5 step 2 and the fix validation of §7.19 once, without retry, then the backtest of §7.6 without C5. A rule that fails validation is refused and no candidate is stored for it; a fix that fails is dropped and the candidate keeps the reason. The conflict check of §7.7 runs at approval.
4. A rule id that already exists here gets a numbered suffix in the candidate, shown in review. The pack name and the source rule id are stored in the candidate (`source_pack`, `source_rule`).
5. Every refused rule is listed with its reason (values are never echoed). Exit codes: 0 when at least one candidate was stored, 1 when none was, 2 for a pack that cannot be read at all (too large, not YAML, unknown keys at the top level). On approval the rule file records `learned_from: [{kind: imported, pack: <pack name>, source_rule: <original id>}]`.

Details (owner decision 2026-12-14, DECISIONS P3-13):

- **Export.** The pack `name` is the `--out` file name without its extension. `--out` is resolved against the working folder and may be outside the repository; an existing file is replaced by a whole-file write (§5.7); its folder is not created. Export is all or nothing: a repeated id counts once, the rules are written in ordinal id order, every mode is exported (`off` included), and `exported_at` is today's UTC date. Every text, glob and test case is redacted (§8) again; a rule object that would change under redaction is refused. A rule whose test file has no `valid` case is written, with a warning on stderr, because import refuses it. Exit codes: 0 the pack was written; 1, nothing written, for an unknown id, a rule file or test file that is missing or does not load, a pack over 1 MiB, an `--out` that is a link, or a failed write; 2 for a usage error (an id that is not a slug, no ids, no `--out`, a pack name that is not a slug); 3 internal failure.
- **Import, per rule, in pack order:** a rule with a problem of §5.8 is refused; every rule whose `id` appears more than once in the pack is refused; a rule with no `valid` case is refused (a candidate needs a valid example, DECISIONS P3-4 e). The rule's fields and cases are redacted first, and a rule object that changes under redaction is refused. Then the validation of §7.5 step 2 with the cases as examples, named `invalid case <n>` and `valid case <n>`; then, when the rule has a `fix`, the fix validation of §7.19 step 2, where each fixed invalid case must equal, after whitespace normalisation, any one of the rule's valid cases ("The fix does not turn invalid case <n> into a valid case."); then the backtest.
- **Ids taken here** (step 4): the loaded rule files, the valid `<id>.yml` names of rule files that do not load, every proposed candidate and the ids given earlier in the same import; the suffix is chosen as in `tenet learn` (DECISIONS P3-7 c). A rules folder that cannot be read (a link, more than 500 files) is exit 2 and nothing is stored.
- **Failures.** A pack that cannot be read (§5.8: too large, a link, not UTF-8, not YAML, a top-level problem, more than 500 rules), a missing pack file, an invalid repo config and a linked, tracked or newer database are exit 2, before anything is stored. A check engine, git or backtest failure, or a busy database, stops the import with exit 3; candidates already stored stay (each is stored in its own transaction).
- **Output** (stdout, repository and pack text escaped as in §7.14): `tenet rule import: rule <n> (<id>): stored as candidate <candidate-id> (<rule-id>).`, followed, when its fix was dropped, by `tenet rule import: rule <n> (<id>): its fix was dropped: <reason>`; `tenet rule import: rule <n> (<id>): refused: <reason>` (the ` (<id>)` part only when the id is a slug); then `tenet rule import: <k> candidate(s) stored from pack <name>, <m> rule(s) refused.` Text output only.

### 7.21 Model scorecard (FR-26)

`tenet profiles --scorecard [--format text|json]` reports, over the last `rules.health_window_days` days, for each model with a known name:

- **AI edits:** edits captured live by the hooks (`ai_edits.source = live`; edits read by `--history` are not counted). Per rule, only edits to files the rule's globs match, made after the rule's `approved_at`.
- **Breaks:** violations counted as breaks by §7.9, in total and per rule.
- **Rates:** breaks per 100 AI edits with a 95 % interval (the exact Poisson interval on the break count), always next to the counts behind them.

A model with fewer than 50 AI edits in the window is listed as "not enough data" and left out of every comparison. The scorecard says a model breaks rules less often than another only when both have at least 50 AI edits and their intervals do not overlap; otherwise it says the difference is not clear. It never ranks models as better overall, because models are often used for different tasks, and the output says so. No LLM is used.

### 7.22 Pre-edit warnings (FR-27)

1. When `hooks.pre_edit_warnings` is on, the `pre-tool-use` hook for an edit tool (`Edit`, `Write`) makes the target path repo-relative and finds the rules in effective `warn` or `block` mode whose `files` globs match it.
2. If there are any, it returns a short note to the model in `hookSpecificOutput.additionalContext` and **no** `permissionDecision`, so Claude Code's own permission handling is unchanged: `tenet: rules for <file>: [<id>] <summary>; …`, at most 10 rules and 2,000 characters (R-SEC-12). With no matching rule it returns nothing.
3. No check runs, nothing is written to the database, and the hook stays inside the start-up budget of §3.3. On any error it exits 0 with empty output (fail open).
4. **[verify] in T4.16** (added after Gate 0): that `additionalContext` returned from PreToolUse reaches the model is confirmed against the Claude Code hooks reference and a live payload before T4.16 is built. If it does not, the owner is asked (S-11). Tenet never returns `allow` to carry the note: that would skip the user's permission prompt. Cursor gets the note in T4.16 only if the T4.8 capture shows a channel that reaches the model without a permission decision.

---

## 8. Redaction (FR-15)

`Redactor` (`Redacted<string> Redact(string)`) replaces each match with `[REDACTED:<kind>]`. Redaction runs before storage, before logging and before any LLM request (R-SEC-1), and before rule test cases are written. Each built-in kind has a test with a positive and a negative sample.

**Kinds** (the marker text is part of stored data and committed rule test files, so these names are fixed): `anthropic-key`, `openai-key`, `google-key`, `aws-key`, `github-token`, `slack-token` (including Slack webhook URLs), `stripe-key` (including `whsec_` webhook secrets), `bearer-token`, `auth-header` (`Authorization: Basic|token …`, `x-api-key:`), `jwt`, `private-key` (PEM, OpenSSH, PGP blocks), `connection-string`, `assignment`, `env-value`, and `extra` for patterns from `redaction.extra_patterns`.

**Rules for the generic kinds** (owner decisions, 2026-11-25; DECISIONS.md P3):

- `assignment`: a secret-ish name (`password`, `passwd`, `pwd`, `pass`, `secret`, `token`, `api_key`, `auth`, `private_key`, `client_secret`, also inside longer names such as `aws_secret_access_key`) followed by `=`, `:=`, or `:` with a **quoted** value, or `:` when the name starts a line (YAML). TypeScript types and object members with identifiers (`password?: string`, `{ token: newToken }`) are kept.
- Command-line flags (`--password=…`, `-p=…`) and query strings (`?token=…&`) are always redacted.
- `env-value`: an `UPPER_KEY=value` line (with optional `export`, quotes, spaces, or a diff `+`/`-`) only when a `_`-separated part of the key is a secret word (KEY, SECRET, TOKEN, PASSWORD, PASSWD, PASS, PWD, CREDENTIAL(S), AUTH, PRIVATE, CERT, SIGNATURE, SALT). `MAX_RETRIES=3` and `NODE_ENV=production` are kept.
- A quoted value without its closing quote is redacted to the end of the line; a `BEGIN … PRIVATE KEY` block without its END line is redacted to the end of the text. URL passwords are redacted up to 128 characters.
- **Accepted residual risk (owner, 2026-11-25; DECISIONS.md P4):** in code, an unquoted value after `=` that is a plain word of up to 15 letters without digits (e.g. `password = correcthorse`), an identifier, a member access, a call, `null`/`None`/`true`/`false`, or a `$VAR`/`${VAR}` reference is kept, so code like `token = refreshToken` stays readable in correction diffs. Quoted values, flags, query strings and `.env` lines are always redacted.
- Every built-in pattern runs in linear time; a test runs hostile inputs of 50 KB and 400 KB against each and requires the 400 KB text to cost at most 22 times the CPU time of the 50 KB text (linear is about 8, quadratic about 64). No absolute time is tested, because the same work costs more than twice the CPU time on a busy machine (owner decision 2026-11-27); the hook budget on 400 KB of hostile text is checked separately in a Release build (PLAN.md T1.19). Extra patterns are compiled with the linear-time engine (`RegexOptions.NonBacktracking`) and checked when the config loads (§5.2).

---

## 9. LLM calls

Only in `Tenet.Agent` (R-LLM-1). Each call has one prompt file and one typed, validated output record. **No call offers the model tools or functions**; the only accepted reply is the typed record.

| Id | Call | Tier | Input (all redacted) | Output record |
|---|---|---|---|---|
| C1 | Is this message a correction? | small | The user message; the most recent AI edit before it, cut to its first `learning.max_correction_lines` lines and 4,000 characters (for a `Write`, only that cut, never the whole file) | `IsCorrection`, `RuleStatement?` (one line, at most 300 characters), `Confidence` (a finite number from 0 to 1; §7.3); JSON names `isCorrection`, `ruleStatement`, `confidence`; at most 256 output tokens (DECISIONS P2-30) |
| C2 | State and cluster a correction | small | The correction's `before` and `after`, cut as for C1 (DECISIONS P2-31); for a chat correction, its C1 statement; the statements of open and proposed clusters (§7.4) | `RuleStatement`, `ClusterId?` (null = new; else one of the ids shown) |
| C3 | Infer the rule | strong | The cluster's correction diffs, or the statement and confirmed examples of a rule from words (§7.17). For a cluster (DECISIONS P3-5): its canonical language and its rule statement, then for at most 10 of its corrections, oldest first, a chat correction's C1 statement, `before` and `after` (`after` left out when null), each cut as for C1, no file path. For a rule from words (DECISIONS P3-11): the confirmed language, the statement and every confirmed example as `invalid_n` and `valid_n` | `Id` (a rule id), `Summary` (one line, ≤ 200), `Rationale` (≤ 1,000), `Language` (the cluster's; for a rule from words not checked, and replaced with `FilesGlobs` by the confirmed values), `FilesGlobs` (1–50 §5.3 globs), `Message` (≤ 500), each checked by the §5.3 text rules on the redacted value; effort `medium`, at most 1,024 output tokens |
| C4 | Write the ast-grep rule | strong | C3's output; the diffs or examples (as for C3); on retry, a `failure` section with only Tenet's own reason for the last failure (DECISIONS P3-5) | `RuleObject` (YAML text, not empty, ≤ 12,000 characters), `Fix?` (§7.19: null or a fix template of at most 2,000 characters; the prompt asks for it, T3.12); effort `medium` on the first attempt, `high` on every retry; at most 2,048 output tokens |
| C5 | Judge a borderline backtest hit | small | The rule summary; the hit's line ±5 lines of its file in the working tree, cut to 4,000 characters (§7.6) | `LikelyReal` (bool), `Reason` (one line, at most 200 characters); JSON names `likelyReal`, `reason`; at most 256 output tokens (DECISIONS P3-6) |
| C6 | Examples for a stated rule | strong | The developer's statement; the examples the developer gave (§7.17), in the sections `statement`, `developer_invalid` and `developer_valid` | `Language` (a canonical ast-grep name, §5.3), `FilesGlobs` (1–50 §5.3 globs), `Invalid[]`, `Valid[]` (at most 5 each; each not blank and within the example-file limits of §7.17, checked on the redacted value; with the developer's examples at least one invalid and one valid in all); effort `medium`, at most 2,048 output tokens (DECISIONS P3-11) |

Transcript, commit and code text is always placed in a delimited data section of the prompt, never as instructions (R-SEC-8). The delimiter is a fixed tag; before insertion, any occurrence of the opening or closing tag inside the data is escaped (for example `<` → `&lt;` in tag-like sequences). Tag-like detection also covers Unicode look-alikes: the fullwidth and small less-than signs (U+FF1C, U+FE64) are escaped like `<`, format characters (category Cf, such as zero-width spaces) count as spaces, and the tag name is compared after an NFKC fold and a fold of Cyrillic and Greek letters that look like `data` (DECISIONS P2-27). The escaping is deterministic, so the result cache and the stable prefix still work (R-CODE-12), and a test uses a hostile fixture (owner decision 2026-12-10, DECISIONS P2-17). The input cuts of C1 and C2 follow DECISIONS P2-14. Each call has a timeout and counts against `llm.call_budget`. With `llm.provider: none`, `tenet learn` reports that learning is off and exits 0.

**`tenet learn` exit codes** (owner decision 2026-12-10, DECISIONS P2-23): 0 done, including a run stopped because `llm.call_budget` was reached (a clean stop, R-LLM-6) and `provider: none`; 1 an LLM or git call failed or the database stayed locked (the work done so far is kept); 2 usage or config error, including a database refused as tracked, linked or inside a submodule or nested repository (§5.7), as in `tenet sync` (owner decision 2026-12-12, DECISIONS G3-a); 3 internal failure.

**One `learn` at a time** (owner decision 2026-12-10, DECISIONS P2-22). After the `llm.provider: none` check and before anything else, `tenet learn` takes the lease row `learn` in the `leases` table (added by T2.8's migration) in one short `BEGIN IMMEDIATE` transaction. A lease expires 15 minutes after it was taken or last renewed; the running `learn` renews it after each LLM call and each stored batch, and deletes it when it ends. A lease past its expiry is stale and is taken over. When a live lease is held, a second `learn` exits 0 at once with a log line. No lock file is used. The holder is a new GUID per run; renewal happens in decorators over the usage store and the commit scan store, and a renewal that finds another holder (the lease was taken over as stale) stops the run with exit 1 (owner decision 2026-12-11, DECISIONS P2-32).

**Run order and output** (owner decision 2026-12-11, DECISIONS P2-32). `tenet learn` checks `llm.provider: none` first (`tenet: learning is off (llm.provider: none in your user config).`, exit 0; no user config at all counts as `none`, while one that exists but is invalid is a config error, exit 2); then it takes the lease (a live lease held: `tenet: learn is already running in this repository.`, exit 0); then it runs the silent detector (§7.2), the chat detector (§7.3) and clustering (§7.4), in that order. The call budget used up stops the run at once, with no later step (exit 0); a timeout, a failed request, a git failure, a busy database or a lost lease stops it (exit 1, work kept); corrections refused by C2 let clustering finish, then the run exits 1 with `tenet: learn failed: <r> correction(s) could not be clustered (invalid model output); they are tried again next run.` on stderr. A run that did not fail (one stopped at the call budget included) prints `tenet: learn: <s> silent and <c> chat correction(s) found; <k> clustered, <p> cluster(s) proposed.`; every run that took the lease ends with the cost line (§9.1). `tenet learn --detach` only checks that `.tenet/` exists (exit 2 otherwise), starts `tenet learn` in the background (§6, `IProcessRunner` row), prints `tenet: learn started in the background; see .tenet/logs/.` and exits 0; a start that fails is exit 1. A background run's output reaches no one: it writes its summary, cost line, "already running" and every failure to `.tenet/logs/` (a failure before the repository is opened through a logger made for that line, with the repository's redaction patterns when its config loads and the built-in ones otherwise); "learning is off" is not logged.

**Rule generation in `learn`** (owner decision 2026-12-12, DECISIONS P3-7). After clustering, `tenet learn` takes every proposed cluster that has no candidate, including clusters proposed by earlier runs, oldest first by cluster id, and runs the chain for one cluster at a time: generate and validate (§7.5) → backtest (§7.6) → C5 labels (§7.6) → store the candidate as `proposed`, with the evidence JSON as `backtest_json` and no fix (T3.12 adds it). A run stopped by the call budget during clustering runs no generation; corrections refused by C2 do not stop it. A cluster closed as `not_expressible` is counted and the run goes on. A cluster with no invalid example (`NoInvalidExample`, §7.5) is logged and skipped; it stays proposed. The call budget used up during generation stops the run cleanly (exit 0); used up during C5 labelling, the candidate is stored with the rest of its hits unlabelled. Any other failure of generation, backtest, labelling or storing stops the run (exit 1); the candidates already stored are kept. **Rule id:** when a generated rule id is already used by a rule file in `.tenet/rules/` (one that loads, or a `<id>.yml` that does not) or by a proposed candidate, Tenet makes it unique itself by adding `-2`, `-3`, … (the first free one), cutting the base, and any dash it then ends with, so the id stays within 64 characters; the LLM is not asked again. A failure of the rules folder itself (§5.3) stops the run. **Lease:** it is also renewed before each cluster's backtest and after each stored candidate (a decorator over `IRuleCandidateStore`, as for P2-32 (f)). **Conflict check:** `learn` does not run the conflict check of §7.7; `tenet review` runs it before approval. **Output:** a run that did not fail prints, after its summary line and before the cost line, `tenet: learn: <g> candidate(s) proposed, <n> cluster(s) closed as not expressible.`, which is also logged; a skipped cluster is only logged.

### 9.1 Keeping cost low

Approved by the owner on 2026-11-25 (the minimum set of `docs/proposals/llm-cost-pipeline.md`). Every item runs before or around a call; none changes what a call returns.

1. **C1 pre-filter.** Plain code drops a user message before C1 when it cannot be a correction: it does not follow an AI edit in the same session; it is a slash command or tool output; it is only an approval or a go-ahead (`ok`, `thanks`, `yes`, `continue`, `go on` and similar, compared case-insensitively after trimming punctuation); or it is longer than 4,000 characters (pasted content). In doubt, the message is kept: the filter must never drop a real correction from the FR-5 fixtures. Exact lists (owner decision 2026-12-11, DECISIONS P2-30): an approval is, after trimming whitespace and punctuation (Unicode P*) at both ends and lower-casing invariantly, exactly one of `ok`, `okay`, `k`, `yes`, `yep`, `yeah`, `y`, `sure`, `thanks`, `thank you`, `thx`, `ty`, `continue`, `go on`, `go ahead`, `proceed`, `next`, `lgtm`, `looks good`, `good`, `great`, `perfect`, `nice`, `cool`, `done`. A slash command or tool output is a trimmed message that starts with `<command-name>`, `<command-message>`, `<local-command-stdout>`, `<bash-input>`, `<bash-stdout>` or `<bash-stderr>`, or whose first word is `/` followed by a letter with no second `/` in that word (so `/usr/lib` is kept). A message that starts with `[Request interrupted by user` is generated text and is dropped. The 4,000-character limit counts the stored, redacted text in UTF-16 code units. A message whose most recent AI edit is to a file with no ast-grep language (§7.2 "Stored values") is dropped too, since it could never become a rule.
2. **Result cache.** Before any call, Tenet looks up `llm_results` by call id, prompt file version, model and SHA-256 of the redacted input. A hit returns the stored, already validated output and makes no request. Only validated outputs are stored. A stored output that no longer passes the call's validation is deleted, and the call is made as on a miss (DECISIONS P2-27). The prompt file version (`prompt_version`) is the SHA-256 of the embedded prompt file's bytes, so it changes with any edit of the file (owner decision 2026-12-10, DECISIONS P2-13).
3. **Usage record.** Every call, and every cache hit, adds an `llm_usage` row with the token counts the provider reports (input, cache read, cache write, output), latency and outcome. `tenet learn` ends with one line: calls made, calls answered from the cache, and tokens by kind (input, cache read, cache write, output): `tenet: LLM usage: <n> call(s) made, <m> answered from the cache; tokens: <i> input, <r> cache read, <w> cache write, <o> output.` "Calls made" counts every usage row not answered from the cache, so an invalid-output retry counts. The line is the last line on stdout of every run that took the lease, whatever its exit code, and is also logged (owner decision 2026-12-11, DECISIONS P2-32).
4. **Stable prefix first.** Each prompt file puts the fixed instructions and output schema first, then the slowly changing part (open and proposed cluster statements for C2), then the per-item data in its delimited section. With Anthropic the fixed part carries a cache breakpoint; OpenAI-compatible providers cache prefixes on their own.
5. **Effort escalation.** Where the provider supports effort, small-model calls (C1, C2, C5) run at `low`. The first C4 attempt runs at a lower effort than retries: a retry after a validation failure (§7.5) raises it one step (`medium` on the first attempt, `high` on every retry, never `xhigh`; C3 runs at `medium`; DECISIONS P3-5). Effort is sent only for `anthropic` and `openai`, and only when the model accepts it: on a "parameter not supported" 400 response the request is retried once without effort, counted as the same call, and the result is remembered for the rest of the run (owner decision 2026-12-10, DECISIONS P2-18).

**One call runner** (owner decision 2026-12-10, DECISIONS P2-19). The cache and the usage record are not `IChatClient` decorators, because the cache key needs the call id and prompt version, which `IChatClient` does not carry. One `LlmCallRunner` in `Tenet.Agent/Llm` performs, for each call: cache lookup → budget → request → validate → store → usage row. No new pattern. A cache hit does not count against `llm.call_budget`. Transient HTTP failures (429 and 5xx) are retried at most 2 times with backoff and count as one call; these retries are separate from R-LLM-2's "invalid output retried at most twice".

---

## 10. Acceptance

A requirement is met when its tests (named `FRnn_…`, R-TEST-2) pass and its row here holds:

| FR | Accepted when |
|---|---|
| FR-1, FR-2 | A fixture Claude Code transcript fed through the hook in three chunks yields the same events and AI edits as one full read; no duplicates; a missing or lagging transcript causes no error |
| FR-3 | A transcript with unknown fields, an unknown event kind and one corrupt line is ingested with warnings and exit 0 |
| FR-4 | Fixture repos prove each noise filter: formatting-only, identical, AI-authored, oversized and amended commits yield no correction; a real human change yields exactly one |
| FR-5, FR-6 | With a scripted fake LLM, three matching corrections from three sessions form one cluster and trigger one proposal; three from one session (also from three commits of that session's AI edits) do not; two do not |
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
| FR-18 | Approval writes a test file from the candidate examples; `tenet rule test` fails when the rule is edited to stop matching an `invalid` case; a rule cannot be saved with failing tests |
| FR-19 | A repo config with an `llm` section is rejected; a fixture repo whose git config sets `core.fsmonitor`, an external diff and a textconv to a marker script runs none of them during any Tenet verb; a rule file with a custom language or an unknown key is not loaded; no LLM request offers tools; `check` and hooks open no network connection |
| FR-20 | `doctor` reports each broken fixture (missing ast-grep, edited hook entry, failing rule test, forbidden config key) with a fix hint; `uninstall` restores hook configs and git hooks byte-for-byte to their pre-`init` state |
| FR-21 | The pre-tool-use hook denies `git commit --no-verify`, `git commit -n` and `git push --no-verify` and allows a normal commit; `TENET_BYPASS` with a reason records `bypassed`; without a reason it is refused; CI ignores it |
| FR-22 | With a scripted fake LLM, `tenet learn --rule` writes examples, waits for confirmation, and a confirmed statement becomes a candidate that passes validation, backtest and approval like a learned rule; no candidate is stored before confirmation; `--rule` without a terminal or with `--detach` exits 2; an example file over the line cap is refused; nothing is enforced before approval |
| FR-23 | On a fixture home folder and repository, `tenet sync --history` ingests only the transcripts of that repository and the commits inside `learning.history_days`; a second run stores nothing new; three independent historical corrections produce one proposal, fewer produce none |
| FR-24 | A generated fix that leaves a hit, deletes the code, or does not give the correction's "after" text is rejected and the rule is kept without it; the message shows the concrete replacement, never `$` variables; an accepted fix appears in the failure message within its cap; `tenet fix --dry-run` writes nothing; `tenet fix` changes only files inside the repository and skips links; no hook or CI run changes a file |
| FR-25 | Export then import round-trips a rule into a candidate (never a rule file); a hostile pack (unknown key, custom language, oversized, deep nesting, long message) is refused without echoing values; a rule id that is not a slug (e.g. `../x`) is refused; import opens no network connection and makes no LLM call; an imported rule needs approval and a passing conflict check |
| FR-26 | On a fixture database the scorecard's breaks per 100 AI edits equal the expected values; a model under 50 AI edits is marked "not enough data" and is left out of comparisons; edits read by `--history` are not counted; overlapping intervals give "not clear" |
| FR-27 | An edit to a file matched by a `warn` rule gets the note in `additionalContext` and no permission decision; a file with no rules gets no output; `off` and `shadow` rules are never listed; the hook stays within the start-up budget; an error gives exit 0 and empty output |
