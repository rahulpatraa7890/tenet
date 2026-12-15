# Tenet — Engineering Rules

These rules are binding for every person and every AI agent that changes this repository.
Each rule has an id so a review can cite it ("breaks R-ARCH-3").

Words used: **must** / **must not** = no exceptions without the owner's written approval. **should** = follow unless you write down why not in the commit message.

If a rule blocks a task, stop and ask. Do not work around a rule silently.

---

## 1. Architecture rules (R-ARCH)

| Id | Rule | Why |
|---|---|---|
| R-ARCH-1 | Project references must follow this table and nothing else. | Keeps the teacher (LLM) and the referee (plain code) apart. |
| R-ARCH-2 | `Tenet.Checks`, `Tenet.Hooks`, `Tenet.Handoff`, `Tenet.Profiles`, `Tenet.Capture` and `Tenet.Core` must not reference `Microsoft.Extensions.AI`, any LLM SDK, or `Tenet.Agent`. | Checks and hooks must be fast, free and deterministic. |
| R-ARCH-3 | Only `Tenet.Cli` builds the object graph (composition root). No other project calls `new` on a concrete class from another project. | Dependency inversion; one place to see the wiring. |
| R-ARCH-4 | All I/O goes through an abstraction. `IProcessRunner`, `IGitClient`, `IClock` and the store interfaces are defined in `Tenet.Core`. LLM calls go through `IChatClient` from Microsoft.Extensions.AI, which only `Tenet.Agent` references (R-ARCH-2, R-LLM-1). No direct `Process.Start`, `DateTime.Now`, `SqliteConnection` or `HttpClient` outside the one class that implements the abstraction. | Testable without git, network or a real clock. |
| R-ARCH-5 | A hook must never make an LLM call in its own process. A Stop or post-commit hook may start `tenet learn` as a detached process and return at once. | Hook budget is 2 s; an LLM call cannot fit and must never block the AI tool. |
| R-ARCH-6 | Rule files in `.tenet/rules/` are the source of truth. The `rules` table is an index rebuilt from the files. | Rules are reviewed in pull requests like code. |
| R-ARCH-7 | Nothing marked v2 in REQUIREMENTS.md §3 is built, scaffolded or stubbed in v1. | Scope control. |
| R-ARCH-8 | An architecture test in `Tenet.Core.Tests` reads every `.csproj` and fails the build when R-ARCH-1 or R-ARCH-2 is broken. | Rules that are not tested decay. |
| R-ARCH-9 | The APIs named in R-ARCH-4, R-AOT-2, R-CODE-4, R-ERR-3 and R-SOLID-D are listed in `BannedSymbols.txt` at the repository root, and the build fails on any use of them in `src/` (Microsoft.CodeAnalysis.BannedApiAnalyzers, diagnostic RS0030 as an error). The one class that implements an abstraction is exempted by its own file entry in `.editorconfig` and nowhere else: no `#pragma`, no `SuppressMessage`, no `NoWarn`. In force from PLAN.md task T1.18 (owner, 2026-11-27). | A reviewer cannot see every call; the compiler can. |

**Allowed project references (R-ARCH-1):**

| Project | May reference |
|---|---|
| `Tenet.Core` | nothing in the solution |
| `Tenet.Capture` | Core |
| `Tenet.Checks` | Core |
| `Tenet.Profiles` | Core |
| `Tenet.Handoff` | Core |
| `Tenet.Agent` | Core, Checks (the backtester runs checks) |
| `Tenet.Hooks` | Core, Capture, Checks, Profiles, Handoff |
| `Tenet.Cli` | all of the above |
| `*.Tests` | the project under test, Core, test libraries |

---

## 2. SOLID rules (R-SOLID)

