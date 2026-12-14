# AGENTS.md — rules for every AI agent working in this repository

You are building **Tenet**: a tool that learns a project's rules from AI coding sessions and git history, turns them into executable checks, and enforces them on every AI model's edits. .NET 10, C# 14, one Native AOT executable.

These instructions are binding. They apply to every agent and every model, in every tool.

## 1. Read before you write

Read these, in this order, at the start of every session. Do not write code before you have.

| # | Document | Answers |
|---|---|---|
| 1 | `docs/requirements/REQUIREMENTS.md` | What v1 must do, how well, and what is out of scope |
| 2 | `docs/requirements/ARCHITECTURE.md` | Components, data model, folder and project layout |
| 3 | `docs/requirements/TECH_STACK.md` | Which libraries and tools are allowed |
| 4 | `docs/requirements/SPEC.md` | Exact behaviour: verbs, hooks, exit codes, file formats, algorithms, acceptance |
| 5 | `docs/requirements/RULES.md` | Binding engineering rules: architecture, SOLID, design patterns, AOT, tests, security |
| 6 | `docs/requirements/PLAN.md` | The ordered task list; what to do next |
| 7 | `docs/requirements/SKILLS.md` | Index of the step-by-step playbooks (S-1 … S-11). Each one is a Claude Code skill in `.claude/skills/<name>/SKILL.md`; in other tools, open that file and follow it |
| 8 | `docs/DECISIONS.md` | Every owner decision and major change so far, newest first; what is still waiting for the owner |

**If documents disagree:** do not pick one. Stop and report it (SKILLS.md S-11). Until the owner answers, scope follows REQUIREMENTS.md and behaviour follows SPEC.md.

## 2. Hard rules

Breaking any of these makes the work unacceptable, whatever else it achieves. Full text and reasons are in `docs/requirements/RULES.md`.

1. **Tasks in plan order.** Take the first unchecked task in PLAN.md. Do not skip, reorder, merge or add tasks. **Parallel waves** (owner approval, 2026-11-25): several tasks may run at the same time only when none needs another one's unmerged work. Each one has its own agent, its own branch `task/T<phase>.<n>`, its own git worktree and its own review, and they are merged into `main` one at a time, in plan order within the wave.
2. **Stay in scope.** Build only what the current task and v1 scope require. Nothing marked v2. No extra features, options, abstractions or "while I'm here" changes.
3. **Documents first.** Code must match the documents. If the code needs to differ, the document changes first, with the owner's approval.
4. **Test first.** Write the failing test, watch it fail, then write the code. Never delete, skip or weaken a test to get a green build.
5. **SOLID is mandatory** (RULES.md §2). One responsibility per class; extend by adding a class, not by editing a `switch`; small interfaces; dependencies injected through constructors; abstractions in `Tenet.Core`.
6. **Use the named design patterns** (RULES.md §3) for the named situations, and no others without approval.
7. **Respect the project boundaries** (RULES.md §1). Checks and hooks never reference LLM code. Only `Tenet.Cli` wires objects together.
8. **No LLM call when checking or in a hook.** LLM calls exist only in `Tenet.Agent`.
9. **Native AOT clean.** No reflection, no `dynamic`, no unlisted packages, zero trim/AOT warnings, no suppressed warnings.
10. **Redact before storing, logging or sending.** Never write a secret or API key anywhere. Keys come from environment variables only.
11. **Fail open in hooks, fail closed in CI**, exactly as SPEC.md §4 says. Tenet must never break the user's AI tool.
12. **Nothing is enforced without a developer's approval.** No code path approves a rule or raises its mode by itself. Tenet may demote a rule; it never promotes one.
12a. **A repository is untrusted data** (RULES.md R-SEC-9 … R-SEC-15). Nothing read from a repo is ever used as a command, path to execute, URL or LLM setting. All git calls go through the hardened `GitClient`. Rule files are data only. LLM calls offer no tools. Only `tenet learn` touches the network.
13. **Zero warnings, all tests green.** Before every commit: zero build warnings and the tests of every project the change touches green. Before review, merge or `main`: the full suite green in CI on all three operating systems (DECISIONS W-c). Never use `--no-verify`. Never push, force-push or rewrite history unless the owner asks.
13a. **Branch and review** (RULES.md R-REV). From task T0.10 on, commit each task on its own branch `task/T<phase>.<n>`. It reaches `main` only after review by someone other than its author. Never review or merge your own work. Security-sensitive code (R-REV-4) needs the owner's review.
13b. **Safe dependencies** (RULES.md R-DEP). No package with a known vulnerability, versions locked, no new dependency without a written reason. Never silence a vulnerability warning.
13c. **Keep the public contract** (RULES.md R-VER). Do not change or remove a CLI verb, option, exit code, config key, file format or hook command without following the versioning rules. Update `CHANGELOG.md` with every change a user can see.
14. **Report honestly.** Say exactly what you ran and what it printed. If something failed, was skipped or was not verified, say so. Never claim "done" or "passing" without having run the commands in this session.
15. **Do not guess.** If something is unclear, missing, or contradicts a rule, stop and ask (S-11).

