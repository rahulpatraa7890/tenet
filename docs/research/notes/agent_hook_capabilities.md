# Agent hook, extension and transcript capabilities (state of late November 2026)

Research date: 2026-11-25. All findings are from pages fetched on that date. "Not confirmed" means the official page I read was silent or I could not reach an official page. Pages were read through a summarising fetch tool, so field names are as reported by that tool; spot-check any field before coding against it.

Summary matrix (details and sources in the sections below):

| Tool | Hooks? | After-edit event | Model-visible feedback after an edit | Session id / transcript path / cwd / model in payload |
|---|---|---|---|---|
| Claude Code | Yes (34 events) | `PostToolUse` (matcher `Edit\|Write`) | Yes: exit 2 + stderr, or JSON `decision:"block"`+`reason`, or `hookSpecificOutput.additionalContext` | `session_id`, `transcript_path`, `cwd` yes; model NOT in PostToolUse (only `SessionStart`, sometimes) |
| Cursor (IDE, CLI, cloud) | Yes | `afterFileEdit` (no output) and `postToolUse` | Documented: `postToolUse` output `additional_context`; forum reports say it is not reliably surfaced. `stop` -> `followup_message` is the dependable path | `conversation_id`, `transcript_path`, `model`, `workspace_roots` yes; `cwd` only on tool hooks |
| OpenAI Codex CLI | Yes, on by default | `PostToolUse` (matcher `apply_patch`/`Edit`/`Write`) | Yes: `decision:"block"`+`reason` (replaces tool result), `additionalContext`, exit 2 + stderr | `session_id`, `transcript_path`, `cwd`, `model` all yes |
| Gemini CLI | Yes | `AfterTool` (matcher `write_file\|replace`) | Yes: `decision:"deny"`+`reason` (replaces result), `hookSpecificOutput.additionalContext` | `session_id`, `transcript_path`, `cwd` yes; model only in `BeforeModel`/`AfterModel`/`BeforeToolSelection` |
| GitHub Copilot (CLI, cloud agent, VS Code preview) | Yes | `postToolUse` | Yes: `additionalContext` (and `modifiedResult`). Exit 2 on postToolUse is only a warning | `sessionId`, `cwd` yes; `transcriptPath` only on agentStop/subagent/preCompact; model no |
| Windsurf / Devin Desktop + Devin CLI | Yes | `PostToolUse` (new format); legacy `post_write_code` | New format: `hookSpecificOutput.additionalContext` on PostToolUse. Legacy post-hooks could not block | `session_id` yes; `transcript_path`, `cwd`, `model` not documented |
| Cline | Yes, now via TypeScript SDK plugins | `afterTool` | Yes: `result` replacement, `appendContext` | Runtime `snapshot` (conversation id, messages); no shell/stdin contract documented |
| Roo Code | Discontinued (shut down 15 May 2026, secondary sources) | n/a | n/a | n/a |
| Amp | Yes, TypeScript plugins (Bun) | `tool.result` | Yes: handler can return new `status`/`output`; `agent.end` can return `continue` + `userMessage` | `thread.id` yes; transcript is server-side; model only as `usage.model` on thread messages |
| OpenCode | Yes, TypeScript plugins | `ctx.tool.hook("execute.after")` | Can assign `event.result`; docs do not say the model sees it. `ctx.session.prompt` / `synthetic` inject messages | `sessionID`, `model {providerID,id}` on session hooks |
| Aider | No hooks | Built-in auto-lint (`--lint-cmd`) | Lint/test output on non-zero exit is the built-in loop | n/a |
| JetBrains Junie | No hooks found | n/a | Guidelines / AGENTS.md / MCP / skills only | n/a |

## 1. Claude Code: are the spec's assumptions correct, and what is newer?

### Takeaway
Every assumption in the spec is confirmed except two: the model name is NOT in the PostToolUse payload (only `SessionStart` may carry `model`, and "not always"), and the default command-hook timeout is 600 seconds, so the 2-second budget must be enforced by the product itself or by setting `timeout` in the hook entry. Exit 2 on PostToolUse does feed stderr to Claude; the JSON route (`decision: "block"` + `reason`, or `hookSpecificOutput.additionalContext`) is the richer equivalent.

