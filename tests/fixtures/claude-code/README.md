# Claude Code transcript fixtures

Real Claude Code transcripts (JSONL, one JSON object per line), redacted before commit (R-TEST-5).

## `var-to-let-correction.jsonl` (T0.9)

A real two-turn headless session, Claude Code 2.1.332 on Windows, model `claude-haiku-5-5`, recorded 2026-11-25.
Turn 1 asked for `src/sum.ts` with `var`; turn 2 rejected it with a rule. Redacted with
`spikes/TranscriptFixture/redact-transcript.js`: the project path became `C:\work\demo`; user name and email removed;
thinking signatures removed; every line that is not `user` or `assistant` cut down to its skeleton (`type`, ids,
timestamp), which removed system prompts, settings, account and organisation ids.

91 lines. Hand-checked content:

| Line (0-based) | Type | What it is |
|---|---|---|
| 6 | `user` | Request: create `src/sum.ts`, declare total and index with `var` |
| 33 | `assistant` | Thinking block (empty text: thinking display is "omitted" by default) |
| 34 | `assistant` | **AI edit 1**: `tool_use` `Write`, `file_path` `C:\work\demo\src\sum.ts`, content uses `var` |
| 35 | `user` | `tool_result` for line 34 (**not** a user message) |
| 51 | `assistant` | Text reply |
| 58 | `user` | **Chat correction**: "No, don't use var in this project. We always use const or let, never var. Fix sum.ts." |
| 66 | `assistant` | Thinking block (empty) |
| 67 | `assistant` | `tool_use` `Read` of `sum.ts` (not an edit) |
| 68 | `user` | `tool_result` for line 67 |
| 69 | `assistant` | **AI edit 2** (the correction's "after"): `Write` of `sum.ts` with `let` |
| 74 | `user` | `tool_result` for line 69 |
| 88 | `assistant` | Text reply |

Expected parse: 2 AI edits (lines 34, 69), 2 real user messages (6, 58), 1 chat correction candidate (58, between
edit 1 and edit 2 on the same file). The other 79 lines are kinds the parser does not use and must skip.

## Format notes for the parser (T1.7)

- Every line has `type`. The parser needs only `user` and `assistant`; this transcript also has `attachment`,
  `api-request`, `api-request-blob`, `api-request-shape`, `session-owner`, `derived-from`, `queue-operation`,
  `data-flow-records`, `atis-latch`, `last-prompt`, `tools-used`, `cost-state` and `mode`. New kinds appear between
  versions; unknown kinds are skipped (FR-3).
- **Model:** every `assistant` line has `message.model`. An `attachment` line with `attachment.type: "model"` near the
  start also carries `attachment.identity.modelId`.
- `message.content` of a `user` line is either a string (a typed message) or an array of blocks; an array of
  `tool_result` blocks is a tool result, not something the user wrote.
- `assistant` content blocks seen: `thinking`, `text`, `tool_use` (`id`, `name`, `input`). `Write` input is
  `{file_path, content}` (whole file, no "before"); `Edit` input would be `{file_path, old_string, new_string}`.
- `file_path` is absolute with the OS separator; Tenet makes it repo-relative with forward slashes (R-CODE-10).
- Each line has `uuid` and `parentUuid`, `sessionId`, `timestamp` (UTC ISO 8601); `user`/`assistant` lines also
  `cwd`, `version`, `gitBranch`.
- One assistant API response can span several `assistant` lines (thinking, then tool use), sharing `message.id`.

## Synthetic fixtures (T1.7)

Small hand-written transcripts in the same format, one per case the parser must survive. Their parse is checked by
Verify snapshots in `tests/Tenet.Capture.Tests/ClaudeCode/`. `.gitattributes` in this folder keeps every fixture's
bytes the same on every OS (LF), except `crlf-line-endings.jsonl`, which is stored exactly as written.

| File | Case | Expected parse |
|---|---|---|
| `format-drift.jsonl` | Unknown fields on lines, messages and tool input; an unknown line type (`hologram`, byte 190); one corrupt line (byte 292); an unknown content block; an assistant line without `message.model` | 3 events (user message, `Edit` AI edit, AI message with model `unknown`); 2 warnings |
| `half-written-last-line.jsonl` | The last line has no line ending yet | 2 events; the last line is not consumed (next offset 398) |
| `crlf-line-endings.jsonl` | CRLF line endings | 3 events, the same as with LF |
| `history-cwd-on-line-4.jsonl` (T2.9) | `tenet sync --history`: three bookkeeping lines with no `cwd` (as real transcripts start, DECISIONS P2-12a), then a `user` line and an `Edit` line with `cwd` `C:\work\demo` | `cwd` found on line 4; 2 events, 1 AI edit of `src/one.ts` |
| `history-no-cwd-in-64-lines.jsonl` (T2.9) | 64 bookkeeping lines with no `cwd`; the first `cwd` is on line 65 | Skipped by the history import: no `cwd` within 64 lines |
| `history-sibling-repo-old.jsonl` (T2.9) | Like `history-cwd-on-line-4.jsonl`, recorded in the sibling folder `C:\work\demo-old` | Skipped by the history import: its `cwd` is outside the repository |
| `history-future-timestamp.jsonl` (T2.9) | Like `history-cwd-on-line-4.jsonl`, with timestamps in 2099 | The history session's `started_at` is clamped to the import time (P2-12b) |
| `todo-write.jsonl` (T5.3) | **Hand-written, not a real capture** (DECISIONS P5-3 i: no real `TodoWrite` line was available): a user request, then two `TodoWrite` calls in the shape `{todos: [{content, status, activeForm}]}` with their tool results. To be replaced by a redacted real capture when one exists | 1 user message and 2 `TodoWrite` tool calls; next offset 2555. Its newest list gives done "Read src/sum.ts" and next step "Replace var with let" (checked in `tests/Tenet.Handoff.Tests/State/`) |

Also tested in code, without fixture files: a string the parser reads that holds invalid UTF-8 or a lone surrogate
escape (`\ud800`, which a JSON writer leaves when it cuts a string inside an emoji) makes its line malformed; a
UTF-8 byte order mark at offset 0 is skipped; a line over 64 MiB is skipped with a warning once its line ending is
written.

Decided in P10 (SPEC.md §3.2) and tested in code, without fixture files: `isMeta: true` `user` lines (slash-command
expansions, injected notes) and sub-agent (`isSidechain: true`) `user` lines are skipped quietly, since the human did
not type them; a sub-agent's `assistant` edits are AI edits; `Edit` with `replace_all` gives one AI edit, which keeps
the flag, true only for a JSON `true` (DECISIONS P2-2c); `NotebookEdit` is a tool call, not an AI edit. `MultiEdit`
has no special handling: it is not in the current Claude Code hooks reference, so like any other tool name it would
be a tool call.

Known gap, handled by ingest (T1.8), not the parser: an offset past the end of the transcript reads nothing and keeps
the offset; ingest restarts at 0 with a warning (SPEC.md §7.1 step 4).

A lone surrogate escape at the very end of a string (for example `"text…\ud83d"`) is decoded by System.Text.Json as
U+FFFD, so that line is read without a warning; inside a string it makes the line malformed.