| Id | Principle | Rule in this codebase | Reject in review when |
|---|---|---|---|
| R-SOLID-S | Single responsibility | One class has one reason to change. A parser parses; it does not redact or store. A CLI command handler parses arguments and calls one service; it holds no business logic. | A class name needs "And" or "Manager"; a class is over ~200 lines; a method is over ~40 lines; a handler contains SQL, git or ast-grep calls. |
| R-SOLID-O | Open/closed | A new transcript source, check engine, LLM provider, hook tool, noise filter or hit filter is added as a **new class** that implements an existing interface and is registered in the composition root. Existing classes are not edited. | A `switch` or `if` chain on tool name, engine name, provider name or source kind appears outside a factory/registry. |
| R-SOLID-L | Liskov substitution | Every implementation of an interface passes the same shared contract test class (`<Interface>ContractTests`). No implementation throws `NotSupportedException` or needs the caller to check its concrete type. | A caller uses `is`/`as` on an interface to change behaviour; an implementation skips a contract test. |
| R-SOLID-I | Interface segregation | Interfaces are small and named for one role. One store interface per aggregate (`ISessionStore`, `IViolationStore`, …), never one `IDatabase`. A class depends only on the interfaces it calls. | An interface has more than ~7 members; a test has to fake members it never uses. |
| R-SOLID-D | Dependency inversion | Abstractions live in `Tenet.Core`, except `IChatClient`, which comes from Microsoft.Extensions.AI and is used only in `Tenet.Agent`, and abstractions whose signatures use `IChatClient` (for example a factory that returns one), which live in `Tenet.Agent` for the same reason. Classes receive dependencies through the constructor. No service locator, no static singletons, no `new` of a dependency inside a method. | A class reads a static, calls `IServiceProvider.GetService` outside the composition root, or constructs its own collaborator. |

---

## 3. Design patterns (R-PAT)

Use the pattern named here for the situation named here. Do not add a pattern that is not in this table without the owner's approval (R-PAT-0): a pattern is a cost, and it must pay for itself.

| Id | Pattern | Where it is used | Types |
|---|---|---|---|
| R-PAT-1 | **Strategy** | Interchangeable algorithms chosen at run time | `ITranscriptParser`, `ICheckEngine`, `ICorrectionDetector` (silent / chat), `IModelResolver`, `IModelAttributor`, `IDiagnostic` (doctor checks), LLM provider behind `IChatClient` |
| R-PAT-2 | **Adapter** | Turning an outside format into Tenet's own model | `IHookAdapter` (Claude Code / Cursor / git payload → `HookRequest`), ast-grep JSON → `CheckHit`, git CLI output → `Commit`, `DiffHunk` |
| R-PAT-3 | **Factory / Registry** | Picking a strategy by key, in one place | `ParserRegistry`, `CheckEngineRegistry`, `HookAdapterRegistry`, `ChatClientFactory` |
| R-PAT-4 | **Repository** | All database access | One `Sqlite<Name>Store` per store interface; SQL appears nowhere else |
| R-PAT-5 | **Command** | Each CLI verb | One `<Verb>Command` (arguments) + one `<Verb>Handler` (action) per verb |
| R-PAT-6 | **Pipeline / Chain of responsibility** | Ordered steps that each may drop or change an item | Ingest: parse → redact → store. Silent corrections: `INoiseFilter` chain. Checks: run → `IHitFilter` chain (changed lines, suppression) → report |
| R-PAT-7 | **Decorator** | Adding timeout, retry or logging without touching the inner class | `TimeoutProcessRunner`, `RetryingChatClient`, `BudgetedChatClient` |
| R-PAT-8 | **State (explicit transitions)** | Lifecycles | Rule candidate (proposed → approved / rejected), cluster (open → proposed → closed), violation (open → fixed / wrong / not_wanted / suppressed / bypassed), rule mode (off / shadow / warn / block; only a developer action raises it). One transition function per lifecycle; illegal transitions return an error |
| R-PAT-9 | **Result** | Expected failures | `Result<T>` / `Result` returned for anything that can fail in normal use. Exceptions are only for bugs |
| R-PAT-10 | **Null object** | Optional collaborators | `NoLlmChatClient` when `llm.provider: none`, so callers need no null checks |
| R-PAT-11 | **Composition root** | Wiring | Hand-written in `Tenet.Cli`; a slim graph for `tenet hook` (start under 100 ms), the full graph for other verbs |

---

## 4. Native AOT rules (R-AOT)

