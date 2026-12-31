# Tenet — Tech Stack (.NET 10)

Tenet is built on **.NET 10 / C# 14**, the current long-term-support release (released November 2025, supported until November 2028).
It ships as **one download**: a Native AOT `tenet` executable for Windows, macOS and Linux with the bundled `ast-grep` binary beside it. Users need Git and nothing else: no .NET runtime, no Node (unless they choose the optional `npx` install).

Items marked **(v2)** are not in the first version. REQUIREMENTS.md §3 is the single source of truth for scope.

## Summary

| Layer | Choice | Why | Alternative |
|---|---|---|---|
| Platform | **.NET 10 LTS**, **C# 14** | Fast, typed, cross-platform; long-term support; mature Native AOT | .NET 11 (newer, C# 15 union types, same support end date; move to it later if unions are wanted) |
| Build output | **Native AOT** `tenet.exe` / `tenet`, with `ast-grep` shipped beside it | Instant start for hook commands; no runtime to install | Framework-dependent `dotnet tool` |
| Solution | One `.slnx` with several projects (see ARCHITECTURE.md §7) | Clear boundaries between capture, agent, checks | One big project |
| CLI | **System.CommandLine** | Official .NET command-line parser | Spectre.Console.Cli (not AOT-friendly) |
| Terminal UI | **Spectre.Console** | Tables, colours and approve / edit / reject prompts | Plain console |
| Capture trigger (v1) | **Hooks**: Claude Code SessionStart / PostToolUse / Stop pass the transcript path; git post-commit records commits; `tenet sync` catches up | No background process to install, start or keep alive | Watcher daemon |
| Background daemon (v2) | **Generic Host** (`Microsoft.Extensions.Hosting`) + `BackgroundService` + **FileSystemWatcher** with debounce | Only for tools that have no hooks | Polling |
| Transcript parsing | **Own parsers** using **System.Text.Json** (source-generated); unknown fields and event kinds are skipped with a warning | Claude Code JSONL (v1), Codex JSONL (v2). These formats are internal and change without notice; open-source tools like continues and baton document them | — |
| Cursor's SQLite (v2) | **Microsoft.Data.Sqlite** (read-only) | Reads Cursor's workspace database | — |
| Local store | **SQLite** via **Microsoft.Data.Sqlite**, plain `SqliteCommand` with small hand-written mappers; WAL mode + busy timeout | One file, no server; no reflection, so it works with Native AOT; safe with several processes writing | Dapper.AOT (standard Dapper relies on runtime reflection and is not AOT-safe); EF Core (not a good fit for Native AOT) |
| Native SQLite library | Statically linked into the executable if the Phase 0 spike proves it; otherwise shipped beside the executable. **v1 (owner decision SF-a, 2026-12-10):** shipped beside the executable (`e_sqlite3.dll`, `libe_sqlite3.so`, `libe_sqlite3.dylib`, from SQLitePCLRaw.lib.e_sqlite3, which Microsoft.Data.Sqlite brings in), and the release archives (T6.1) ship it for every RID. The T0.5 spike did not try static linking, and no package in the graph has a static library for the eight RIDs. CI's AOT job opens a database with the published binary on every RID | Keeps the package small and simple | — |
| Native calls | Only `kernel32!GetShortPathNameW` (Windows 8.3 short names for the tracked-database check, SPEC §5.7), and `kernel32!GetStdHandle` with `kernel32!SetHandleInformation` (clearing the inherit flag of Tenet's own standard handles before a detached `tenet learn` starts, SPEC §6; owner decision 2026-12-11, DECISIONS P2-32), each in its own one file, through source-generated `[LibraryImport]`. In the tests only, and only in `tests/Tenet.Cli.Tests/Benchmark/PosixSpawnLauncher.cs` for the hook-start benchmark on macOS (SPEC §7.23; owner decision 2026-12-31, DECISIONS T4.12-2): `posix_spawn`, its `posix_spawn_file_actions_*` and `posix_spawnattr_*` set-up calls, `poll` and `waitpid` of libSystem, through plain `[DllImport]`, which needs no unsafe code; an architecture test names each of them; `AllowUnsafeBlocks` exists only for that generated code, and an architecture test fails on the `unsafe` keyword in hand-written source (owner decision 2026-11-26) | .NET has no API for short names; on Windows `Process.Start` passes every inheritable handle to the child, so a detached child would keep a hook's output pipes open; on a busy macOS CI runner `Process.Start` itself took 15 to 47 ms (median) of a 100 ms target, before tenet ran any code | — |
| Git | **git CLI** called through `Process` (wrapped in a small `GitClient` class) | Full feature set: log, diff, show, patch-id, notes, worktrees | LibGit2Sharp (native lib, fewer features) |
| AI authorship | Tenet's own record of AI edits from transcripts. Git AI notes (`refs/notes/ai`) are not used in v1, also not for attributing violations (owner decision 2026-12-15, DECISIONS W4-f T5.1-2). Silent corrections (Phase 2) use only Tenet's own record (owner decision 2026-12-10, DECISIONS P2-9) | Know which lines the AI wrote, to find silent corrections and attribute violations | Agent Trace spec |
| Check engine (main) | **ast-grep CLI** (bundled binary, one pinned version), output read as JSON | Structural rules in YAML for 20+ languages; easy for an LLM to write; very fast | Semgrep |
| Check engine (C#, v2) | **Roslyn** analyzers generated from rules | Deeper, type-aware checks for C# projects | ast-grep only |
| Check engine (imports) | ast-grep import patterns (v1); dependency-cruiser / import-linter via CLI (v2) | Layer rules like "routes must not import db" | — |
| Changed-line filter | `git diff` hunks (pre-commit, CI) or the edit's line range (hooks), applied to ast-grep's JSON output | Only new violations are reported, never old code in a touched file | Baseline file |
| LLM access | **Microsoft.Extensions.AI** (`IChatClient`) with OpenAI, Azure OpenAI and **Ollama** (local); **Google Gemini** through its OpenAI-compatible endpoint; **Claude** through the Anthropic Messages API, called directly with source-generated System.Text.Json behind Tenet's own `IChatClient` adapter, which sends the request through a small transport in `LlmHttpClientFactory`, the only file that touches `HttpClient` (DECISIONS P2-26) (the Anthropic C# SDK 13.x uses reflection-based JSON and fails under Native AOT, found in the T0.5 spike; owner decision 2026-11-25); **any OpenAI-compatible base URL** for company gateways (LiteLLM and similar). Proxies (`HTTPS_PROXY`, `NO_PROXY`) and private certificate authorities (`SSL_CERT_FILE`, OS trust store) are honoured. **Packages** (owner decision 2026-12-10, DECISIONS P2-10): exactly `Microsoft.Extensions.AI` and `Microsoft.Extensions.AI.OpenAI` (which bring the `OpenAI` SDK and `System.ClientModel` transitively). `openai`, `azure-openai` (its OpenAI-compatible v1 endpoint), `google`, `ollama` (its `/v1` endpoint) and `openai-compatible` are served through the one OpenAI client; `anthropic` through Tenet's own `IChatClient` adapter and that transport. No `Azure.AI.OpenAI` and no `OllamaSharp`. The version is chosen in the task that adds them (T2.5): the one whose `Microsoft.Extensions.*` dependencies match the pinned 10.0.15 line; the ids are named in `THIRD-PARTY-NOTICES` then | One interface for many models; structured output; works behind a company gateway and proxy | Direct REST calls |
| LLM credentials | Environment variables only (`ANTHROPIC_API_KEY`, `OPENAI_API_KEY`, `AZURE_OPENAI_API_KEY`, `GEMINI_API_KEY`) | The repo config is committed, so it must never hold a key | OS keychain |
| LLM settings | User config file outside the repo (`%APPDATA%\tenet\config.yml`, `~/.config/tenet/config.yml`): provider, endpoint, models, call budget | A repository must not be able to redirect LLM traffic or choose the key; a repo config that tries is rejected | Settings in the repo config |
| Structured output | Typed C# records + JSON schema from System.Text.Json | Rule proposals come back as validated objects | — |
| Clustering | Small model writes a one-line rule statement per correction and assigns it to an existing open or proposed cluster or a new one | No embedding model or vector store to ship | Embeddings + similarity search |
| Secret redaction | Own `Redactor` using gitleaks-style regex rules | Keys and tokens never stored | Call gitleaks CLI |
| MCP server (v2) | **ModelContextProtocol** C# SDK | Any MCP-capable agent can ask Tenet for rules and checks | — |
| Hooks | Claude Code hooks (SessionStart, PostModelSwitch, PreToolUse, PostToolUse, Stop) and Cursor hooks call `tenet hook ...`, each entry with its own 2-second timeout; git pre-commit and post-commit as plain `.git/hooks` scripts. `tenet init` adds to an existing `core.hooksPath`, husky, lefthook or pre-commit-framework setup instead of replacing it | Enforce at the moment of the edit and before commit, with no extra tool to install | lefthook, Husky.Net |
| CI | **GitHub Action** running `tenet check --changed --ci --format github` (v1); fails closed; a generic recipe for GitLab, Azure DevOps and others | Last safety net; cannot be bypassed | — |
| Output formats | text, JSON, GitHub workflow-command annotations (v1); SARIF 2.1.0, JUnit, GitLab Code Quality (later) | Violations appear on the pull request without extra tooling | reviewdog |
| Rule tests | Own runner: each rule's test file lists code it must and must not match; run through the ast-grep engine on snippets | A learned rule can be reviewed and edited safely | `ast-grep test` (needs a project config, which Tenet does not load from the repo) |
| GitHub data (v2) | GitHub REST API via `HttpClient` + source-generated System.Text.Json | Read PR review comments; AOT-safe | gh CLI; Octokit.NET (reflection-based, poor fit for AOT) |
| Config | **YAML** (user config, repo `.tenet/config.yml`, rule files, rule test files) via **YamlDotNet** with its static (source-generated) context | Human-readable, reviewable; no reflection at run time | JSON |
| Logging | **Microsoft.Extensions.Logging** + **Serilog** file sink (`Serilog.Sinks.File`; Serilog pinned to **4.3.0**, because 4.2.0 gives trim warning IL2104 under Native AOT). Tenet's own redacting `ILoggerProvider` replaces `Serilog.Extensions.Logging`, so only redacted text reaches Serilog. `Tenet.Core` references only `Microsoft.Extensions.Logging.Abstractions` | Hooks and CLI log to a rolling file; rules in SPEC.md §5.9 | Console only |
| Testing | **xUnit** + **Verify** (snapshot tests) + fixture transcripts and fixture repos | Parsers and generated rules checked against real samples | NUnit |
| Static rule checks | **Microsoft.CodeAnalysis.BannedApiAnalyzers** with `BannedSymbols.txt`, and .NET's built-in analyzers for the culture rules. A build-time analyzer only (`PrivateAssets="all"`); nothing from it ships in the executable. Added by PLAN.md T1.18 (owner decision 2026-11-27) | Turns R-ARCH-4, R-AOT-2, R-CODE-4, R-ERR-3, R-SOLID-D and R-CODE-11 into build errors (R-ARCH-9); maintained by Microsoft | A source-text architecture test (misses aliases and `using static`) |
| Distribution | GitHub Releases (per-OS archives with a SHA-256 checksum file), **winget**, **Homebrew tap**, npm wrapper (`npx tenet`) with one package per platform in `optionalDependencies`. `tenet` **and the bundled ast-grep** are code-signed on Windows and signed and notarized on macOS. Each release ships `THIRD-PARTY-NOTICES`, `LICENSE` and `SECURITY.md` | Reach both .NET and JS developers; a hook must not be blocked by SmartScreen, Gatekeeper or antivirus; users can verify what they downloaded | `dotnet tool install -g`; build-provenance attestation and SBOM (after v1) |
| Optional UI (v2) | Local dashboard: **ASP.NET Core minimal API** + static HTML/JS, served by `tenet ui` | Review proposals, see model profiles; minimal APIs support Native AOT | Blazor (Blazor Server is not supported with Native AOT; would need a separate non-AOT build) |

## Native AOT rules to follow

- Use **System.Text.Json source generation** for all JSON (no reflection-based serialization).
- Use plain `SqliteCommand` with hand-written mappers; no standard Dapper and no EF Core in the AOT build.
- Use YamlDotNet's static context; no reflection-based YAML (de)serialization.
- Keep external tools (git, ast-grep) as **separate processes**; bundle the pinned ast-grep binary per OS.
- Treat every trim / AOT warning as an error; a library that cannot be made warning-free is replaced.
- Run `dotnet publish -c Release -r <rid> /p:PublishAot=true` in CI for: `win-x64`, `win-arm64`, `osx-arm64`, `osx-x64`, `linux-x64`, `linux-arm64`, `linux-musl-x64`, `linux-musl-arm64`. Native AOT does not cross-compile between operating systems, so each OS builds on its own runner. A Linux AOT binary only runs on the same or a newer glibc than it was built on, so glibc builds use the oldest supported runner image, and Alpine needs the separate musl builds.

**Verify in the Phase 0 spike:** SQLite static linking, YamlDotNet static context, the direct Anthropic Messages API client under AOT, hook start under 100 ms, and whether a Cursor hook can return a failure message to the model.

## LLM usage (where AI is used, and where it is not)

| Task | Uses LLM? | Suggested model tier | What is sent (redacted) |
|---|---|---|---|
| Parse transcripts, read commits | No | — | — |
| Detect "is this a correction?" | Yes | Small/fast model (cheap, runs often) | The user message and the AI edit it refers to |
| Assign a correction to a cluster | Yes | Small model | The correction diff (cut as in SPEC.md §7.4), a chat correction's own rule statement, and the open and proposed clusters' one-line rule statements |
| Infer the rule from a cluster of corrections | Yes | Strong model | The cluster's correction diffs |
| Write the ast-grep rule and its optional fix | Yes | Strong model, then validated by running it | The rule and the correction diffs (or the confirmed examples) |
| Write examples for a rule stated in words (`tenet learn --rule`) | Yes | Strong model; the developer confirms the examples | The statement and the developer's example snippets |
| Backtest the rule | No (runs the check) + small model to judge borderline hits | Small model | The rule and the matched code snippet |
| Run checks on edits | **Never** | — | — |
| Write handoff | **Never** (plain code from stored state: latest request, the agent's todo list, uncommitted AI-edited files, chat corrections already found) | — | — |

## Supported sources, first version vs later

| Source | v1 | Later |
|---|---|---|
| Claude Code transcripts | Yes | — |
| Git commits and diffs | Yes | — |
| Cursor | Enforcement via hooks + pre-commit | Read its chat history |
| Codex, Gemini CLI, OpenCode | — | Yes |
| GitHub PR comments | — | Yes |
