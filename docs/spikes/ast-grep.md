# Spike T0.7 — calling the pinned ast-grep

Date: 2026-11-25. Machine: Windows 11 x64.
Code: `spikes/AstGrepSpike` (`run.sh`, `rules.yml`, `fixture/`), throw-away.

## Binary

- Version **0.51.3** (latest release, published 2026-11-16), written to `tools/ast-grep/VERSION`.
- Downloaded only from the official release: `https://github.com/ast-grep/ast-grep/releases/download/0.51.3/app-x86_64-pc-windows-msvc.zip`.
  SHA-256 `1f27ff60ee033bdfe5d7ea781a869e410b2d882d6c84a6afea8280fc4bbf0716`, equal to the digest GitHub publishes for the asset (R-DEP-3).
- The release has an archive for each of Tenet's eight RIDs (x86_64 / aarch64 × Windows MSVC, macOS, Linux gnu, Linux musl), each with a published SHA-256 digest; T0.11 commits them to `tools/ast-grep/CHECKSUMS`.
- The Windows binary is **55 MB** (the zip holds `ast-grep.exe` and an identical `sg.exe`; Tenet needs only one). This dominates the release size (T6.1).

## Result: the ARCHITECTURE.md §8 example rule works as written

One ast-grep process, two rules (`db-via-repository` from §8, unchanged, and `no-console-log`), three files:

| File | `db-via-repository` | `no-console-log` |
|---|---|---|
| `src/routes/orders.ts` (bad: imports `../db`, calls `db.query`) | 2 hits: line 0 (import), line 3 (`db.query(...)`) | — |
| `src/routes/payments.ts` (good: uses the repository) | none | 1 hit |
| `src/repositories/orders.ts` (outside `files` glob) | none | — |

No change to the example or to SPEC.md is needed for the rule itself.

## Command line Tenet should use

```
ast-grep scan --config <tenet-owned sgconfig.yml> --inline-rules "<rule 1>\n---\n<rule 2>…" --json=stream <paths…>
```

- `--inline-rules` takes many rules separated by `---`, so one process serves a whole check run (R-PERF-3). No rule files are written.
- `--json=stream` prints one JSON object per hit and line. Fields Tenet needs: `ruleId`, `file`, `range.start.line` / `range.end.line` (**0-based**), `range.start.column`, `text`, `lines`, `message`. Severity defaults to `hint` when the rule sets none; Tenet ignores it and uses the rule's mode.
- `file` is relative to the working directory and uses the OS separator (`src\routes\orders.ts` on Windows); normalise to forward slashes at the adapter (R-CODE-10).
- `files:` globs in a rule are matched **relative to the working directory**, so ast-grep must run with the repository root as working directory and repo-relative paths.
- **Snippets:** `--stdin` with the same rule works (rule tests, conflict check, validation of a candidate on correction text). The `files:` glob is not applied to stdin input, which is what rule tests need.
- Exit code is 0 with or without hits; hits are read from the JSON, not the exit code.
- Speed: 2 rules × 3 files, median 30.6 ms, max 45.3 ms over 20 runs (includes process start).

## Security finding — ast-grep reads the repository's `sgconfig.yml` unless told otherwise

Run from the repository root with only `--inline-rules`, ast-grep **discovers and parses `sgconfig.yml` in the working directory**:

- With a hostile config naming a custom language library, it printed *"custom languages are ignored because native libraries can execute malicious code"*; it refused the library, but it had read the file.
- With an invalid `sgconfig.yml`, every scan failed with *"Cannot parse configuration"*. A repository could therefore switch off Tenet's checks (hooks would fail open; CI would fail closed).
- `ruleDirs` from the repository config were not run together with `--inline-rules` (the planted match-everything rule produced no hits).

Passing **`--config <a Tenet-owned file containing "ruleDirs: []">`** stops this completely: with the same invalid repository `sgconfig.yml`, scans succeed and give the correct hits. Running from an empty temporary directory with absolute paths also avoids the config, but breaks `files:` globs, so it is not usable.

**Proposed SPEC.md change (needs the owner's approval, R-DOC-1):** in §7.13 "Rule files", add: *"Tenet always runs ast-grep with `--config` pointing at a config file that Tenet writes itself (no rule, utility or language directories), because ast-grep otherwise reads `sgconfig.yml` from the working directory."* A hostile-fixture test for this belongs in T3.2 (R-TEST-11).

## Not verified here

- macOS and Linux binaries (same release, not run).
- `.gitignore` handling: ast-grep honours ignore files when walking a directory. Tenet passes explicit file paths in hooks and pre-commit; whether an explicitly passed but git-ignored file is scanned must be checked in T3.2.