| Id | Rule |
|---|---|
| R-AOT-1 | Every project sets `<IsAotCompatible>true</IsAotCompatible>`. Trim and AOT warnings are errors. A warning must not be suppressed; replace the library or the code. |
| R-AOT-2 | No reflection, `dynamic`, `Type.GetType`, `Activator.CreateInstance`, `Expression.Compile`, or runtime code generation. |
| R-AOT-3 | Typed JSON (de)serialisation uses System.Text.Json source generation (`JsonSerializerContext`); `JsonDocument` is allowed for tolerant reading of formats Tenet does not own (transcripts). All YAML uses YamlDotNet's static context. |
| R-AOT-4 | Database access uses plain `SqliteCommand` with hand-written mappers. No standard Dapper, no EF Core. |
| R-AOT-5 | git and ast-grep run as separate processes through `IProcessRunner`. Arguments are passed as an argument list, never as one shell string. |
| R-AOT-6 | A NuGet package is added only if TECH_STACK.md lists it. To add another, update TECH_STACK.md in the same commit and state why. Versions live only in `Directory.Packages.props`. |
| R-AOT-7 | A phase is not done until `dotnet publish -r <rid> /p:PublishAot=true` succeeds with zero warnings on the developer's OS, and CI does the same for all eight RIDs (including the two musl ones). |

---

## 5. Code rules (R-CODE)

| Id | Rule |
|---|---|
| R-CODE-1 | `net10.0`, C# 14, nullable enabled, warnings as errors, file-scoped namespaces, one public type per file, file name = type name. |
| R-CODE-2 | Classes are `sealed` and `internal` unless another project needs them. Data is an immutable `record`; a closed set of cases is an abstract record with sealed derived records. No public mutable fields or setters. |
| R-CODE-3 | No mutable static state. No singletons by `static`. |
| R-CODE-4 | Every async method takes a `CancellationToken` and passes it on. No `.Result`, `.Wait()` or `async void`. |
| R-CODE-5 | No `null` returns for collections (return empty). No magic strings or numbers: tool names, event kinds, statuses and exit codes are constants or enums defined once in `Tenet.Core`. |
| R-CODE-6 | No `catch (Exception)` that swallows. The only top-level catch-all is in `Tenet.Cli` and in the hook entry point, where it logs and applies the fail-open / fail-closed table (SPEC.md §4). One named exception (owner, 2026-11-25): the logger catches any failure of its own while producing or writing a log line and drops that line (SPEC.md §5.9). |
| R-CODE-7 | No commented-out code, no `TODO` without a PLAN.md task id, no dead code, no speculative parameters or options (YAGNI). |
| R-CODE-8 | Names say what a thing is in the domain language of ARCHITECTURE.md (session, event, AI edit, correction, cluster, rule candidate, rule, violation, handoff). Do not invent synonyms. |
| R-CODE-9 | Public types and interface members have a one-line XML doc comment. Other comments explain *why*, never *what*. |
| R-CODE-10 | Time comes from `IClock` in UTC. Paths are normalised to repo-relative forward-slash form at the boundary; code must work on Windows, macOS and Linux. |
| R-CODE-11 | Behaviour never depends on the machine's language settings (owner, 2026-11-27). String comparison and search name `StringComparison.Ordinal` or `OrdinalIgnoreCase`; changing case uses `ToUpperInvariant` / `ToLowerInvariant`; numbers and dates are formatted and parsed with `CultureInfo.InvariantCulture`. Analyzer rules CA1304, CA1305, CA1309, CA1310 and CA1311 are errors in `src/`, in force from PLAN.md task T1.18. |
| R-CODE-12 | Output never depends on the order in which the file system, a dictionary or a set happens to return items (owner, 2026-11-27). Before a list is written to a file, standard output, a hash, a snapshot or an LLM request, it is put in an order the code states: ordinal by path or id unless SPEC.md names another. |

---

## 6. Error handling and logging (R-ERR)

| Id | Rule |
|---|---|
| R-ERR-1 | Expected failures (missing file, bad config, unparseable line, git error, LLM refusal, timeout) return `Result` with an error code from the single `ErrorCode` enum. |
| R-ERR-2 | A transcript line that cannot be parsed is skipped and logged as a warning. Capture must never crash or block the AI tool. |
| R-ERR-3 | Exit codes are exactly those in SPEC.md §4. Nothing else calls `Environment.Exit`. |
| R-ERR-4 | Logs go to the rolling file under `.tenet/logs/` through `ILogger`. `stdout` is reserved for command output and hook responses; warnings for the user go to `stderr`. |
| R-ERR-5 | Logs, error messages and exceptions must never contain secrets, API keys or unredacted transcript text. |

