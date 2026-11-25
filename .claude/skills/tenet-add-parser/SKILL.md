---
name: tenet-add-parser
description: Use when adding or changing a transcript parser in Tenet.Capture (an ITranscriptParser for Claude Code, Cursor, Codex or another AI tool's session format).
---

# S-2 Add a transcript parser

Run inside `tenet-implement-task`. Rule ids refer to `docs/requirements/RULES.md`.

1. Put a real, **redacted** sample of the format in `tests/fixtures/transcripts/<tool>/`.
2. Create `<Tool>TranscriptParser : ITranscriptParser` in `Tenet.Capture`. Do not edit other parsers (R-SOLID-O).
3. Add it to `ITranscriptParserContractTests`. The contract tests must pass unchanged:
   - reads from a byte offset;
   - consumes only complete lines (a half-written last line waits for the next call);
   - ignores unknown fields;
   - skips an unknown event kind and a corrupt line with a warning (R-ERR-2);
   - never throws on bad input.
4. Add a Verify snapshot test of the events produced from the fixture.
5. Register it in `ParserRegistry` in the composition root. That is the only existing file you touch.

Behaviour reference: `docs/requirements/SPEC.md` §7.1.
