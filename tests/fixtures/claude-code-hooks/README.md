# Claude Code hook payload fixtures

Real payloads captured from Claude Code 2.1.332 on Windows in spike T0.8 and redacted there (user name, session ids
and tool-use ids replaced); copied unchanged from `docs/spikes/payloads/claude-code/`. Read by
`tests/Tenet.Hooks.Tests/ClaudeCode/` (T1.11).

| File | Event | Notes |
|---|---|---|
| `SessionStart.json` | SessionStart | `source: "startup"`, no `model` (the field is only sometimes present) |
| `PostToolUse.json` | PostToolUse | `Write` of one file; also `tool_response`, `duration_ms` |
| `Stop.json` | Stop | `stop_hook_active`, `last_assistant_message`, `background_tasks`, `session_crons` |

No real `PostModelSwitch` payload exists yet (a headless run cannot switch model; captured in T1.13). Its tests use a
payload written from the hooks reference: the common fields plus `from_model` and `to_model`.