---

## 7. Testing rules (R-TEST)

| Id | Rule |
|---|---|
| R-TEST-1 | Test first. For every behaviour: write a failing test, see it fail, write the code, see it pass. A commit that adds behaviour without a test is rejected. |
| R-TEST-2 | Every functional requirement (FR-1 … FR-27) has at least one test whose name starts with its id, e.g. `FR04_FormattingOnlyChange_IsNotACorrection`. |
| R-TEST-3 | Every interface with more than one implementation has a shared contract test class (R-SOLID-L). |
| R-TEST-4 | Tests never use the network, a real LLM, the real home folder or the real clock. LLM calls use a scripted fake `IChatClient`. Git tests build a throw-away repo in a temp folder. |
| R-TEST-5 | Parsers and generated files (HANDOFF.md, AGENTS.md block, failure messages, rule YAML) are checked with Verify snapshots against fixtures in `tests/fixtures/`. Fixtures must be redacted before they are committed. |
| R-TEST-6 | Every generated ast-grep rule used in a test is run through the real pinned ast-grep binary at least once in the test suite (integration test, may be tagged `Integration`). |
| R-TEST-7 | A bug fix starts with a test that reproduces the bug. |
| R-TEST-8 | A test must not be deleted, skipped or weakened to make a build pass. If a test is wrong, say so and ask. |
| R-TEST-9 | Before every commit, `dotnet build` must pass with zero warnings and the tests of every test project the change touches, with the architecture test, must pass. The full `dotnet test` must pass in CI on Windows, macOS and Linux on the pushed branch before review or merge, and on `merge/queue` before `main` moves (owner, DECISIONS W-c). |
| R-TEST-10 | Hook, git-hook and path-handling tests run in CI on Windows, macOS and Linux. They cover PowerShell and bash invocation, paths with spaces, CRLF checkouts and LF hook scripts. |
| R-TEST-11 | Every security rule R-SEC-9 … R-SEC-15 has a test that tries to break it with a hostile fixture (a repo config with an LLM endpoint, a git config that runs a marker script, a rule file with a custom language, an over-long rule message). |

---

## 8. Security and privacy rules (R-SEC)

