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

```mermaid
flowchart LR
    subgraph IN["What Tenet reads"]
        CC["Claude Code sessions<br/>(transcripts, via hooks)"]
        GIT["Git history<br/>(commits, via post-commit hook)"]
    end

    DB[("Local store<br/>.tenet/tenet.db<br/>secrets redacted")]
    LEARN["tenet learn<br/>(the only LLM step)<br/>find corrections → cluster →<br/>write ast-grep rule → validate → backtest"]
    CAND["Candidate rules<br/>+ backtest evidence"]
    DEV(["Developer<br/>tenet review:<br/>approve / edit / reject"])
    RULES[".tenet/rules/*.yml<br/>+ AGENTS.md block<br/>(committed, reviewed in PRs)"]

    subgraph ENF["Enforced checks: plain code, no LLM, under 2 s"]
        HOOK["AI tool hooks<br/>(Claude Code, Cursor)"]
        PRE["git pre-commit"]
        CI["CI<br/>tenet check --changed --ci"]
    end

    CC --> DB
    GIT --> DB
    DB --> LEARN --> CAND --> DEV
    DEV -- "approve" --> RULES
    RULES --> HOOK
    RULES --> PRE
    RULES --> CI
    HOOK -- "rule broken: rule, file:line, fix<br/>back to the model" --> MODEL["AI model"]
```

Nothing reaches `.tenet/rules/` without a developer's approval. A developer marks a false alarm with `tenet wrong`;
a rule with too many false alarms is demoted on that developer's machine only. Tenet never promotes a rule by itself.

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
| [`docs/demo/`](docs/demo) | Demo video preparation: storyboard, narration script, VHS tapes, assets list |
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

## Contributing

Work follows [`AGENTS.md`](AGENTS.md) and the engineering rules in
[`docs/requirements/RULES.md`](docs/requirements/RULES.md): one plan task at a time, test first, a branch per task,
and a review by someone other than the author before `main`. User-visible changes go in
[`CHANGELOG.md`](CHANGELOG.md).

## Licence

[MIT](LICENSE).
Third-party components: [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
