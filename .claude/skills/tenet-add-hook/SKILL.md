---
name: tenet-add-hook
description: Use when adding or changing a hook adapter or hook event in Tenet.Hooks (Claude Code, Cursor or git hooks handled by `tenet hook <tool> <event>`), or the hook setup written by `tenet init`.
---

# S-4 Add a hook adapter or hook event

Run inside `tenet-implement-task`. Rule ids refer to `docs/requirements/RULES.md`.

1. Confirm the tool's payload fields and exit-code meaning from its **official documentation**, not from memory. Write what you found in `docs/spikes/`. If it differs from `docs/requirements/SPEC.md` §3–§4, use `tenet-blocked`.
2. Save a real payload as a fixture.
3. Create or extend `<Tool>HookAdapter : IHookAdapter` in `Tenet.Hooks` (R-PAT-2). Only the adapter knows the tool's payload shape and exit codes.
4. Pass `IHookAdapterContractTests`:
   - bad payload → fail open;
   - violations → the tool's "tell the model" channel;
   - internal failure or timeout → fail open with a one-line warning;
   - the model-facing message has no `tenet wrong` line;
   - no LLM call in the hook process (R-ARCH-5).
5. Wire it in the **slim** composition root. Measure start time; it must stay under 100 ms, and the whole hook under 2 s (R-PERF-1).
6. Add the hook config to `tenet init`, merged into the existing config, with a test that running `init` twice changes nothing. The entry is exactly `tenet hook <tool> <event>` with a `timeout` and the Tenet marker (R-SEC-15).
7. Add the matching removal to `tenet uninstall` and a check to `tenet doctor`; test that `uninstall` restores the config byte-for-byte.
8. If another tool also loads this hook config (Cursor loads Claude Code hooks), add a test that the same edit delivered twice records one violation.
9. Run the hook tests on Windows, macOS and Linux (R-TEST-10).