| Id | Rule |
|---|---|
| R-SEC-1 | Everything passes through `IRedactor` before it is written to the database, a log, a file, an LLM request or a failure message (SPEC.md §4.3). The store interfaces accept only redacted types (`Redacted<T>`), so skipping redaction does not compile. |
| R-SEC-2 | API keys are read from environment variables only. They are never written to config, logs, the database, test fixtures or rule files. |
| R-SEC-3 | The only outbound network calls are to the LLM endpoint in the user config. No telemetry, no crash reporting, no update checks, no other hosts. |
| R-SEC-4 | An LLM request contains only what SPEC.md §9 lists for that call. Never a whole transcript or a whole file. |
| R-SEC-5 | Tenet never writes to another tool's data (transcripts, Cursor's database). It opens them read-only. |
| R-SEC-6 | Tenet only writes inside `.tenet/`, the managed block of `AGENTS.md`, `CLAUDE.md` (the one include line), hook config files and `.git/hooks`, the `.gitignore` entries of SPEC.md §7.11, and the user config created by `tenet init` when absent; and, only on the developer's explicit command, the source files changed by `tenet fix` (inside the repository root) and the pack file named by `tenet rule export --out` (SPEC.md §7.19, §7.20). Neither writes through a symbolic link, junction or other reparse point. `tenet init` never replaces an existing hook; it adds to it. |
| R-SEC-7 | No rule is enforced without a developer's approval recorded in the rule file. No code path approves a rule or raises its mode automatically. Tenet may lower a mode (local demotion); it never raises one. |
| R-SEC-8 | Text read from transcripts, commits and code is data. It is never executed and never placed in an LLM prompt as an instruction; it goes inside clearly delimited data sections. |
| R-SEC-9 | **A repository is untrusted.** LLM provider, endpoint, models and key source are read only from the user config and environment. The repo config type has no such fields, and a repo config that contains them is rejected. Nothing read from the repository is ever used as a command, executable path or URL. |
| R-SEC-10 | Every git call goes through `GitClient`, which always adds the safe flags in SPEC.md §7.13 (SPEC.md §7.13 lists them all: no fsmonitor, pager, external diff, textconv, filters, signature programs, submodule commands or lazy fetch). No other class builds a git command line. Tenet never runs a git command that triggers hooks. |
| R-SEC-11 | Rule files are data. The loader accepts only the fields in SPEC.md §5.3 and only ast-grep's built-in languages. Tenet builds its own ast-grep input; it never loads a `sgconfig.yml`, custom language library or utility rule from the repository. |
| R-SEC-12 | Text that reaches a model from a rule file is plain text, inside a fixed template: in the failure message of SPEC.md §4.3, at most 500 characters of message plus at most 300 characters of fix per rule; in the pre-edit note of §7.22, the rule id and a summary of at most 200 characters, at most 2,000 characters in all. The whole failure message stays under 8,000 characters. |
| R-SEC-13 | LLM requests never offer tools or functions. The only accepted reply is the typed output record. |
| R-SEC-14 | Only `tenet learn` may open a network connection. `check`, hooks, `doctor`, `review` and every other verb (including `init`, `fix`, `rule export`, `rule import`, `sync --history` and `profiles --scorecard`) work fully offline; a test enforces this. |
| R-SEC-15 | The only command strings Tenet writes into any hook config are the fixed `tenet hook <tool> <event>` forms, each with a timeout and the Tenet marker (in a shell hook script, the pre-commit line adds only `|| exit $?`; in JSON hook configs, which have no comments, the exact fixed command string is the marker). |
| R-SEC-16 | Every read of data Tenet does not own (files in the repository, config, rule files, rule packs, transcripts, hook input, the output of git and ast-grep) has a size limit written in SPEC.md (owner, 2026-11-27). The limit is enforced while reading and never trusts a reported length; input over the limit is never read into memory first. It is an expected failure (R-ERR-1), handled by the fail-open / fail-closed table of SPEC.md §4. Each limit has a test with input just over it. Where SPEC.md names no limit for a read, stop and ask (S-11). Reads that exist today are brought in line by PLAN.md task T1.19. |
| R-SEC-17 | A file Tenet writes, other than the database and the log files, is replaced as a whole and never rewritten in place (owner, 2026-11-27): the new content goes to a temporary file in the same folder, which is then moved over the old one, keeping the old file's Unix permissions. A crash or a kill at any moment leaves the old file or the new one, never part of one. The link checks of R-SEC-6 apply before the move. Writes that exist today are brought in line by PLAN.md task T1.19. |

---

## 9. Performance rules (R-PERF)

| Id | Rule |
|---|---|
| R-PERF-1 | `tenet hook` starts in under 100 ms and finishes in under 2 s. It uses the slim composition root and no Generic Host. Tenet enforces the 2 s budget itself and also sets `timeout` in every hook entry it writes. Both numbers are measured by a CI test on all three operating systems. |
| R-PERF-2 | Capture reads only new transcript bytes (stored offset). It never re-reads a whole transcript in a hook. |
| R-PERF-3 | The check runner starts ast-grep once per check run with all applicable rules, not once per rule. |
| R-PERF-4 | Every external process and every LLM call has a timeout. On timeout, apply the fail-open / fail-closed table. |
| R-PERF-5 | Every database write is one short transaction. The connection uses WAL mode and a busy timeout. |

---

## 10. LLM rules (R-LLM)

| Id | Rule |
|---|---|
| R-LLM-1 | LLM calls exist only in `Tenet.Agent`. |
| R-LLM-2 | Every call returns structured output into a typed record, validated before use. Invalid output is retried at most twice, then recorded as a failure. |
| R-LLM-3 | Prompts live as text files under `src/Tenet.Agent/Prompts/`, embedded as resources, one file per call. No prompt text inside C# code. |
| R-LLM-4 | Model names come from config. No model name is hard-coded. |
| R-LLM-5 | A generated rule is trusted only after it parses, runs, hits every invalid candidate example and no valid one (SPEC.md §7.5): for a learned rule, the "before" and "after" side of every correction in its cluster. |
| R-LLM-6 | Each `tenet learn` run has a call budget from config. When the budget is used up, the run stops cleanly and resumes next time. |

---

## 11. Git and documentation rules (R-GIT, R-DOC)

