## Task

<!-- One plan task per pull request (R-GIT-1, R-REV-5). Example: T1.4 — SQLite connection factory and migrations. -->
Task: T

Done when (copied from docs/requirements/PLAN.md):

## What changed and why

<!-- Short. Name the types added or changed, the project each lives in, and the pattern (R-PAT id) each uses. -->

## Evidence from the author

<!-- Paste the real output from this branch. Say what was not run and why. -->

- [ ] `dotnet build` — warnings: , errors:
- [ ] `dotnet test` — passed / total: , skipped:
- [ ] AOT publish (needed when a package, a serialised type or a project was added) — ran / not needed:
- [ ] Each new test was seen failing before the code made it pass (R-TEST-1)
- [ ] `CHANGELOG.md` updated, or nothing a user can see changed (R-VER-6)
- [ ] The task is ticked in `docs/requirements/PLAN.md`

## Review checklist (for the reviewer — not the author; R-REV-1 … R-REV-5)

The reviewer **runs** the build and the tests; reading the diff is not enough (R-REV-2).

- [ ] Ran `dotnet build` and `dotnet test` on this branch: zero warnings, zero failures, nothing newly skipped, the
      architecture test passed (R-ARCH-8); results:
- [ ] The task's "Done when" holds, checked against the evidence and by trying to break it
- [ ] Behaviour matches `docs/requirements/SPEC.md` (sections:)
- [ ] `docs/requirements/RULES.md` checked section by section; findings cite rule ids:
  - [ ] Architecture and project references (R-ARCH), SOLID (R-SOLID), design patterns (R-PAT)
  - [ ] Native AOT: no reflection, no `dynamic`, no suppressed warning (R-AOT)
  - [ ] Code, errors and logging (R-CODE, R-ERR)
  - [ ] Tests: written first, named `FRnn_…` for requirements, nothing deleted, skipped or weakened (R-TEST)
  - [ ] Security: redaction, repository treated as untrusted, no network outside `tenet learn` (R-SEC)
  - [ ] Dependencies: no known vulnerability, lock files current, new dependency justified (R-DEP)
  - [ ] Performance: hook start and run budgets, one ast-grep run per check, timeouts, short transactions (R-PERF)
  - [ ] LLM: calls only in `Tenet.Agent`, prompts as files, typed validated output, no tools offered, budget (R-LLM)
  - [ ] Public contract: verbs, options, exit codes, formats unchanged or versioned (R-VER)
  - [ ] Git: one task per commit, message `<type>(<project>): <what> [T<phase>.<n>]`, no secrets or build output (R-GIT)
  - [ ] Working loop: plan, code and tests in that order; tests run after every step (R-WORK)
- [ ] Documents updated where behaviour changed (R-DOC-2)
- [ ] Only this task's change; nothing unrelated (R-REV-5)
- [ ] Security-sensitive paths (R-REV-4, see `.github/CODEOWNERS`) were reviewed by the owner
- [ ] Every finding is fixed or answered in writing; no test or check was removed to close one (R-REV-3)
