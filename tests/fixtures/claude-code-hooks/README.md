# Claude Code hook payload fixtures

Real payloads from Claude Code on Windows, redacted before they were committed, and copied unchanged from
`docs/spikes/payloads/claude-code/`. Read by `tests/Tenet.Hooks.Tests/ClaudeCode/` and `tests/Tenet.Cli.Tests/Capture/`.

**Spike T0.8** (Claude Code 2.1.332, a headless `claude -p` run; user name, session ids and tool-use ids replaced by
`<USER>`, `<UUID>`, `<HASH>`, `<TOOL_USE_ID>`):

| File | Event | Notes |
|---|---|---|
| `SessionStart.json` | SessionStart | `source: "startup"`, no `model` |
| `PreToolUse.json` | PreToolUse | `Bash` call `git add notes.txt && git commit --no-verify -m test`; also `tool_input.description`, `tool_use_id` |
| `PostToolUse.json` | PostToolUse | `Write` of one file; also `tool_response`, `duration_ms` |
| `Stop.json` | Stop | `stop_hook_active`, `last_assistant_message`, `background_tasks`, `session_crons` |

**Owner capture, 2026-11-26 (T1.13)**: an interactive session in a throw-away project with one `/model` switch from
the picker. Redacted by the owner: the user name became `user`, session and prompt ids became fixed placeholder UUIDs
(`00000000-0000-4000-8000-00000000000n`), the scratchpad hash became zeros.

| File | Event | Notes |
|---|---|---|
| `SessionStart-with-model.json` | SessionStart | `source: "startup"` and `model: "claude-sonnet-5-5"`: the model is present in this version |
| `PostModelSwitch.json` | PostModelSwitch | `from_model`, `to_model` (the full id, `claude-fable-5-2`), `requested_model`, `source: "picker"`, and cost fields (`context_tokens`, `prompt_cache_warm`, `cache_ttl`, `estimated_cache_write_usd`, `pricing`) |
| `Stop-after-model-switch.json` | Stop | as in T0.8, plus `permission_mode`, `effort`, `scratchpad_dir`, `prompt_id` |

`PreModelSwitch` (fired just before PostModelSwitch, same fields) and a second Stop are kept in `docs/spikes/payloads/`
only; Tenet does not handle PreModelSwitch.

**T4.6 capture, 2026-12-15** (Claude Code 2.1.347, a headless `claude -p` run, redacted as in T0.8; see
`docs/spikes/hooks.md`). The `cwd`, `transcript_path` and file paths were rewritten to the T0.8 recorded project
folder, so the tests can share one cwd; everything else is as captured.

| File | Event | Notes |
|---|---|---|
| `PostToolUse-Edit.json` | PostToolUse | `Edit`; `structuredPatch` hunk with context lines, the `+` lines are 3 and 4; a `model` field |
| `PostToolUse-Edit-replace-all.json` | PostToolUse | `Edit` with `replace_all`: one hunk, `-` lines then `+` lines |
| `PostToolUse-Write-update.json` | PostToolUse | `Write` with `type: "update"` and a patch |

A hook payload's `cwd` must be a fully qualified path (owner decision, T1.11). The recorded `cwd` is a Windows path,
which is fully qualified only on Windows, so on other systems the tests replace each recorded `cwd` with an absolute
path of that system (`tests/Shared/ClaudeCodeHookFixtures.cs`); everything else is read exactly as recorded.
