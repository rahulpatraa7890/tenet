---
name: tenet-add-cli-verb
description: Use when adding or changing a `tenet` command-line verb or its options in Tenet.Cli (for example tenet check, tenet review, tenet sync).
---

# S-3 Add a CLI verb

Run inside `tenet-implement-task`. Rule ids refer to `docs/requirements/RULES.md`.

1. The verb must be listed in `docs/requirements/SPEC.md` §2. If it is not, stop and use `tenet-blocked`: a new verb needs the owner's approval (R-DOC-1).
2. Create `<Verb>Command` (arguments and options only) and `<Verb>Handler` (calls one service, maps `Result` to an exit code) in `Tenet.Cli` (R-PAT-5).
3. The handler holds no business logic, SQL, git or ast-grep calls (R-SOLID-S). Put behaviour in a service in the right project.
4. Test the service with unit tests, and the handler with one test per exit code in `docs/requirements/SPEC.md` §4.
5. Text output goes through Spectre.Console; `--format json` goes through a source-generated JSON context (R-AOT-3).
6. Nothing but the top-level entry point sets the process exit code (R-ERR-3).