| Id | Rule |
|---|---|
| R-GIT-1 | One PLAN.md task per commit. Message: `<type>(<project>): <what> [T<phase>.<n>]`, type one of feat, fix, test, refactor, docs, build, chore. |
| R-GIT-2 | Never commit with failing tests or warnings. Never use `--no-verify`. Never force-push, rewrite published history, or push without the owner asking. |
| R-GIT-3 | Never commit secrets, real transcripts, `.tenet/tenet.db`, `HANDOFF.md` or build output. |
| R-DOC-1 | The documents in `docs/requirements/` are the source of truth. Code that differs from them is wrong, unless the document is changed first, in its own commit, with the owner's approval. |
| R-DOC-2 | When a task changes behaviour described in a document, the document is updated in the same commit. |
| R-DOC-3 | PLAN.md is updated in the same commit as the task it tracks: tick the box, nothing else. |

---

## 12. Working loop rules (R-WORK)

Added at the owner's request on 2026-11-25.

| Id | Rule |
|---|---|
| R-WORK-1 | Every feature or change follows **plan → code → run tests**. Write a short plan (design note) first, then the code, then run the tests. The change is kept and committed only when the tests pass. |
| R-WORK-2 | Write and run the test cases after **every single piece of work**, not only at the end of a task. Never move on to the next step with a failing or unrun test. |
| R-WORK-3 | After every completed piece of work, the agent saves its progress to its persistent memory: what was done, decisions made, open problems and the next step. |
| R-WORK-4 | Every owner decision and every major change to the plan or the documents is recorded in `docs/DECISIONS.md` in the same commit (owner request, 2026-11-25). A proposal waiting for the owner is listed there as Proposed. |

---

## 13. Dependency rules (R-DEP)

Added at the owner's request on 2026-11-25. Tenet reads source code and transcripts, so a bad dependency is a direct risk to its users.

| Id | Rule |
|---|---|
| R-DEP-1 | Every build checks all NuGet packages, direct and transitive, for known vulnerabilities (NuGet audit with `NuGetAuditMode=all`). A known vulnerability of high or critical severity fails the build; lower ones fail the release build. |
| R-DEP-2 | Package versions are locked. Lock files (`packages.lock.json`) are committed, and CI restores in locked mode, so a build can never pull a version nobody reviewed. |
| R-DEP-3 | The bundled ast-grep binary is downloaded only from its official release, at the version in `tools/ast-grep/VERSION`, and its SHA-256 checksum is checked against a value committed in the repo. A mismatch fails the build. |
| R-DEP-4 | GitHub Actions used in workflows are pinned to a full commit hash, not a tag. Workflows get the smallest permissions they need. |
| R-DEP-5 | A new dependency needs a written reason in TECH_STACK.md (R-AOT-6), an active maintainer, a licence compatible with Tenet's, and an entry in `THIRD-PARTY-NOTICES`. Prefer the standard library over a new package. |
| R-DEP-6 | A vulnerability is never silenced. If no fixed version exists, stop and ask the owner; an accepted exception is written down with its reason and a review date. |

---

## 14. Code review rules (R-REV)

Added at the owner's request on 2026-11-25.

| Id | Rule |
|---|---|
| R-REV-1 | From PLAN.md task T0.10 onward, each task is committed on its own branch `task/T<phase>.<n>`. It reaches `main` only after a review by someone other than its author: the owner, another developer, or a separate AI agent that starts with fresh context and did not write the change. |
| R-REV-2 | The reviewer checks the change against the task's "Done when", SPEC.md and every section of this file, and cites rules by id. The reviewer runs the build and the tests; reading the diff is not enough. |
| R-REV-3 | Every finding is either fixed or answered in writing. The author does not close a finding by deleting or weakening a test or a check (R-TEST-8). |
| R-REV-4 | Changes to security-sensitive code need the **owner's** review, not only an agent's: `GitClient`, config loading, the rule file loader, the rule pack reader and writer, the `tenet fix` file writer, the history importer, hook adapters (including the pre-edit note) and anything `tenet init` writes, the HANDOFF.md writer, redaction, LLM request building, and release or CI workflows. |
| R-REV-5 | A review covers one task. A change that mixes several tasks or unrelated edits is sent back to be split (R-GIT-1). |
| R-REV-6 | A commit reaches `main` on GitHub only after CI was green on that exact commit: build and test on Windows, macOS and Linux, and the AOT publish for all eight RIDs (owner, 2026-11-27). The merge result is pushed to a branch first; `main` is then fast-forwarded to it. GitHub branch protection on `main` enforces this (required status checks, no force push, no deletion). Only the owner can turn it on; the rule is in force from the day the owner does, and that date is recorded in `docs/DECISIONS.md`. |

