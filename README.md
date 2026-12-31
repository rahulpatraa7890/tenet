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

## Use in GitHub Actions

> There is no Tenet release yet, so the action cannot install one: until the first release, a run stops with
> "could not download SHA256SUMS".

The action at the root of this repository runs `tenet check --changed --ci --format github` on the last commit and
shows each violation as an annotation. A block-mode violation or a failing rule test fails the job, and so does
anything that keeps the check from running.

```yaml
on: pull_request

permissions:
  contents: read

jobs:
  tenet:
    runs-on: ubuntu-latest
    steps:
      - uses: actions/checkout@3d3c42e5aac5ba805825da76410c181273ba90b1 # v7.0.1
        with:
          fetch-depth: 2
      - uses: rahulpatraa7890/tenet@<commit sha>
        with:
          version: 0.1.0
```

- **`fetch-depth: 2` is required.** The check compares the last commit with the one before it (on a pull request, the
  merge commit with the target branch). With the default depth of 1 the action stops at once and says so; it never
  fetches by itself.
- **Use it on `pull_request`.** The check covers one commit, `HEAD^1..HEAD`. On a `push` of several commits
  only the last one is checked, so a violation in an earlier one leaves the job green. On `pull_request_target`,
  `actions/checkout` checks out the target branch, so the pull request's code is never checked and the job is green too.
- A job that runs in a container, Alpine included, needs `bash`, `curl` and `git` in the image.
- Pin the action to a full commit hash, not to a tag or a branch.
- `version` is the release to run. The action downloads its archive for the runner from this repository's releases and
  runs it only when its SHA-256 matches the release's checksum file. The other input, `tenet-path`, runs a locally
  built archive without a checksum; it is there for Tenet's own tests.
- The action needs no permission beyond `contents: read`.
- GitHub shows about 10 annotations of each kind per step; the step's log has all of them.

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