## 3. Working loop

For every task, follow SKILLS.md **S-1**:

1. Pick the task → 2. read its spec and rules → 3. name the types, projects and patterns → 4. failing test → 5. minimal code → 6. refactor → 7. verify (S-9) → 8. tick PLAN.md and commit on the task branch → 9. report and ask for review.

One task per commit: `<type>(<project>): <what> [T<phase>.<n>]`.

## 4. Definition of done

A task is done only when **all** of these are true:

- [ ] Its "Done when" in PLAN.md holds.
- [ ] New behaviour is covered by tests written first; requirement tests are named `FRnn_…`.
- [ ] `dotnet build`: zero warnings; tests of the touched projects green locally; full `dotnet test` green in CI on all three operating systems; zero failures, nothing newly skipped.
- [ ] The architecture test passes.
- [ ] AOT publish is warning-free (when the task added a package, a serialised type or a project).
- [ ] No rule in RULES.md is broken; no change outside the task.
- [ ] Documents updated where behaviour changed; the task is ticked in PLAN.md.
- [ ] No known vulnerability reported by the package audit; lock files up to date.
- [ ] `CHANGELOG.md` updated if a user can see the change.
- [ ] Committed with the task id, on the task branch.
- [ ] Reviewed by someone other than the author before it reaches `main`.

## 5. Commands

```
dotnet build                                                     # zero warnings
dotnet test                                                      # all green
dotnet publish src/Tenet.Cli -c Release -r <rid> /p:PublishAot=true   # zero warnings
```

`<rid>` is one of `win-x64`, `win-arm64`, `osx-arm64`, `osx-x64`, `linux-x64`, `linux-arm64`, `linux-musl-x64`, `linux-musl-arm64`.

## 6. Stop and ask the owner when

- Two documents conflict, or a document is wrong or silent on something you need.
- A rule makes the task impossible, or a library turns out not to be AOT-safe.
- You would need a new package, pattern, CLI verb, config key, table or LLM input.
- A package has a known vulnerability with no fixed version, or a change would break the public contract (R-VER-2).
- The task touches security-sensitive code (R-REV-4): the owner must review it.
- The task needs something that is v2.
- A phase gate is reached (S-10). Never start the next phase on your own.
- Anything destructive or outward-facing: deleting files you did not create, changing git history, pushing, publishing a release.

## 7. What you may never do

- Edit files outside this repository, or another tool's data.
- Add telemetry, update checks, or any network call other than to the configured LLM provider.
- Commit secrets, real unredacted transcripts, `.tenet/tenet.db`, `HANDOFF.md` or build output.
- Leave commented-out code, dead code, or a `TODO` without a task id.
- Change `docs/requirements/RULES.md`, this file, or the scope table in REQUIREMENTS.md without the owner's explicit approval.