---

## 15. Versioning rules (R-VER)

Added at the owner's request on 2026-11-25. People put Tenet in hooks and CI, so a silent change in behaviour breaks their work.

| Id | Rule |
|---|---|
| R-VER-1 | Tenet uses semantic versioning: `MAJOR.MINOR.PATCH`. The version comes from one place in the build and is what `tenet --version` prints. |
| R-VER-2 | The **public contract** is: CLI verbs and options, exit codes, the `--format json` schema, config keys, the rule file and rule test file formats (including the `learned_from` kinds), the rule pack format, the hook command strings, and the text markers Tenet writes into other files. |
| R-VER-3 | A change that breaks the public contract needs a new major version. Before 1.0, a breaking change is allowed in a minor version, but never in a patch. |
| R-VER-4 | Nothing in the public contract is removed without warning. It is first marked deprecated, prints a warning that names the replacement for at least one minor version, and is removed only in the next major version. |
| R-VER-5 | Files carry a `version` field. A newer Tenet reads older config and rule files. The database only moves forward through numbered migrations; an older Tenet that meets a newer database stops with a clear message and changes nothing. |
| R-VER-6 | `CHANGELOG.md` is updated in the same commit as any change a user can see, under Added, Changed, Deprecated, Removed, Fixed or Security. |

---

## 16. Enforcement rules (R-ENF)

Added at the owner's request on 2026-11-27. A rule that only a reviewer checks is forgotten sooner or later (the reason behind R-ARCH-8).

| Id | Rule |
|---|---|
| R-ENF-1 | Every rule in this file is enforced by one of: the **compiler** (breaking it does not compile), the **build** (an analyzer or a build step), a **test**, **CI**, or **review**. The enforcement index below lists every rule enforced by something other than review. A rule that is not in the index is checked by review only. |
| R-ENF-2 | A row is added to the index only after the check was seen to fail on a deliberate break of the rule, as T0.3 did for R-ARCH-8. The row is added in the same commit as the check. |
| R-ENF-3 | A new rule added to this file names how it is enforced. Review-only is allowed when a mechanical check is not possible, or costs more than it saves, and the rule says so. |

**Enforcement index (R-ENF-1):**

| Rule | Enforced by | Where |
|---|---|---|
| R-ARCH-1, R-ARCH-2 | test | The architecture test in `Tenet.Core.Tests` (PLAN.md T0.3) |
| R-DEP-1 | build | NuGet audit in `Directory.Build.props` (T0.10) |
| R-DEP-2 | CI | Locked restore (T0.10) |
| R-DEP-3 | build | SHA-256 check of the ast-grep binaries (T0.11) |
| R-VER-1 | test | `tenet --version` equals the build's version (T0.12) |
| R-ARCH-9, and the APIs named in R-ARCH-4, R-AOT-2, R-CODE-4, R-ERR-3 and R-SOLID-D | build | RS0030 from Microsoft.CodeAnalysis.BannedApiAnalyzers with `BannedSymbols.txt`, error in `src/`, exemptions per file in `.editorconfig`; the probe build in `StaticRuleCheckTests` (`Tenet.Core.Tests`) proves each entry of `BannedSymbols.txt` fails and each exempted class does not (T1.18). Not covered: `dynamic`, `async void`, reflection other than the banned APIs, static singletons, `AsyncWaitHandle.WaitOne` and `GetAwaiter().GetResult()`; an exempted file is exempt from every banned API, not only its own (the exempted files are reviewed through CODEOWNERS) |
| R-CODE-11 | build | CA1304, CA1305, CA1309, CA1310 and CA1311 as errors in `src/` (`.editorconfig`); proven by the same probe build (T1.18). Not covered: string interpolation, concatenation, and `Append` / `Write` of numbers and dates; review |
