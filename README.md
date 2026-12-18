# Tenet

Tenet learns a project's rules from AI coding sessions and git history, turns them into executable checks, and
enforces them on every AI model's edits.

An LLM agent *proposes and builds* rules (the teacher); plain, deterministic code *enforces* them (the referee).
Nothing is enforced until a developer approves it. Tenet is one Native AOT executable built on .NET 10, with a
pinned [ast-grep](https://ast-grep.github.io/) binary beside it.

> **Status:** in development. Phase 0 (scaffold and technical spikes) of
> [the build plan](docs/requirements/PLAN.md). Not ready for use.

## How it works

1. **Capture.** Claude Code hooks and a git post-commit hook record AI edits and commits into a local SQLite
   database (`.tenet/tenet.db`), with secrets redacted.
2. **Learn** (`tenet learn`, the only step that calls an LLM). Find corrections, where a developer changed or
   rejected AI work; group similar ones; when three independent corrections agree, write an ast-grep rule, validate
   it, and backtest it on the project's history.
3. **Approve** (`tenet review`). The developer approves, edits or rejects each proposed rule. Approved rules live in
   `.tenet/rules/*.yml` and are reviewed in pull requests like code.
4. **Enforce.** Rules run after every AI edit (Claude Code hooks; Cursor hooks built from Cursor's documentation and
   confirmed on a live Cursor before release), at git pre-commit and in CI, in under
   two seconds, with no LLM call. Failures go straight back to the model with the fix.

## Repository map

| Path | What is there |
|---|---|
| [`src/`](src) | The eight product projects; `Tenet.Cli` is the `tenet` executable |
| [`tests/`](tests) | One test project per product project, shared helpers and redacted fixtures |
| [`tools/ast-grep/`](tools/ast-grep) | The pinned ast-grep version and checksums; the build fetches and verifies the binary |
| [`docs/requirements/`](docs/requirements) | The binding documents: requirements, architecture, tech stack, spec, rules, plan |
| [`docs/DECISIONS.md`](docs/DECISIONS.md) | Decision log: every owner decision and major change, newest first |
| [`docs/spikes/`](docs/spikes) | Phase 0 findings |
| [`docs/proposals/`](docs/proposals) | Design proposals and their approval status |
| [`docs/research/`](docs/research) | Background research |
| [`docs/agents/`](docs/agents) | The prompt that starts or resumes an AI coding session |
| [`spikes/`](spikes) | Throw-away Phase 0 experiments |
| [`AGENTS.md`](AGENTS.md) | Rules every AI agent working in this repository must follow |

## Build and test

Prerequisites: the .NET SDK pinned in [`global.json`](global.json), Git 2.45 or newer, and for Native AOT
publishing the platform toolchain (Windows: Visual Studio "Desktop development with C++"; macOS: Xcode command line
tools; Linux: clang and zlib development files).

```
dotnet build                      # zero warnings; the first build downloads and verifies ast-grep
dotnet test                       # all green
dotnet publish src/Tenet.Cli -c Release -r <rid> -p:PublishAot=true   # one native executable
```

`<rid>` is one of `win-x64`, `win-arm64`, `osx-arm64`, `osx-x64`, `linux-x64`, `linux-arm64`, `linux-musl-x64`,
`linux-musl-arm64`. Package versions are locked (`packages.lock.json`), and the build fails on a package with a
known high or critical vulnerability (any severity in a Release build). On Windows, publish from a "Developer PowerShell", or add
`C:\Program Files (x86)\Microsoft Visual Studio\Installer` to `PATH`.

The `Category=HookProcess` tests run the real `tenet hook` against its 2 s budget, so they need the native AOT build:
publish it with `-o artifacts/publish/<rid>` and set `TENET_HOOK_TEST_EXE` to the full path of the `tenet` (or
`tenet.exe`) in that folder. Without it they are skipped; CI always runs them (docs/DECISIONS.md, G1-e).
The `Category=Benchmark` tests (SPEC.md §7.23) time the same AOT build against the 2 s check and 100 ms hook-start
targets on a generated fixture; they also need `TENET_HOOK_TEST_EXE`, and CI runs them only on `merge/queue` and `main`.

## Contributing

Work follows [`AGENTS.md`](AGENTS.md) and the engineering rules in
[`docs/requirements/RULES.md`](docs/requirements/RULES.md): one plan task at a time, test first, a branch per task,
and a review by someone other than the author before `main`. User-visible changes go in
[`CHANGELOG.md`](CHANGELOG.md).

## Licence

[MIT](LICENSE).
Third-party components: [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
