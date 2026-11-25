# Phase 0 report — Spike

Date: 2026-11-25. Written per `.claude/skills/tenet-close-phase` (S-10). All 13 tasks (T0.1 … T0.13) are ticked in
`docs/requirements/PLAN.md` and merged into `main` (last merge 7395962, folder record c66534e).

**Gate 0 result: closed by the owner on 2026-11-25.** The owner decided the open items (TypeScript, MIT) and started Phase 1. The GitHub Actions run was still not observed at that point; that item stays open below.

## What was built

- Solution scaffold: `Tenet.slnx`, eight v1 `src/` projects, one test project per source project, central package
  versions, warnings as errors, `IsAotCompatible`, SDK pinned in `global.json` (T0.1, T0.2).
- Architecture test enforcing R-ARCH-1 and R-ARCH-2 on every `.csproj` (T0.3).
- `tenet --version` as a Native AOT executable, and a CI workflow: build and test on Windows, macOS, Ubuntu 22.04;
  AOT publish for all eight RIDs, musl in an Alpine container pinned by digest (T0.4).
- Dependency safety: NuGet audit of direct and transitive packages, lock files for all 16 projects, locked restore in
  CI, actions pinned to commit hashes with read-only permissions (T0.10).
- ast-grep 0.51.3 from the official release, fetched and checked against committed SHA-256 values at build time
  (T0.11). Versioning base `0.1.0` and `CHANGELOG.md` (T0.12). Pull request template and CODEOWNERS (T0.13).
- Spikes with findings: Native AOT with SQLite, YAML, JSON and the LLM clients (T0.5); hook start time (T0.6);
  ast-grep (T0.7); Claude Code and Cursor hook facts (T0.8); first real transcript fixture (T0.9).
- Owner-requested work outside the plan: working-loop rules R-WORK; LLM cost pipeline (minimum approved, SPEC §9.1);
  professional folder layout and `README.md`; folders for security-sensitive code (ARCHITECTURE §7).

## Verification at close (S-9, clean `bin`/`obj`, `CI=true`, SDK 10.0.404, Windows x64)

| Check | Result |
|---|---|
| `dotnet build -c Release` (locked) | 0 warnings, 0 errors |
| `dotnet build` (Debug, locked) | 0 warnings, 0 errors |
| `dotnet test -c Release` | 17 passed, 0 failed, 0 skipped (Tenet.Core.Tests 15, Tenet.Cli.Tests 2) |
| Architecture test (`RArch8_EveryProjectFile_FollowsReferenceRules` and rule tests) | 15/15 passed |
| AOT publish `win-x64` with `-warnaserror` | 0 warnings; `tenet.exe` 3,086,336 bytes; prints `0.1.0` |
| Rules scan of `src/` and `tests/` | no reflection, `dynamic`, suppressed warning, `TODO`, clock or network use; packages: System.CommandLine 2.0.15 plus test libraries |

## Gate 0, item by item

| Gate item | Status | Evidence |
|---|---|---|
| All spikes have a findings file | **Met** | `docs/spikes/aot-libraries.md` (T0.5), `hook-start-time.md` (T0.6), `ast-grep.md` (T0.7), `hooks.md` + `payloads/` (T0.8), `tests/fixtures/claude-code/README.md` (T0.9) |
| Every [verify] mark in SPEC.md is resolved | **Met** | `grep "[verify]" SPEC.md` finds only the definition line. Claude Code items confirmed with live payloads. Cursor items and the `PostModelSwitch` live payload: resolved by owner decision (2026-11-25) as documentation-confirmed now, live capture in T4.8 and T1.13 |
| CI runs the dependency audit and locked restore | **Configured, not evidenced** | `Directory.Build.props` (audit, lock files, locked mode when `CI=true`), `ci.yml` sets `CI: "true"`. Proven locally: tampered lock file fails (NU1004/NU1403); `Newtonsoft.Json 12.0.1` fails NU1903. **No GitHub Actions run has been observed** (private repo, no `gh` CLI here) |
| Tasks from T0.10 on were reviewed before reaching `main` | **Met** | T0.10 – T0.13 and the layout change each reviewed by a fresh-context agent before merge, findings fixed; T0.10, T0.11, T0.13 also reviewed and approved by the owner (R-REV-4); every merge on the owner's instruction |
| Owner decided the open items blocking Phase 1 | **Met** | All decided 2026-11-25: Cursor fallback (option 1), first check language **TypeScript**, licence **MIT** (REQUIREMENTS.md §7) |

## Open problems

1. **CI never observed.** The T0.4 Done-when ("workflow is green") and the CI part of T0.10 rest on local evidence and
   owner approval. Needed: a look at the Actions tab, or the GitHub CLI on this machine.
2. ~~Two owner decisions~~: decided (TypeScript, MIT).
3. **macOS, Linux and musl** are covered only by CI (AOT publish, the ast-grep `chmod`, the version test running
   `tenet` without `.exe`).
4. **First launch of a new exe** takes 240–290 ms on Windows (Defender check), once per install; re-measure after
   signing (T6.2).
5. **`Tenet.docx`** is still at the repository root: Word holds a lock on it. It moves to `docs/research/` when closed.
6. **For T6.1:** run the ast-grep checksum check also when the binary is copied into the publish output, since
   `publish --no-build` skips the build-time check; ship `e_sqlite3` beside `tenet` (static linking was not tried).

## Differences from the documents (all recorded in the documents or approved)

- Anthropic C# SDK replaced by direct Messages API calls (not AOT-safe); TECH_STACK.md and PLAN.md updated.
- ast-grep must run with Tenet's own `--config` (it otherwise reads the repository's `sgconfig.yml`); SPEC §7.13.
- ast-grep binaries are fetched at build time, not committed; ARCHITECTURE §7.
- T0.1: plain `dotnet build` on the empty solution showed one NuGet notice; accepted, gone since T0.2.
- Tasks T0.1 – T0.9 were done before the review rule (from T0.10 on) and were not reviewed by a second party.

## Next

Phase 1 (Capture + store) does not start until the owner says so.
