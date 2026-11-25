---
name: tenet-fix-bug
description: Use when fixing a bug, a failing test or unexpected behaviour in the Tenet codebase.
---

# S-8 Fix a bug

Rule ids refer to `docs/requirements/RULES.md`.

1. Reproduce the bug with a failing test (R-TEST-7). No test, no fix.
2. Find the root cause and state it in one sentence.
3. Fix the cause, not the symptom. Do not widen a `catch`, add a retry, loosen a check, or delete, skip or weaken a test to hide it (R-TEST-8).
4. Keep the change to the bug. No refactoring or extra changes in the same commit.
5. Run the `tenet-verify` skill.
6. Commit as `fix(<project>): <what>` with the task id or issue reference.