### Cited Findings
Assumption check:
- Payload is JSON on stdin (or HTTP POST body) with common fields `session_id`, `transcript_path`, `cwd`, `permission_mode`, `hook_event_name`; also `prompt_id`, `scratchpad_dir` (v2.1.257+), `effort`, `agent_id`, `agent_type`. CONFIRMED. — [Hooks reference](https://code.claude.com/docs/en/hooks)
- PostToolUse adds `tool_name`, `tool_input`, `tool_response`, `tool_use_id`, and optional `duration_ms`. Example: `tool_input: {file_path, content}`, `tool_response: {filePath, type: "create"}`. CONFIRMED. — [Hooks reference](https://code.claude.com/docs/en/hooks)
- `tool_input` for Write: `file_path` (absolute), `content`. For Edit: `file_path`, `old_string`, `new_string`, `replace_all`. "`tool_input.file_path` is always absolute." — [Hooks reference](https://code.claude.com/docs/en/hooks)
- Exit 0: "Success. Claude Code applies any JSON output fields your hook printed." CONFIRMED. — [Hooks reference](https://code.claude.com/docs/en/hooks)
- Exit 2 on PostToolUse: cannot block ("the tool already ran") but "Shows stderr to Claude". CONFIRMED. — [Hooks reference](https://code.claude.com/docs/en/hooks)
- Other exit codes: "Non-blocking error." The action proceeds. CONFIRMED (the exact "shown to the user" wording was not in the text I retrieved). — [Hooks reference](https://code.claude.com/docs/en/hooks)
- Stdout JSON is still read on exit 2: "If your hook also printed JSON that makes a blocking decision, Claude Code uses that decision's reason instead" of stderr. — [Hooks reference](https://code.claude.com/docs/en/hooks)
- MODEL NAME: "Only `SessionStart` hooks can receive a `model` field, and Claude Code doesn't always include it." There is no `$CLAUDE_MODEL` variable. `PreModelSwitch`/`PostModelSwitch` receive `from_model` and `to_model`. ASSUMPTION GAP. — [Hooks reference](https://code.claude.com/docs/en/hooks)
- `transcript_path` "may lag the in-memory conversation"; hooks needing final assistant text should use `last_assistant_message` on Stop/SubagentStop. — [Hooks reference](https://code.claude.com/docs/en/hooks)

All current hook events (34): `SessionStart`, `Setup`, `UserPromptSubmit`, `UserPromptExpansion`, `PreSkillShellCommand`, `PreToolUse`, `PermissionRequest`, `PermissionDenied`, `PostToolUse`, `PostToolUseFailure`, `PostToolBatch`, `Notification`, `MessageDisplay`, `SubagentStart`, `SubagentStop`, `TaskCreated`, `TaskCompleted`, `Stop`, `StopFailure`, `TeammateIdle`, `InstructionsLoaded`, `ConfigChange`, `CwdChanged`, `DirectoryAdded`, `FileChanged`, `WorktreeCreate`, `WorktreeRemove`, `PreCompact`, `PostCompact`, `PreModelSwitch`, `PostModelSwitch`, `Elicitation`, `ElicitationResult`, `SessionEnd`. — [Hooks reference](https://code.claude.com/docs/en/hooks)

PostToolUse output (JSON on stdout):
- `decision`: "`"block"` adds the `reason` next to the tool result. Claude still sees the original output; to replace it, use `updatedToolOutput`". `reason`: "Explanation shown to Claude when `decision` is `"block"`". — [Hooks reference](https://code.claude.com/docs/en/hooks)
- `hookSpecificOutput.additionalContext`: "String added to Claude's context alongside the tool result." Wrapped in a system reminder; read on the next model request; not shown as a chat message. — [Hooks reference](https://code.claude.com/docs/en/hooks)
- `updatedToolOutput` replaces the output Claude sees (must match the tool's output shape); `updatedMCPToolOutput` is MCP-only. — [Hooks reference](https://code.claude.com/docs/en/hooks)
- Size cap: `additionalContext`, `systemMessage`, and plain stdout are capped at 10,000 characters each; over the cap the text is written to a file and Claude gets the path plus a 2,000-character preview. — [Hooks reference](https://code.claude.com/docs/en/hooks)
- Common output fields: `continue` (false stops Claude entirely), `stopReason`, `suppressOutput` ("Has no effect"), `systemMessage` (warning shown to the user). — [Hooks reference](https://code.claude.com/docs/en/hooks)
- `PostToolBatch` fires once after all tool calls in a batch resolve, before the next model request; input `tool_calls[]`; output `additionalContext`; `decision: "block"` or `continue: false` stops the loop. — [Hooks reference](https://code.claude.com/docs/en/hooks)

PreToolUse (block or modify an edit):
- `hookSpecificOutput.permissionDecision`: `"allow"`, `"deny"`, `"ask"`, `"defer"`; `permissionDecisionReason` (shown to Claude on deny); `updatedInput` ("Replaces the entire input object"); `additionalContext`. Precedence `deny` > `defer` > `ask` > `allow`. Exit 2 "routes the same way as `"deny"`: Claude sees the stderr message". — [Hooks reference](https://code.claude.com/docs/en/hooks)

Timeouts, parallelism, handler types:
- Handler types: `command`, `http`, `mcp_tool`, `prompt`, `agent` (agent hooks "experimental"). Default `timeout`: 600 s for command/http/mcp_tool, 30 s for prompt, 60 s for agent; 30 s on UserPromptSubmit; SessionEnd shares a 1.5 s budget. — [Hooks reference](https://code.claude.com/docs/en/hooks)
- "When an event fires, its matching hooks run in parallel." Identical handlers in several settings files run once. — [Hooks reference](https://code.claude.com/docs/en/hooks)
- `async: true` (command hooks only) runs in the background; cannot block; its `additionalContext`/`systemMessage` reach Claude on the next turn. `asyncRewake: true` wakes Claude on exit code 2. — [Hooks reference](https://code.claude.com/docs/en/hooks)
- `onFailure: "continue" | "block"` on command/http/mcp_tool hooks (v2.1.295+). — [Hooks reference](https://code.claude.com/docs/en/hooks)
- HTTP hooks: fields `url`, `headers`, `allowedEnvVars`; 2xx + JSON body is parsed like command JSON output; non-2xx and connection failure are non-blocking errors. — [Hooks reference](https://code.claude.com/docs/en/hooks)
- Prompt hooks return `{ok, reason, impossible}`; supported on PostToolUse, PreToolUse, Stop and others. — [Hooks reference](https://code.claude.com/docs/en/hooks)

Matchers:
- A matcher of only letters, digits, `_`, `-`, spaces, `,`, `|` is an exact name or list, e.g. `Edit|Write`; anything else is an unanchored JavaScript regex (`Edit.*` also matches `NotebookEdit`). `MultiEdit` does not appear in the current hooks reference. — [Hooks reference](https://code.claude.com/docs/en/hooks)
- `if` field takes one permission rule, e.g. `"Edit(*.ts)"`; evaluated on PreToolUse, PostToolUse, PostToolUseFailure, PermissionRequest, PermissionDenied. — [Hooks reference](https://code.claude.com/docs/en/hooks)

Config, trust, policy, Windows:
- Locations: `~/.claude/settings.json`, `.claude/settings.json`, `.claude/settings.local.json`, managed policy settings, plugin `hooks/hooks.json` (with `${CLAUDE_PLUGIN_ROOT}`), skill frontmatter, subagent frontmatter. Entries merge across levels. — [Hooks reference](https://code.claude.com/docs/en/hooks)
- Trust: in an interactive session "Claude Code holds back hooks from every settings file ... until you accept the workspace trust dialog"; `-p`/SDK sessions treat the folder as trusted. — [Hooks reference](https://code.claude.com/docs/en/hooks)
- `allowManagedHooksOnly` (managed): user, project, local and plugin hooks are blocked. `disableAllHooks` cannot disable managed hooks from lower scopes. `allowedHttpHookUrls`, `httpHookAllowedEnvVars`. — [Hooks reference](https://code.claude.com/docs/en/hooks); [Settings reference](https://code.claude.com/docs/en/settings-reference)
- Windows: `shell` is `"bash"` or `"powershell"`; defaults to `"powershell"` on Windows "when Git Bash isn't installed". With `args` (exec form) `command` must be a real executable such as a `.exe`; `.cmd`/`.bat` shims need shell form. — [Hooks reference](https://code.claude.com/docs/en/hooks)
- Settings files hot-reload, including `hooks`. — [Settings](https://code.claude.com/docs/en/settings)
- `/hooks` is a read-only browser of configured hooks. Debug with `claude --debug`. — [Hooks reference](https://code.claude.com/docs/en/hooks)

Transcripts:
- Stored at `~/.claude/projects/<project>/<session>.jsonl` (Windows: `%USERPROFILE%\.claude`, or `CLAUDE_CONFIG_DIR`). Contains "messages, tool calls, and tool results, plus the system prompt, tool definitions, and parameters of the requests". Subagent transcripts at `projects/<project>/<session>/subagents/`. — [Claude directory](https://code.claude.com/docs/en/claude-directory)
- Retention: deleted once older than `cleanupPeriodDays`. "The default is 30 days and the minimum is 1; setting `0` fails with a validation error." — [Claude directory](https://code.claude.com/docs/en/claude-directory)
- Transcripts are plaintext, not encrypted. `CLAUDE_CODE_SKIP_PROMPT_HISTORY` or `--no-session-persistence` stop transcript writing altogether. — [Claude directory](https://code.claude.com/docs/en/claude-directory)

### Inferences
- The spec should set `"timeout": 2` (seconds) on its hook entry; otherwise Claude Code will wait up to 600 s.
- To get the model name, the product must either capture it from a `SessionStart` hook (unreliable), a `PostModelSwitch` hook (`to_model`), or read it from the transcript. The transcript "parameters of the requests" suggests the model is recorded there, but the per-message field is not documented.
- If a user disables session persistence, `transcript_path` may point at nothing; the product must tolerate a missing file.
- Exit 2 + stderr and JSON `decision:"block"` are both valid; JSON gives control over the 10,000-character cap and lets the product add `systemMessage` for the human.
- Because matching hooks run in parallel, the product cannot rely on ordering against a formatter hook on the same event.

### Gaps
- The transcript JSONL schema is not documented as stable; whether each assistant line carries a model name is not confirmed from docs.
- Stop/SubagentStop full input schema (`stop_hook_active` etc.) was not in the text retrieved.
- Exact wording of how non-0/2 exit codes are displayed to the user was not retrieved.

## 2. Cursor (IDE agent, Cursor CLI, cloud agents)

### Takeaway
Cursor has a full hook system with stdin JSON that includes `conversation_id`, `transcript_path` and `model` on every agent hook. `afterFileEdit` has no documented output; feedback to the model after an edit is documented through `postToolUse` -> `additional_context`, but users report it is not reliably surfaced, so `stop` -> `followup_message` is the safer fallback. Cursor also loads Claude Code hooks from `.claude/settings.json`.

### Cited Findings
- Agent events: `sessionStart`, `sessionEnd`, `preToolUse`, `postToolUse`, `postToolUseFailure`, `subagentStart`, `subagentStop`, `beforeShellExecution`, `afterShellExecution`, `beforeMCPExecution`, `afterMCPExecution`, `beforeReadFile`, `afterFileEdit`, `beforeSubmitPrompt`, `preCompact`, `stop`, `afterAgentResponse`, `afterAgentThought`. Tab: `beforeTabFileRead`, `afterTabFileEdit`. App: `workspaceOpen`. — [Cursor hooks](https://cursor.com/docs/agent/hooks)
- Common stdin fields: `conversation_id`, `generation_id`, `model`, `model_id` (optional), `model_params` (optional), `hook_event_name`, `cursor_version`, `workspace_roots`, `user_email`, `transcript_path`. — [Cursor hooks](https://cursor.com/docs/agent/hooks)
- `afterFileEdit` input: `file_path`, `edits[]` with `old_string`, `new_string`. Output: none documented. — [Cursor hooks](https://cursor.com/docs/agent/hooks)
- `postToolUse` input: `tool_name`, `tool_input`, `tool_output`, `tool_use_id`, `cwd`, `duration`. Output: `additional_context`, `updated_mcp_tool_output` (MCP only). — [Cursor hooks](https://cursor.com/docs/agent/hooks)
- `preToolUse` output: `permission` (`"allow"`/`"deny"`), `user_message`, `agent_message`, `updated_input`. — [Cursor hooks](https://cursor.com/docs/agent/hooks)
- `stop` input: `status`, `loop_count`. Output: `followup_message` (auto-submitted as the next user message); `loop_limit` default 5. — [Cursor hooks](https://cursor.com/docs/agent/hooks)
- `sessionStart` input: `session_id`, `is_background_agent`, `composer_mode`. Output: `env`, `additional_context`. — [Cursor hooks](https://cursor.com/docs/agent/hooks)
- Exit codes: 0 = use JSON output; 2 = block (same as `permission: "deny"`); other = hook failed, action proceeds (fail-open) unless `failClosed: true`. — [Cursor hooks](https://cursor.com/docs/agent/hooks)
- Config: `.cursor/hooks.json` (project), `~/.cursor/hooks.json` (user), enterprise `/Library/Application Support/Cursor/hooks.json`, `/etc/cursor/hooks.json`, `C:\ProgramData\Cursor\hooks.json`, plus team hooks from the dashboard (Enterprise). Format `{"version": 1, "hooks": {...}}` with `command`, `type` (`command`/`prompt`), `timeout`, `matcher`, `failClosed`. — [Cursor hooks](https://cursor.com/docs/agent/hooks)
- Timeout default: only "platform default"; no number is given. — [Cursor hooks](https://cursor.com/docs/agent/hooks)
- Windows: the desktop app runs hook commands through PowerShell and pipes JSON in. — [Cursor hooks](https://cursor.com/docs/agent/hooks)
- Cloud agents run command-based project hooks; not `sessionStart`, `sessionEnd`, MCP hooks, user hooks or prompt hooks. — [Cursor hooks](https://cursor.com/docs/agent/hooks)
- Env vars: `CURSOR_PROJECT_DIR`, `CURSOR_VERSION`, `CURSOR_USER_EMAIL`, `CURSOR_TRANSCRIPT_PATH`, `CLAUDE_PROJECT_DIR` (alias). — [Cursor hooks](https://cursor.com/docs/agent/hooks)
- Claude Code compatibility: loaded when "Include Third-Party Plugins, Skills, and Other Configs" is on (default on) from `.claude/settings.local.json`, `.claude/settings.json`, `~/.claude/settings.json`. Maps `PostToolUse` -> `postToolUse`, `Edit`/`Write` -> `Write`, `Bash` -> `Shell`. Exit 2 blocking and `hookSpecificOutput.permissionDecision`/`updatedInput` are honoured; `decision:"block"` on Stop acts as a follow-up. `Notification` and `PermissionRequest` unsupported. — [Third-party hooks](https://cursor.com/docs/reference/third-party-hooks)
- Known limitation (forum, not official docs): `postToolUse` `additional_context` is accepted and logged but reported as not surfaced to the model. — [Cursor forum](https://forum.cursor.com/t/native-posttooluse-hooks-accept-and-log-additional-context-successfully-but-the-injected-context-is-not-surfaced-to-the-model/155689)
- Cursor CLI: forum threads report tool-level hooks now fire in the CLI, with gaps (`afterAgentResponse`/`afterAgentThought` not firing headless; hooks double-firing on Windows CLI; `transcript_path` sometimes null). — [Forum: CLI hooks](https://forum.cursor.com/t/cursor-cli-hooks/148511); [Forum: headless](https://forum.cursor.com/t/hooks-afteragentresponse-afteragentthought-not-firing-in-headless-cli/156220); [Forum: Windows CLI](https://forum.cursor.com/t/hooks-double-fire-in-windows-cli/157184)
- Rules: `.cursor/rules/*.mdc` with `description`, `globs`, `alwaysApply`; AGENTS.md in root and subdirectories, nested files combined with "more specific instructions taking precedence"; Team Rules can be enforced. — [Cursor rules](https://cursor.com/docs/context/rules)

### Inferences
- Because Cursor reads `.claude/settings.json` hooks by default, a single Claude Code hook install may fire twice in Cursor if a native `.cursor/hooks.json` entry is also installed; the product should detect this.
- Whether `hookSpecificOutput.additionalContext` or PostToolUse exit-2 stderr from a Claude-format hook reaches Cursor's model is not stated; plan to test.

### Gaps
- Transcript storage location and format are not in official docs. Community sources describe `~/.cursor/projects/<project>/agent-transcripts/<conversation_id>/...jsonl`, containing tool inputs but not outputs and no token usage — [forum](https://forum.cursor.com/t/richer-agent-transcripts-lifecycle-data-for-observability-langfuse-stop-hooks/166592). Retention: not confirmed.
- Official statement of Cursor CLI hook coverage: not confirmed.
- Default hook timeout value and parallelism: not confirmed.

## 3. OpenAI Codex CLI

### Takeaway
Codex now ships a Claude-compatible hook system, enabled by default, and it is the only tool besides Cursor that puts `model` in the common hook payload. PostToolUse on `apply_patch` (matchable as `Edit` or `Write`) can return `decision: "block"` + `reason`, which replaces the tool result the model sees. Non-managed hooks must be reviewed and trusted by the user before they run.

### Cited Findings
- "Hooks are enabled by default"; disable with `[features] hooks = false` in `config.toml`. — [Codex hooks](https://learn.chatgpt.com/docs/hooks) (redirect target of developers.openai.com/codex/hooks)
- Events: `PreToolUse`, `PermissionRequest`, `PostToolUse`, `PreCompact`, `PostCompact`, `UserPromptSubmit`, `SubagentStop`, `Stop`, `PreModelRequest`, `PostModelRequest`, `Interrupt`, `SessionStart`, `SubagentStart`, `SessionEnd`. — [Codex hooks](https://learn.chatgpt.com/docs/hooks)
- Common stdin fields: `session_id`, `transcript_path`, `cwd`, `hook_event_name`, `model`; `turn_id` on turn-scoped hooks; `permission_mode` on most. — [Codex hooks](https://learn.chatgpt.com/docs/hooks)
- PostToolUse input: `tool_name`, `tool_use_id`, `tool_input`, `tool_response`. Output: `decision: "block"` with `reason` — "Codex replaces the tool result with the feedback"; `hookSpecificOutput.additionalContext` added as developer context; `systemMessage`, `continue`, `stopReason`. `suppressOutput` and `updatedMCPToolOutput` are parsed but unsupported and mark the run failed. — [Codex hooks](https://learn.chatgpt.com/docs/hooks)
- Exit 2: blocking/continuation reason on stderr, documented for PreToolUse, PostToolUse, UserPromptSubmit, SubagentStop, Stop. Other non-zero codes are not defined on the page. — [Codex hooks](https://learn.chatgpt.com/docs/hooks)
- Matchers: shell matches `Bash`; `apply_patch` matches `apply_patch`, `Edit`, or `Write`; MCP tools by `mcp__server__tool`. — [Codex hooks](https://learn.chatgpt.com/docs/hooks)
- Timeout default 600 s (SessionEnd/Interrupt 1 s, max 3). Matching hooks launch concurrently; `async: true` supported. — [Codex hooks](https://learn.chatgpt.com/docs/hooks)
- Config: `~/.codex/hooks.json` (Windows `%USERPROFILE%\.codex\hooks.json`), project `.codex/hooks.json` (trusted projects only), system `/etc/codex/hooks.json` or `%ProgramData%\OpenAI\Codex\hooks.json`, inline `[hooks]` in `config.toml`, plugin `hooks/hooks.json`. Windows override `commandWindows`. — [Codex hooks](https://learn.chatgpt.com/docs/hooks)
- Trust: "Non-managed hooks must be reviewed and trusted before they run"; trust is tied to the hook's hash; review with `/hooks`. Managed: `requirements.toml` `[hooks]`, `allow_managed_hooks_only = true`. — [Codex hooks](https://learn.chatgpt.com/docs/hooks)
- AGENTS.md: global `~/.codex/AGENTS.override.md` or `AGENTS.md`; then from project root down to cwd, "at most one file per directory", concatenated root-down so closer files override; cap `project_doc_max_bytes` 32 KiB; `project_doc_fallback_filenames`. — [Codex AGENTS.md guide](https://learn.chatgpt.com/docs/agent-configuration/agents-md)

### Inferences
- A hook install for Codex needs a user step (`/hooks` review) after every change to the hook command; `tenet init`-style setup cannot be fully silent.
- The payload shape is close enough to Claude Code that one adapter could serve both, with `model` available directly in Codex.

### Gaps
- Transcript location/format is not in official docs read. Community sources say `~/.codex/sessions/YYYY/MM/DD/rollout-*.jsonl` with a `session_meta` first record — [third-party](https://lin-guanguo.github.io/llm-memory-research/agent-cli/codex-session-files/). Stability and retention: not confirmed.
- `tool_input` shape for `apply_patch` (patch text vs file path) was not retrieved; the product may need to parse the patch to get file paths.

## 4. Gemini CLI

### Takeaway
Gemini CLI hooks mirror Claude Code closely (stdin JSON, exit 2, `hookSpecificOutput.additionalContext`), and `AfterTool` can replace or append to the tool result the model sees. Note the docs state Gemini CLI was replaced by Antigravity CLI on 18 June 2026 for unpaid-tier and Google One users.

### Cited Findings
- Events: `SessionStart`, `SessionEnd`, `BeforeAgent`, `AfterAgent`, `BeforeModel`, `AfterModel`, `BeforeToolSelection`, `BeforeTool`, `AfterTool`, `PreCompress`, `Notification`. — [Hooks reference](https://geminicli.com/docs/hooks/reference/)
- Common stdin fields: `session_id`, `transcript_path`, `cwd`, `hook_event_name`, `timestamp`. — [Hooks reference](https://geminicli.com/docs/hooks/reference/)
- `AfterTool` input: `tool_name`, `tool_input`, `tool_response`, `mcp_context`, `original_request_name`. Output: `decision: "deny"` hides the real output and `reason` replaces it; `hookSpecificOutput.additionalContext` is appended to the tool result; `hookSpecificOutput.tailToolCallRequest`; `continue: false` kills the loop. — [Hooks reference](https://geminicli.com/docs/hooks/reference/)
- Exit codes: 0 = stdout parsed as JSON; 2 = "System Block", stderr is the rejection reason; other = warning, continues. Stdout must contain only the final JSON. — [Hooks reference](https://geminicli.com/docs/hooks/reference/)
- Model name: only inside `llm_request.model` on `BeforeModel`, `AfterModel`, `BeforeToolSelection`. — [Hooks reference](https://geminicli.com/docs/hooks/reference/)
- Timeout default 60000 ms; `sequential` flag controls serial vs parallel. — [Hooks reference](https://geminicli.com/docs/hooks/reference/)
- Config in `settings.json` `hooks` object: project `.gemini/settings.json`, user `~/.gemini/settings.json`, system `/etc/gemini-cli/settings.json`, extensions. Matcher for tool events is a regex, e.g. `"write_file|replace"`. Env: `GEMINI_PROJECT_DIR`, `GEMINI_SESSION_ID`, `GEMINI_CWD`, `CLAUDE_PROJECT_DIR`. — [Hooks overview](https://geminicli.com/docs/hooks/)
- Trust: project hooks are fingerprinted; a changed name or command is treated as new and the user is warned. — [Hooks overview](https://geminicli.com/docs/hooks/)
- Sessions stored in `~/.gemini/tmp/<project_hash>/chats/`; include prompts, responses, tool inputs/outputs, token usage; default retention 30 days (`general.sessionRetention.maxAge` `"30d"`). — [Session management](https://geminicli.com/docs/cli/session-management/)
- Gemini CLI "was replaced by Antigravity CLI on June 18, 2026, for unpaid tier and Google One users". — [Session management](https://geminicli.com/docs/cli/session-management/)

### Gaps
- Session file format (JSON vs JSONL), whether the model name is recorded per message, and Windows hook behaviour: not confirmed.
- Antigravity CLI hook compatibility: not researched.

## 5. GitHub Copilot (Copilot CLI, cloud coding agent, VS Code agent mode)

### Takeaway
Copilot has one hook format shared by Copilot CLI, the cloud agent and VS Code (preview). `postToolUse` can return `additionalContext` to the model, but exit code 2 there is only a warning, so the JSON route is required. The payload has `sessionId` and `cwd` but no model name, and `transcriptPath` only on stop/subagent/compact events.

### Cited Findings
- Events: `sessionStart`, `sessionEnd`, `userPromptSubmitted`, `userPromptTransformed`, `preToolUse`, `postToolUse`, `postToolUseFailure`, `permissionRequest`, `notification`, `preCompact`, `agentStop`, `subagentStart`, `subagentStop`, `errorOccurred`. PascalCase names are also accepted and switch the payload to snake_case. — [Hooks configuration](https://docs.github.com/en/copilot/reference/hooks-configuration)
- `postToolUse` input: `sessionId`, `timestamp`, `cwd`, `toolName`, `toolArgs`, `toolResult` (`resultType`, `textResultForLlm`). Output: `modifiedResult`, `additionalContext`. — [Hooks configuration](https://docs.github.com/en/copilot/reference/hooks-configuration)
- `preToolUse` output: `permissionDecision` (`allow`/`deny`/`ask`), `permissionDecisionReason`, `modifiedArgs`. — [Hooks configuration](https://docs.github.com/en/copilot/reference/hooks-configuration)
- `agentStop` input includes `transcriptPath`, `stopReason`; output `decision: "block"` + `reason`; after 8 consecutive blocks the turn ends. — [Hooks configuration](https://docs.github.com/en/copilot/reference/hooks-configuration)
- Exit codes: 0 = parse stdout JSON; 2 = warning by default (deny only for `preToolUse`/`permissionRequest`); other non-zero = logged and skipped, except `preToolUse` fails closed. Timeout = fail-open. — [Hooks configuration](https://docs.github.com/en/copilot/reference/hooks-configuration)
- Config: `.github/hooks/*.json` with `{"version": 1, "hooks": {...}}`; keys `bash`, `powershell`, `command`; `timeoutSec` default 30. CLI also reads `~/.copilot/hooks/`, inline `settings.json`, plugins. Cloud agent honours only `bash`/`command` entries. — [Hooks configuration](https://docs.github.com/en/copilot/reference/hooks-configuration)
- VS Code: "Agent hooks is in preview"; reads `.github/hooks/*.json`, `~/.copilot/hooks/`, and repository `.claude/settings.json`; shared location "does not establish runtime compatibility". Admins can disable hooks. — [VS Code hooks](https://code.visualstudio.com/docs/copilot/customization/hooks)
- Copilot CLI sessions: `~/.copilot/session-state/<id>/events.jsonl` plus `session-store.db` (SQLite index); location moves with `COPILOT_HOME`; no retention policy stated. — [CLI config dir reference](https://docs.github.com/en/copilot/reference/copilot-cli-reference/cli-config-dir-reference)
- Instructions: `.github/copilot-instructions.md`, `.github/instructions/*.instructions.md` with `applyTo`, and AGENTS.md "stored anywhere within the repository" where "the nearest `AGENTS.md` file in the directory tree will take precedence"; or a single root `CLAUDE.md`/`GEMINI.md`. — [Repository instructions](https://docs.github.com/en/copilot/how-tos/configure-custom-instructions/add-repository-instructions)
- Copilot for JetBrains IDEs has agent hooks in public preview. — [GitHub changelog 2026-03-11](https://github.blog/changelog/2026-03-11-major-agentic-capabilities-improvements-in-github-copilot-for-jetbrains-ides/)

### Gaps
- `events.jsonl` schema, stability, and whether the model name is recorded per event: not confirmed.
- Tool names for file edits in `toolName` (needed for matching): not confirmed.

## 6. Windsurf (now Devin Desktop / Devin CLI), Cline, Roo Code, Amp, OpenCode, Aider, Junie

### Takeaway
Windsurf's docs now redirect to Devin docs, which describe a Claude-style hook format (`.devin/hooks.v1.json`) that also reads `.claude/settings.json` hooks by default. Cline, Amp and OpenCode expose hooks only as in-process TypeScript plugins, so a CLI needs a thin plugin shim. Aider and Junie have no hooks; Roo Code is discontinued.

### Cited Findings
Windsurf / Devin:
- docs.windsurf.com/windsurf/cascade/hooks redirects to docs.devin.ai/desktop/cascade/hooks, which documents hooks in `.devin/hooks.v1.json` (project or user level) and states hooks do not load in Restricted Mode. — [Devin Desktop hooks](https://docs.devin.ai/desktop/cascade/hooks)
- Events: `PreToolUse`, `PostToolUse`, `PermissionRequest`, `UserPromptSubmit`, `Stop`, `PostCompaction`, `SessionStart`, `SessionEnd`. Types `command` and `prompt`. — [Devin hooks overview](https://docs.devin.ai/cli/extensibility/hooks/overview.md)
- Config also read from `.devin/config.json`, `.claude/settings.json`, `.claude/settings.local.json`, `~/.config/devin/config.json` (`%APPDATA%\devin\config.json`), `~/.claude/settings.json`; `.claude` hooks load when `read_config_from.claude` is enabled (default). — [Devin hooks overview](https://docs.devin.ai/cli/extensibility/hooks/overview.md)
- Stdin: `hook_event_name`, `tool_name`, `tool_input`, `session_id`, `prompt_id`; PostToolUse adds `tool_response` {`success`, `output`, `error`}. Env `DEVIN_PROJECT_DIR`. — [Lifecycle hooks](https://docs.devin.ai/cli/extensibility/hooks/lifecycle-hooks.md)
- Output: `decision` (`approve`/`block`), `reason` (shown to the agent), `hookSpecificOutput.additionalContext` (for UserPromptSubmit, SessionStart, PostToolUse), `hookSpecificOutput.updatedInput` (PreToolUse). Exit 0 success, 2 block, other = logged error. — [Devin hooks overview](https://docs.devin.ai/cli/extensibility/hooks/overview.md)
- Tool names for matchers: `read`, `write`, `edit`, `apply_patch`, `exec`, etc.; events fire in "Devin CLI, Devin Desktop, and cloud sessions (through plugins)". — [Lifecycle hooks](https://docs.devin.ai/cli/extensibility/hooks/lifecycle-hooks.md)
- Legacy Cascade hooks (`pre_write_code`, `post_write_code`, `.windsurf/hooks.json`, `~/.codeium/windsurf/hooks.json`, only pre-hooks block with exit 2) appear in search-engine snippets of the same URL but not in the page as fetched today. — search snippet for [docs.devin.ai/desktop/cascade/hooks](https://docs.devin.ai/desktop/cascade/hooks); conflicts with the fetched page content.

Cline:
- docs.cline.bot hooks pages are now stubs pointing to SDK Plugins. Hooks are `beforeRun`, `afterRun`, `beforeModel`, `afterModel`, `beforeTool`, `afterTool`, `onEvent` in a TypeScript plugin's `hooks` object. `afterTool` can return `result` (replace), `appendContext`, or `stop`; `beforeTool` can return `skip` + `reason` (goes back to the model), `input`, `policy`. Installed with `cline plugin install`. — [Cline SDK plugins](https://docs.cline.bot/sdk/plugins.md)
- Rules: `.clinerules/` or `.cline/rules/`; `paths` frontmatter; auto-detects `.cursorrules`, `.windsurfrules`, `AGENTS.md`, `~/.agents/AGENTS.md`. — [Cline rules](https://docs.cline.bot/customization/cline-rules.md)

Roo Code:
- Secondary sources report the extension was shut down on 15 May 2026 and the repository archived; official post title "Sunsetting Roo Code (Extension, Cloud, and Router)". — [roocode.com blog](https://roocode.com/blog/sunsetting-roo-code-extension-cloud-and-router); [third-party summary](https://www.morphllm.com/roo-code)

Amp:
- Plugins in `.amp/plugins/` or `~/.config/amp/plugins/`, executed with Bun. Events: `session.start`, `tool.call`, `tool.result`, `agent.start`, `agent.end`, `changes.prompt`. — [Amp plugin API](https://ampcode.com/docs/plugin-api)
- `tool.call` returns `allow`, `reject-and-continue` (+`message`), `modify` (+`input`), `synthesize`, or `error`. `tool.result` handler may return a new `status` (`done`/`error`/`cancelled`) and `output`. `agent.end` may return `{action: 'continue', userMessage, maxContinuations}` (default cap 5). Payloads carry `thread.id`, `toolUseID`, `tool`, `input`; helper `filesModifiedByToolCall`. — [Amp plugin API](https://ampcode.com/docs/plugin-api)
- AGENTS.md: cwd and parents up to `$HOME` always included; subtree files load "when the agent reads a file in the subtree"; falls back to `AGENT.md` or `CLAUDE.md`; system paths `/etc/ampcode/AGENTS.md`, `%ProgramData%\ampcode\AGENTS.md`. — [Amp AGENTS.md](https://ampcode.com/docs/customize/agents-md)

OpenCode:
- Plugins auto-load from `.opencode/plugins/` and `~/.config/opencode/plugins/`, or the `plugins` array in `opencode.json(c)`. — [OpenCode plugins](https://opencode.ai/docs/plugins/)
- V2 API: `Plugin.define({id, setup(ctx)})`; `ctx.tool.hook("execute.before" | "execute.after")`; after-hook event has `status`, `result`, `error`; assigning `event.result` is shown. `ctx.session.prompt({sessionID, text})`, `ctx.session.synthetic(...)`, `ctx.session.instructions.entry.put(...)` inject content. Session hook events carry `model: {providerID, id, variant?}`. V1 keys `"tool.execute.before"` are ignored by V2. — [OpenCode server plugins](https://opencode.ai/docs/build/plugins/server)
- Rules: AGENTS.md in workspace and parents, global `~/.config/opencode/AGENTS.md`, `CLAUDE.md` fallback; nested AGENTS.md load as the agent reads files there, nearest first. — [OpenCode rules](https://opencode.ai/docs/rules/)

Aider:
- No hook system found. Aider lints every file it edits by default; `--lint-cmd` receives filenames as arguments and must exit non-zero on errors; `--test-cmd` with `--auto-test`: "Aider will try and fix any errors if the command returns a non-zero exit code." — [Aider lint/test](https://aider.chat/docs/usage/lint-test.html)

Junie:
- No hooks found. Junie CLI customisation is guidelines, custom agents, skills, commands and MCP. — [JetBrains blog](https://blog.jetbrains.com/junie/2026/03/junie-cli-the-llm-agnostic-coding-agent-is-now-in-beta/)
- Reads `.junie/AGENTS.md` first, root AGENTS.md otherwise (the two JetBrains pages differ on precedence). — [Junie docs](https://junie.jetbrains.com/docs/junie-ide-plugin.html); [AI Assistant help](https://www.jetbrains.com/help/ai-assistant/junie-agent.html)

### Inferences
- Aider's `--lint-cmd` is a direct fit: the product's check verb can be the lint command and its non-zero exit plus output becomes the model's feedback, with no hook.
- For Devin Desktop/CLI, an existing Claude Code hook in `.claude/settings.json` will be picked up automatically, but the payload lacks `transcript_path`, `cwd` and `model`.
- Amp threads are stored server-side, so "read the new part of the transcript" is only possible through `agent.end` `messages` in a plugin, not from a local file.

### Gaps
- Devin: default timeout, parallelism, Windows hook execution, whether PostToolUse `decision:"block"` is honoured, transcript storage: not confirmed.
- Whether legacy Windsurf `.windsurf/hooks.json` still works: not confirmed (conflicting evidence).
- Cline: whether legacy file-based hooks (`.clinerules/hooks`, `PostToolUse` scripts with `contextModification`) still run in the VS Code extension; task history location/format; Windows support for plugins: not confirmed.
- Amp: plugin enablement/trust, Windows support, local thread storage: not confirmed.
- OpenCode: whether a mutated `event.result` reaches the model; session storage location/format: not confirmed.
- Aider: official statement on chat history file (`.aider.chat.history.md` per secondary sources) and native AGENTS.md reading: not confirmed (agents.md says to add `read: AGENTS.md` to `.aider.conf.yml`).
- Junie: transcript storage: not confirmed.

## 7. AGENTS.md: nested/monorepo semantics and native readers

### Takeaway
AGENTS.md does define nested semantics ("the closest one takes precedence"), but each tool implements it differently: some concatenate root-to-cwd at start (Codex), others load subdirectory files lazily when the agent reads a file there (Claude Code, Amp, OpenCode). Claude Code now reads AGENTS.md natively, but only when no CLAUDE.md exists at or above the working directory.

### Cited Findings
- AGENTS.md is "stewarded by the Agentic AI Foundation under the Linux Foundation". For monorepos: "Agents automatically read the nearest file in the directory tree, so the closest one takes precedence." FAQ: "The closest AGENTS.md to the edited file wins; explicit user chat prompts override everything." — [agents.md](https://agents.md)
- Listed supporters include Codex, Jules, Factory, Aider, goose, opencode, Zed, Warp, VS Code, Devin, Junie, Amp, Cursor, RooCode, Gemini CLI, Kilo Code, GitHub Copilot coding agent, Windsurf, Augment Code. Claude Code is not on the list. Aider needs `read: AGENTS.md` in `.aider.conf.yml`; Gemini CLI needs `"context": {"fileName": "AGENTS.md"}` in `.gemini/settings.json`. — [agents.md](https://agents.md)
- Claude Code: "Claude Code can read `AGENTS.md` as your project instructions ... without adding a `CLAUDE.md`, an import, or a setting" (v2.1.277+). Default `claude-md-or-agents-md`: AGENTS.md is read only when there is no `CLAUDE.md`, `.claude/CLAUDE.md` or `CLAUDE.local.md` in the working directory or above. Subdirectory AGENTS.md loads when Claude opens a file there with the Read tool. `claude-md-and-agents-md` loads both. `InstructionsLoaded` hooks do not fire for AGENTS.md read this way. — [Claude Code memory](https://code.claude.com/docs/en/memory)
- Codex: root-to-cwd concatenation, one file per directory, `AGENTS.override.md`, 32 KiB cap. — [Codex AGENTS.md guide](https://learn.chatgpt.com/docs/agent-configuration/agents-md)
- Cursor: nested AGENTS.md combined with parents, "more specific instructions taking precedence". — [Cursor rules](https://cursor.com/docs/context/rules)
- Copilot: "the nearest `AGENTS.md` file in the directory tree will take precedence". — [GitHub docs](https://docs.github.com/en/copilot/how-tos/configure-custom-instructions/add-repository-instructions)
- Amp and OpenCode: subtree files load lazily when the agent reads files in that subtree. — [Amp](https://ampcode.com/docs/customize/agents-md); [OpenCode](https://opencode.ai/docs/rules/)
- Cline: detects root `AGENTS.md` and `~/.agents/AGENTS.md`; nested behaviour not described. — [Cline rules](https://docs.cline.bot/customization/cline-rules.md)

### Inferences
- A rule written into a nested AGENTS.md will not be in context for Codex unless the session's cwd is at or below that directory, and will be ignored by Claude Code whenever a CLAUDE.md exists above it. Rules-file delivery is advisory and inconsistent; hooks remain the only enforced path.

### Gaps
- Gemini CLI and Devin/Windsurf nested AGENTS.md behaviour: not confirmed.
- Whether `.claude/rules/` `paths:`-scoped files are a better per-directory vehicle than AGENTS.md for Claude Code was not evaluated beyond noting they load "when Claude reads, writes, or edits a matching file" — [Claude directory](https://code.claude.com/docs/en/claude-directory).
