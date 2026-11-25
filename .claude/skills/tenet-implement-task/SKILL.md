---
name: tenet-implement-task
description: Use when implementing any task from docs/requirements/PLAN.md in the Tenet repo, or when asked to "continue", "do the next task" or "start building". This is the outer loop for all Tenet work (S-1); every other tenet-* skill runs inside it.
---

# S-1 Implement a plan task

Follow every step, in order. Do not skip a step because it looks obvious. All rule ids refer to `docs/requirements/RULES.md`.

1. Open `docs/requirements/PLAN.md`. Take the **first unchecked task**, or the task you were given as part of an approved parallel wave (AGENTS.md rule 1). State its id and its "Done when". Do not skip ahead or batch tasks; work on your own branch `task/T<phase>.<n>`.
2. Read the `docs/requirements/SPEC.md` sections and FRs the task names, and the rules in `docs/requirements/RULES.md` that touch it.
3. Write a short design note: the types you will add or change, the project each belongs to, the interface each implements, and the pattern (R-PAT id) each uses. If a type fits no pattern in the table and no existing interface, use the `tenet-blocked` skill.
4. If a more specific skill applies, follow it for the next steps:

   | Task involves | Skill |
   |---|---|
   | A transcript parser | `tenet-add-parser` |
   | A CLI verb | `tenet-add-cli-verb` |
   | A hook adapter or hook event | `tenet-add-hook` |
   | A database table or migration | `tenet-add-table` |
   | An LLM call | `tenet-add-llm-call` |
   | A check engine, noise filter or hit filter | `tenet-add-engine-or-filter` |
   | A bug | `tenet-fix-bug` |

5. Write the failing test(s) first. Name requirement tests `FRnn_…`. Run them and see them fail for the right reason.
6. Write the smallest code that makes them pass.
7. Refactor with tests green. Check SOLID: one reason to change per class; no new `switch` on a kind; dependencies injected through the constructor.
8. Run the `tenet-verify` skill.
9. Tick the task in `docs/requirements/PLAN.md` and commit on the task branch `task/T<phase>.<n>`: `<type>(<project>): <what> [T<phase>.<n>]`. Update `CHANGELOG.md` in the same commit if a user can see the change (R-VER-6). Do not push, and do not merge your own work into `main`: ask for a review by someone other than the author, and by the owner for security-sensitive code (R-REV-1, R-REV-4).
10. Report in this format, with the real numbers from this session:

    ```
    Task:      T<phase>.<n> — <title>
    Design:    <types added/changed → project → pattern id>
    Tests:     <n added>; dotnet test: <passed>/<total>, <skipped> skipped
    Build:     <warnings>, <errors>; AOT publish: <ran / not required> <result>
    Rules:     <any rule that needed care, by id> or "no issues"
    Docs:      <documents updated> or "none"
    Not done:  <anything left, failed or unverified> or "nothing"
    Commit:    <hash> <message>
    ```

If this was the last task of a phase, run the `tenet-close-phase` skill and stop.
