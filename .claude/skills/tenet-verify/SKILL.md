---
name: tenet-verify
description: Use before every commit in the Tenet repo, and before saying a task is done, fixed or passing. Runs the build, tests, architecture test, AOT publish and a rules review of the diff.
---

# S-9 Verify before commit

Run every step and read the output. Do not claim success from memory. Rule ids refer to `docs/requirements/RULES.md`.

1. `dotnet build` — zero warnings, zero errors.
2. `dotnet test` on every test project the change touches, plus the architecture test — all pass; none skipped that were not skipped before. After pushing the branch, the full suite must pass in CI on all three operating systems before review or merge (DECISIONS W-c): watch the run and report its id and result.
3. `dotnet publish src/Tenet.Cli -c Release -r <your rid> /p:PublishAot=true` — zero warnings. Required when the task added a package, a serialised type or a new project, and always before closing a phase (R-AOT-7).
4. The architecture test passes (R-ARCH-8).
5. Review `git diff` against `docs/requirements/RULES.md`:
   - no forbidden project reference; no LLM reference outside `Tenet.Agent`;
   - no reflection, `dynamic` or unlisted package;
   - no hard-coded model name, secret or API key;
   - nothing read from a repository used as a command, executable path, URL or LLM setting; no git command line built outside `GitClient` and `GitIndex`, which share one hardened builder; no network use outside `tenet learn` (R-SEC-9 … R-SEC-15);
   - no `switch` on a kind outside a registry; no new static state;
   - no commented-out code, dead code, or `TODO` without a task id;
   - no change outside the task.
6. Documents are updated if behaviour changed (R-DOC-2).
7. Dependencies (R-DEP): the build's package audit reports no known vulnerability; lock files are up to date and restore works in locked mode; any new package has its reason in `docs/requirements/TECH_STACK.md` and an entry in `THIRD-PARTY-NOTICES`. Never silence an audit warning.
8. Public contract (R-VER): no CLI verb, option, exit code, config key, file format or hook command was changed or removed outside the versioning rules; `CHANGELOG.md` is updated if a user can see the change.

If any step fails, fix it and start again from step 1.

Report the real results: counts of tests passed, failed and skipped, and warning counts. If a step could not be run, say so; do not report it as passed.
